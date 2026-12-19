using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulse.Core;
using Pulse.Core.Measurement;
using Pulse.Pages;
using Pulse.Ui;

namespace Pulse;

/// <summary>Pages implement this to refresh when they're shown.</summary>
public interface IPage
{
    void OnShown(object parameter);
}

/// <summary>A screen that holds things outside itself (event subscriptions, players, watchers) and lets go of them when Pulse drops it.</summary>
/// <summary>A page kept laid out while hidden (see MainWindow.KeepAlive): told when it's left, instead of being unloaded.</summary>
public interface IKeepAlive
{
    void OnLeft();
}

public interface IReleasable
{
    void Release();
}

public enum ToastKind { Success, Info, Warning }

public partial class MainWindow : Window
{
    public static MainWindow Instance { get; private set; }

    readonly Dictionary<string, UserControl> _pages = new();
    readonly Dictionary<string, DateTime> _lastSeen = new();

    /// <summary>Screens that never run anything in the background, so they can be rebuilt when opened again.</summary>
    /// <summary>Pages that hold a lot (whole program lists, file lists, charts): let go as soon as you leave them.</summary>
    static readonly HashSet<string> HeavyPages = new() { "slate", "cleanup", "lag", "diagnose", "tweaks", "monitor", "security", "fresh", "report", "measure", "speed", "gpu", "startup", "guide", "safety", "settings" };

    /// <summary>
    /// Lets go of pages you aren't looking at: heavy ones the moment you leave them, the rest after 90 seconds unseen
    /// (Clips stays, it's kept laid out on purpose). They're rebuilt in a moment when opened again. Freed memory is
    /// handed back once the window is idle, without trimming the working set (that made the next clicks stutter).
    /// </summary>
    void DropIdlePages(string showing)
    {
        bool dropped = false;
        foreach (var key in _pages.Keys.ToList())
        {
            if (key == showing || KeepAlive.Contains(key)) continue;
            bool heavy = HeavyPages.Contains(key);
            if (!heavy && _lastSeen.TryGetValue(key, out var seen) && DateTime.UtcNow - seen < TimeSpan.FromSeconds(90)) continue;
            if (_shown == _pages[key]) continue;
            if (_pages[key] is IReleasable r) try { r.Release(); } catch { }
            _pages.Remove(key);
            dropped = true;
        }
        if (dropped) Dispatcher.BeginInvoke(() =>
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    System.Windows.Threading.DispatcherTimer _dropTimer;

    TaskCompletionSource<bool> _dialog;
    object _pendingParameter;
    int _toastVersion;

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        BuildSections();
        Ui.GameAura.Changed += () => Dispatcher.InvokeAsync(ShowAura);
        Root.SizeChanged += (_, _) => LayoutContent();
        ApplyBackdrop();
        Ui.Themes.Changed += ApplyBackdrop;
        Loaded += (_, _) => Drift(true);
        Loaded += (_, _) => LogoPulse(true, intro: true);
        LangLabel.Text = Ui.Loc.Current == "pt-BR" ? "PT" : Ui.Loc.Current.ToUpperInvariant();
        Loaded += OnLoaded;
        // Pages you haven't looked at for a while are let go even if you stay on one page.
        _dropTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(45), System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            (_, _) => { if (_currentKey != null && !_lean) DropIdlePages(_currentKey); }, Dispatcher);
        StartUpdateChecks();
        VersionText.Text = Updater.CurrentVersion == "0.0.0" ? "dev" : Updater.CurrentVersion;
        ClipsService.Changed += () => Dispatcher.InvokeAsync(ShowClipsPill);
        // Clipped in a game? The next time you switch to Pulse it opens on your clips.
        ClipsService.Saved += _ => Dispatcher.InvokeAsync(() => { if (!IsActive) _clippedWhileAway = true; });
        Activated += (_, _) => { LeaveLean(); WakeFromGameMode(); OpenClipsIfClipped(); CheckForUpdateSoon(); };
        // Playing with Pulse open behind the game (or on another screen): the window rests until you click back into it.
        Deactivated += (_, _) => { if (GameSessionService.GameRunning) RestForGame(); };
        GameSessionService.GameChanged += running => Dispatcher.InvokeAsync(() =>
        {
            SetGameMode(running);
            if (running) Ui.GameAura.ShowGame(GameSessionService.CurrentGame);   // the aura follows the game you start
        });
        Ui.Press.Install();
        Ui.Sections.Install();
        SourceInitialized += (_, _) => Native.StyleWindow(new WindowInteropHelper(this).Handle);
        StateChanged += (_, _) =>
        {
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxBtn.Content = WindowState == WindowState.Maximized ? "" : "";
        };
        TweakEngine.Changed += () => Dispatcher.InvokeAsync(UpdateSidebar);
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Updater.JustUpdatedTo is string v) Dispatcher.BeginInvoke(() => Toast(Loc.F("Updated to Vanta {0}.", v)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        // A short fade in: quick, no zoom.
        Root.Opacity = 0;
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));

        Ui.Smoothness.Start();
        AutoScroll.Install(this);
        LiveStats.Updated += UpdateMini;
        LiveStats.Start();
        AbTest.ApplyRecordsToCatalog();
        UpdateSidebar();
        ShowPage("home");
        var warm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        warm.Tick += (_, _) => { warm.Stop(); WarmPages(); };
        warm.Start();

        // Report from the weekly tune-up that ran while Pulse was closed.
        if (!string.IsNullOrEmpty(TweakEngine.State.PendingReport))
        {
            var report = TweakEngine.State.PendingReport;
            TweakEngine.State.PendingReport = null;
            TweakEngine.Save();
            Dispatcher.InvokeAsync(() => Toast(report, ToastKind.Info));
        }
        _ = Task.Run(Pulse.Core.Fresh.Freshness.RefreshTaskPath);
        _ = Task.Run(Pulse.Core.Roblox.RobloxBoost.Maintain);
        // Deadlock updates replace gameinfo.gi, which turns mods off: put the line back right away.

        // Resume a measurement interrupted by a restart.
        var pending = AbTest.LoadPending();
        if (pending != null) Dispatcher.InvokeAsync(() => Navigate("measure", pending));
        // New here: the two-minute setup. People who used Pulse before it existed don't get it on their own.
        else
        {
            if (TweakEngine.State.Setup == null)
            {
                TweakEngine.State.Setup = new SetupState { Done = !TweakEngine.FreshInstall };
                TweakEngine.Save();
            }
            if (!TweakEngine.State.Setup.Done) Dispatcher.InvokeAsync(() => ShowSetup(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    Ui.SetupWizard _setup;

    /// <summary>The first-run setup over the window (from Settings too). Dialogs it opens still show above it.</summary>
    public void ShowSetup()
    {
        if (_setup != null) return;
        _setup = new Ui.SetupWizard();
        Grid.SetRow(_setup, 1);
        Grid.SetRowSpan(_setup, 2);
        Grid.SetColumnSpan(_setup, 4);
        _setup.Closed += () => { Root.Children.Remove(_setup); _setup = null; };
        Root.Children.Insert(Root.Children.IndexOf(Overlay), _setup);
    }

    void UpdateSidebar()
    {
        int n = TweakEngine.State.Applied.Count;
        SidebarStatus.Text = n == 0
            ? "No tweaks applied yet. Backups are kept for everything Vanta changes."
            : $"{n} tweak{(n == 1 ? "" : "s")} applied, each with a saved backup.";
    }

    void UpdateMini()
    {
        // What Vanta itself uses (the app and Vanta Encoder), like its row in Task Manager. The whole PC is on Monitor.
        if (LiveStats.App is not { } a) return;
        MiniCpu.Text = a.Cpu < 0.001 ? "0%" : a.Cpu < 0.1 ? $"{a.Cpu * 100:0.0}%" : $"{a.Cpu * 100:0}%";
        MiniGpu.Text = a.Gpu is double g ? (g < 0.1 && g > 0 ? $"{g * 100:0.0}%" : $"{g * 100:0}%") : "n/a";
        MiniRam.Text = a.Memory >= 1024L * 1024 * 1024 ? $"{a.Memory / 1073741824.0:0.0} GB" : $"{a.Memory / 1048576.0:0} MB";

    }

    /// <summary>"Vanta ▾" opens the app's own menu: version and update check, language, what Vanta itself uses.</summary>
    void LogoMenu_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) { LogoMenu.IsOpen = !LogoMenu.IsOpen; e.Handled = true; }

    void MiniStats_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Navigate("monitor");

    // ───────── Navigation ─────────

    public void Navigate(string key, object parameter = null)
    {
        _pendingParameter = parameter;
        var rb = NavPanel.Children.OfType<RadioButton>().FirstOrDefault(r => (string)r.Tag == key);
        if (rb == null) { ShowPage(key); return; } // a page without its own sidebar entry
        if (rb.IsChecked == true) ShowPage(key);
        else rb.IsChecked = true; // fires Nav_Checked
    }

    bool _justChecked, _suppressNav;

    /// <summary>Clicking the page you're already on resets it (e.g. Games goes back to the library from inside a game).</summary>
    void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (_justChecked) { _justChecked = false; return; }
        if (sender is RadioButton rb) ShowPage((string)rb.Tag);
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        _justChecked = true;
        Dispatcher.BeginInvoke(() => _justChecked = false, System.Windows.Threading.DispatcherPriority.Background);
        if (_suppressNav || !IsLoaded || sender is not RadioButton rb) return;
        ShowPage((string)rb.Tag);
    }

    void ShowPage(string key)
    {
        // Pages without their own sidebar entry (Keyboard and audio) highlight their parent (Mouse).
        var navKey = key;
        var rb = NavPanel.Children.OfType<RadioButton>().FirstOrDefault(r => (string)r.Tag == navKey) ?? NavPanel.Children.OfType<RadioButton>().First();
        if (rb.IsChecked != true) { _suppressNav = true; rb.IsChecked = true; _suppressNav = false; }
        MarkPage(rb);

        DropIdlePages(key);
        _lastSeen[key] = DateTime.UtcNow;
        bool built = false;
        var buildClock = System.Diagnostics.Stopwatch.StartNew();
        if (!_pages.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            _pages[key] = page;
            built = true;
        }
        Ui.Smoothness.PageSwitch(key, built, buildClock.Elapsed.TotalMilliseconds);
        ShowBuilt(key, page);
    }

    static UserControl CreatePage(string key) => key switch
            {
                "home" => new HomePage(),
                "pc" => new PcPage(),
                "gear" => new GearPage(),
                "diagnose" => new DiagnosePage(),
                "fresh" => new FreshPage(),
                "roblox" => new RobloxPage(),
                "poe2" => new Poe2Page(),
                "valorant" => new ValorantPage(),
                "clips" => new ClipsPage(),
                "tweaks" => new TweaksPage(),
                "measure" => new MeasurePage(),
                "reaction" => new ReactionPage(),
                "aim" => new AimPage(),
                "mouse" => new MousePage(),
                "keyboard" => new KeyboardPage(),
                "controller" => new ControllerPage(),
                "macros" => new MacrosPage(),
                "guide" => new GuidePage(),
                "gpu" => new GpuPage(),
                "report" => new ReportPage(),
                "speed" => new SpeedTestPage(),
                "monitor" => new MonitorPage(),
                "settings" => new SettingsPage(),
                "crosshair" => new CrosshairPage(),
                "games" => new GamesPage(),
                "cleanup" => new DeclutterPage(),
                "slate" => new CleanSlatePage(),
                "lag" => new LagPage(),
                "startup" => new StartupPage(),
                "security" => new SecurityPage(),
                "safety" => new SafetyPage(),
                _ => new HomePage(),
            };

    void ShowBuilt(string key, UserControl page)
    {
        // The new page glides in from the side it sits on in the menu and fades up, drawn as one picture on the
        // graphics card while it moves (nothing inside it re-lays out mid-move). Its own refresh waits until the move
        // is nearly done, so loading never steals frames from the animation.
        var old = _shown;
        int dir = Math.Sign(NavIndex(key) - NavIndex(_currentKey));
        // A picture of the page you're leaving, taken before anything changes, so it can slide out as the new one slides in.
        var leaving = old != null && old != page ? Ui.Motion.Snapshot(Stage, FxPage) : null;
        if (_currentKey != null && _currentKey != key && !_goingBack) { _history.Push(_currentKey); if (_history.Count > 30) _history.TrimExcess(); }
        _goingBack = false;
        _currentKey = key;
        // Clips fills the whole window (a grid of clips, as many a row as fit); the other pages read better at a set width.
        LayoutContent();
        // The stage (the game's art) shows behind Home only; other pages sit on plain near-black.
        AuraHost.BeginAnimation(OpacityProperty, Ui.Motion.To(key == "home" && Ui.GameAura.Picture != null ? 1 : 0, 500, Ui.Motion.Out));
        if (old != page)
        {
            // The page you leave: a kept one is only hidden (it stays laid out); the others leave the host.
            if (old != null && KeepAlive.Contains(KeyOf(old)))
            {
                old.Visibility = Visibility.Hidden;
                old.IsHitTestVisible = false;
                if (old is IKeepAlive k) try { k.OnLeft(); } catch { }
            }
            if (KeepAlive.Contains(key))
            {
                PageHost.Content = null;
                if (page.Parent == null) Stage.Children.Add(page);
                page.Visibility = Visibility.Visible;
                page.IsHitTestVisible = true;
            }
            else PageHost.Content = page;
            _shown = page;
        }

        // The page fills itself in first (its saved data; anything slow loads in the background), and only then fades
        // up: it no longer moves in and then changes size or content a moment later.
        var p = _pendingParameter;
        _pendingParameter = null;
        if (page is IPage ip)
            Dispatcher.BeginInvoke(() => { if (_shown == page) try { ip.OnShown(p); } catch { } }, System.Windows.Threading.DispatcherPriority.Loaded);
        if (old != page) Ui.Motion.EnterPage(Stage, PageHostT, dir, leaving);
    }

    string _currentKey;
    UserControl _shown;
    /// <summary>Pages kept laid out when you leave them (hidden, not removed): Clips lays out hundreds of cards, which took
    /// 0.2 to 0.4 s every time you came back to it.</summary>
    static readonly HashSet<string> KeepAlive = new() { "clips" };
    string KeyOf(UserControl page) => _pages.FirstOrDefault(kv => kv.Value == page).Key;
    bool _goingBack;
    readonly Stack<string> _history = new();

    int NavIndex(string key)
    {
        if (key == null) return 0;
        int i = 0;
        foreach (var r in NavPanel.Children.OfType<RadioButton>()) { if ((string)r.Tag == key) return i; i++; }
        return i;
    }

    /// <summary>Back to the page before (Alt+Left, or the back button on your mouse).</summary>
    void GoBack()
    {
        if (_history.Count == 0) return;
        _goingBack = true;
        Navigate(_history.Pop());
    }

    /// <summary>
    /// Builds the pages behind the dock's sections while Pulse is idle (once, a few seconds after it opens), so the first
    /// visit to each doesn't stop to create and lay out a whole page in the middle of its animation.
    /// </summary>
    void WarmPages()
    {
        var keys = new Queue<string>(new[] { "games", "clips", "diagnose", "tweaks", "macros", "security" });
        void Next()
        {
            if (keys.Count == 0) return;
            var key = keys.Dequeue();
            try
            {
                if (!_pages.ContainsKey(key) && Stage.ActualWidth > 0)
                {
                    var page = CreatePage(key);
                    _pages[key] = page;
                    _lastSeen[key] = DateTime.UtcNow;
                    page.Measure(new Size(Stage.ActualWidth, Stage.ActualHeight));
                    page.Arrange(new Rect(0, 0, Stage.ActualWidth, Stage.ActualHeight));
                }
            }
            catch { }
            Dispatcher.BeginInvoke(Next, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(Next, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    // ───────── Dialogs ─────────

    public Task<bool> Confirm(string title, string text, string ok = "Continue", string cancel = "Cancel")
    {
        _dialog?.TrySetResult(false);
        DialogTitle.Text = Ui.Loc.T(title);
        DialogText.Text = Ui.Loc.T(text);
        DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        DialogOk.Content = Ui.Loc.T(ok);
        DialogCancel.Content = Ui.Loc.T(cancel ?? "");
        DialogCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
        DialogButtons.Visibility = Visibility.Visible;
        DialogBusyRow.Visibility = Visibility.Collapsed;
        HideSteps();
        ShowOverlay();
        _dialog = new TaskCompletionSource<bool>();
        return _dialog.Task;
    }

    public Task Alert(string title, string text) => Confirm(title, text, "OK", null);

    public void ShowBusy(string title, string text, string status = "Working…")
    {
        DialogTitle.Text = Ui.Loc.T(title);
        DialogText.Text = Ui.Loc.T(text);
        DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        DialogBusyText.Text = Ui.Loc.T(status);
        DialogButtons.Visibility = Visibility.Collapsed;
        DialogBusyRow.Visibility = Visibility.Visible;
        HideSteps();
        ShowOverlay();
    }

    // ───────── Step-by-step progress (e.g. Debloat's cleaning screen) ─────────

    List<Ui.ProgressStep> _steps;

    /// <summary>
    /// Shows a screen with a big spinning icon, a progress bar and one line per step, so people can see work is
    /// really happening. Update the steps (Start / Finish / Skip) as you go, then call <see cref="FinishSteps"/>.
    /// </summary>
    DateTime _stepsStarted;
    readonly System.Windows.Threading.DispatcherTimer _etaTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    Action _stepStop;

    /// <summary>Overall progress of the steps on screen (0 to 1), weighted by how long each is expected to take.</summary>
    double StepProgress()
    {
        if (_steps == null || _steps.Count == 0) return 0;
        double total = _steps.Sum(s => Math.Max(s.Weight, 0.01));
        double done = _steps.Sum(s => Math.Max(s.Weight, 0.01) * (s.IsDone || s.IsSkipped ? 1 : s.IsActive ? Math.Max(s.Fraction, 0.05) : 0));
        return Math.Clamp(done / total, 0, 1);
    }

    void UpdateEta()
    {
        if (_steps == null) { _etaTimer.Stop(); return; }
        double p = StepProgress();
        var elapsed = DateTime.UtcNow - _stepsStarted;
        DialogStepPct.Text = $"{(int)(p * 100)}%";
        // Only real progress is used to work out the time left. A step that's running but reports no progress
        // counts as 5% on the bar (so it moves), but guessing from that made "about 28 min left" for a job of seconds.
        double real = _steps.Sum(s => Math.Max(s.Weight, 0.01) * (s.IsDone || s.IsSkipped ? 1 : s.IsActive ? s.Fraction : 0)) / _steps.Sum(s => Math.Max(s.Weight, 0.01));
        bool measured = !_steps.Any(s => s.IsActive && s.Fraction <= 0);
        if (!measured || real < 0.03 || elapsed.TotalSeconds < 2) { DialogStepEta.Text = Ui.Loc.F("Working · {0}", Clock(elapsed)); return; }
        p = real;
        if (p < 0.03 || elapsed.TotalSeconds < 2) { DialogStepEta.Text = Ui.Loc.F("Working · {0}", Clock(elapsed)) + " · " + Ui.Loc.T("estimating time left…"); return; }
        var left = TimeSpan.FromSeconds(elapsed.TotalSeconds * (1 - p) / p);
        string leftText = left.TotalSeconds < 10 ? Ui.Loc.T("a few seconds left")
            : left.TotalSeconds < 60 ? Ui.Loc.F("about {0} seconds left", (int)Math.Ceiling(left.TotalSeconds / 5) * 5)
            : Ui.Loc.F("about {0} min left", (int)Math.Ceiling(left.TotalMinutes));
        DialogStepEta.Text = Ui.Loc.F("Working · {0}", Clock(elapsed)) + " · " + leftText;
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    /// <summary>Shows a "Stop after this item" link on the progress screen; <paramref name="stop"/> runs when it's pressed.</summary>
    /// <summary>Shows a button under the progress that runs <paramref name="stop"/> (null hides it).</summary>
    string _stepStopping;

    public void AllowStepStop(Action stop, string label = "Stop after this item", string stopping = "Stopping after this item…")
    {
        _stepStop = stop;
        _stepStopping = stopping;
        DialogStepStop.Content = Ui.Loc.T(label);
        DialogStepStop.IsEnabled = true;
        DialogStepStop.Visibility = stop == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void DialogStepStop_Click(object sender, RoutedEventArgs e)
    {
        _stepStop?.Invoke();
        DialogStepStop.IsEnabled = false;
        DialogStepStop.Content = Ui.Loc.T(_stepStopping ?? "Stopping after this item…");
    }

    public void ShowSteps(string title, string text, List<Ui.ProgressStep> steps, string glyph = "\uE74D")
    {
        bool fresh = _steps == null;
        if (_steps != null) foreach (var st in _steps) st.PropertyChanged -= Step_Changed;
        _steps = steps;
        foreach (var st in steps) st.PropertyChanged += Step_Changed;
        DialogTitle.Text = Ui.Loc.T(title);
        DialogText.Text = Ui.Loc.T(text);
        DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        DialogStepGlyph.Text = glyph;
        DialogStepGlyph.Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush");
        DialogStepSpinner.Visibility = Visibility.Visible;
        DialogStepIcon.Visibility = DialogSteps.Visibility = Visibility.Visible;
        DialogStepList.ItemsSource = steps;
        DialogButtons.Visibility = Visibility.Collapsed;
        DialogBusyRow.Visibility = Visibility.Collapsed;
        if (fresh) { _stepsStarted = DateTime.UtcNow; AllowStepStop(null); }
        DialogStepEta.Visibility = DialogStepPct.Visibility = Visibility.Visible;
        if (_etaTimer.Tag == null) { _etaTimer.Tick += (_, _) => UpdateEta(); _etaTimer.Tag = true; }
        _etaTimer.Start();
        UpdateEta();
        UpdateStepBar();
        ShowOverlay();
    }

    void Step_Changed(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Ui.ProgressStep.State) or nameof(Ui.ProgressStep.Fraction)) Dispatcher.InvokeAsync(UpdateStepBar);
    }

    void UpdateStepBar()
    {
        if (_steps == null || _steps.Count == 0) return;
        double width = Math.Max(DialogSteps.ActualWidth, 420) * StepProgress();
        DialogStepBar.BeginAnimation(WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(250)) { EasingFunction = new QuadraticEase() });
    }

    /// <summary>Turns the progress screen into the result: a check mark, the outcome and an OK button.</summary>
    public Task FinishSteps(string title, string text, bool ok = true)
    {
        _etaTimer.Stop();
        DialogStepPct.Text = "100%";
        DialogStepEta.Text = Ui.Loc.F("Took {0}", Clock(DateTime.UtcNow - _stepsStarted));
        AllowStepStop(null);
        DialogTitle.Text = Ui.Loc.T(title);
        DialogText.Text = Ui.Loc.T(text);
        DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        DialogStepSpinner.Visibility = Visibility.Collapsed;
        DialogStepGlyph.Text = ok ? "\uE73E" : "\uE7BA";
        DialogStepGlyph.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "GoodBrush" : "WarnBrush");
        DialogStepBar.BeginAnimation(WidthProperty, new DoubleAnimation(Math.Max(DialogSteps.ActualWidth, 420), TimeSpan.FromMilliseconds(300)));
        DialogOk.Content = Ui.Loc.T("Done");
        DialogCancel.Visibility = Visibility.Collapsed;
        DialogButtons.Visibility = Visibility.Visible;
        _dialog?.TrySetResult(false);
        _dialog = new TaskCompletionSource<bool>();
        return _dialog.Task;
    }

    /// <summary>Closes a progress screen without a result (after Cancel).</summary>
    public void CloseSteps()
    {
        HideSteps();
        HideOverlay();
    }

    void HideSteps()
    {
        _etaTimer.Stop();
        DialogStepIcon.Visibility = DialogSteps.Visibility = Visibility.Collapsed;
        if (_steps != null) foreach (var st in _steps) st.PropertyChanged -= Step_Changed;
        _steps = null;
    }

    public void SetBusyStatus(string status) => DialogBusyText.Text = Ui.Loc.T(status);

    public void SetDialogText(string text)
    {
        DialogText.Text = text;
        DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    int _overlayVersion; // a fade-out only hides the overlay if nothing was shown since it started

    void ShowOverlay()
    {
        _overlayVersion++;
        bool wasShown = Overlay.Visibility == Visibility.Visible && Overlay.Opacity > 0.95;
        Overlay.Visibility = Visibility.Visible;
        // Always fade in from where it is: the previous question may still be fading out (confirm, then a progress
        // screen right away), and that fade used to finish and hide the progress screen while the work went on.
        Overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(wasShown ? 1 : 180)));
        if (wasShown) return;
        DialogScale.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Motion.FromTo(0.9, 1, 520, Ui.Motion.Snap));
        DialogScale.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Motion.FromTo(0.9, 1, 520, Ui.Motion.Snap));
    }
    public void HideOverlay()
    {
        int version = ++_overlayVersion;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) =>
        {
            if (version == _overlayVersion) Overlay.Visibility = Visibility.Collapsed;
        };
        Overlay.BeginAnimation(OpacityProperty, fade);
    }

    void DialogOk_Click(object sender, RoutedEventArgs e) { HideOverlay(); _dialog?.TrySetResult(true); }
    void DialogCancel_Click(object sender, RoutedEventArgs e) { HideOverlay(); _dialog?.TrySetResult(false); }

    // ───────── Toast ─────────

    public async void Toast(string text, ToastKind kind = ToastKind.Success)
    {
        int v = ++_toastVersion;
        ToastText.Text = Ui.Loc.T(text);
        (ToastIcon.Text, ToastIcon.Foreground) = kind switch
        {
            ToastKind.Warning => ("", (Brush)FindResource("WarnBrush")),
            ToastKind.Info => ("", (Brush)FindResource("InfoBrush")),
            _ => ("", (Brush)FindResource("GoodBrush")),
        };
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ToastBox.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        ToastT.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
        await Task.Delay(kind == ToastKind.Warning ? 5000 : 3200);
        if (v != _toastVersion) return;
        ToastBox.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
        ToastT.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(24, TimeSpan.FromMilliseconds(250)));
    }

    // ───────── Helpers ─────────

    /// <summary>Handles a Finding/ActionKey: "page:x", "settings:ms-settings:...", "url:https://...".</summary>
    public void RunAction(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (key.StartsWith("page:")) { Navigate(key[5..]); return; }
        if (key.StartsWith("refresh:")) { _ = DisplayFixer.Apply(key[8..]); return; }
        var target = key.StartsWith("settings:") ? key[9..] : key.StartsWith("url:") ? key[4..] : key;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { _ = Alert("Couldn't open that", ex.Message); }
    }

    // ───────── Language ─────────

    void Lang_Click(object sender, RoutedEventArgs e)
    {
        LangList.Children.Clear();
        var choice = TweakEngine.State.Settings.Language ?? "auto";
        var auto = Ui.Loc.Languages.First(l => l.Code == Ui.Loc.FromWindows()).Name;
        var options = new List<(string Code, string Name)> { ("auto", $"{Ui.Loc.T("Match Windows")} ({auto})") };
        options.AddRange(Ui.Loc.Languages);
        foreach (var (code, name) in options)
        {
            var b = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 1, 0, 1),
                Content = (code == choice ? "✓  " : "     ") + name,
                Tag = code,
            };
            b.Click += LangPick_Click;
            LangList.Children.Add(b);
        }
        LangPopup.IsOpen = true;
    }

    void LangPick_Click(object sender, RoutedEventArgs e)
    {
        LangPopup.IsOpen = false;
        SetLanguage((string)((FrameworkElement)sender).Tag);
    }

    /// <summary>Switches Pulse's language ("auto" = match Windows), offering a restart.</summary>
    public async void SetLanguage(string code)
    {
        if (code == (TweakEngine.State.Settings.Language ?? "auto")) return;
        TweakEngine.State.Settings.Language = code;
        TweakEngine.Save();
        var target = code == "auto" ? Ui.Loc.FromWindows() : code;
        if (target == Ui.Loc.Current) return;
        if (await Confirm("Restart Vanta to switch language?", "Vanta shows in this language after a restart.", "Restart now", "Cancel"))
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (exe != null) Process.Start(new ProcessStartInfo(exe, "--restarted") { UseShellExecute = true });
            }
            catch { return; }
            QuitApp();
        }
    }

    // ───────── Caption ─────────

    void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ───────── Tray (Clips keeps running with the window closed) ─────────

    bool _quitting, _trayHintShown;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        var clips = TweakEngine.State.Clips;
        bool forClips = clips is { Enabled: true, KeepRunningInTray: true };
        bool forMacros = Ui.MacroService.Armed && Ui.MacroService.Options.KeepRunningInTray;
        if (!_quitting && (forClips || forMacros))
        {
            e.Cancel = true;
            Hide();
            Ui.TrayIcon.Show();
            GoLean(dropScreens: true);
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                Ui.ClipToast.Show(Ui.Loc.T(forClips ? "Vanta is still clipping" : "Your macros are still on"), Ui.Loc.T("It's by the clock. Right-click it to quit."), true);
            }
            return;
        }
        // Every real close goes through QuitApp, so the window, the tray menu and a newer copy taking over all end
        // Pulse the same way: nothing left running with no window and no icon.
        if (!_exiting && !_sessionEnding)
        {
            e.Cancel = true;
            QuitApp();
            return;
        }
        base.OnClosing(e);
        if (_sessionEnding) StopServicesNow();
    }

    bool _exiting, _sessionEnding;
    /// <summary>True from the moment Pulse starts quitting: a second launch waits for it instead of asking it to show.</summary>
    public bool Exiting => _exiting;

    /// <summary>Stops every background service right away (Windows is signing out: there's no time to wait).</summary>
    static void StopServicesNow()
    {
        try { Ui.ClipsService.Shutdown(); } catch { }
        try { Ui.MacroService.Shutdown(); } catch { }
        try { Ui.MatchService.Shutdown(); } catch { }
        try { Ui.GameSessionService.Shutdown(); } catch { }
        try { Ui.TrayIcon.Hide(); } catch { }
    }

    /// <summary>Brings the window back from the tray (or from a second launch of Pulse).</summary>
    bool _clippedWhileAway;

    void OpenClipsIfClipped()
    {
        if (!_clippedWhileAway) return;
        _clippedWhileAway = false;
        if (TweakEngine.State.Clips is not { OpenClipsAfterClip: true }) return;
        if (Overlay.Visibility == Visibility.Visible) return; // a question or a task is on screen: don't pull the page away
        Navigate("clips", "newest");
    }

    // ───────── Lean mode: hidden or minimized next to a game, Pulse should cost (almost) nothing ─────────

    bool _lean;
    /// <summary>Pulse is minimized, in the tray or behind a game: live readouts on screens can skip their updates.</summary>
    public bool Quiet => _lean;

    /// <summary>
    /// Stops everything only the window needs (live stats, animations) and hands memory back to Windows. With
    /// <paramref name="dropScreens"/> (hidden in the tray) the screens themselves are let go too and rebuilt when Pulse opens.
    /// </summary>
    /// <summary>
    /// The logo's glow breathes: a slow, eased swell of light and a hair of scale (sine in and out, so it never
    /// snaps), like a heartbeat at rest. A short entrance the first time the window shows. It stops while Vanta is
    /// minimized or in the tray, so it never costs anything next to a game.
    /// </summary>
    void LogoPulse(bool on, bool intro = false)
    {
        // Only opacity and scale are animated (both done by the graphics card), never a blur, so the breathing costs
        // nothing and stays perfectly smooth.
        var ease = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        System.Windows.Media.Animation.DoubleAnimation Breathe(double from, double to, double begin = 0) => new(from, to, TimeSpan.FromSeconds(2.4))
        {
            AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, EasingFunction = ease,
            BeginTime = TimeSpan.FromSeconds(begin),
        };
        void Scale(ScaleTransform t, System.Windows.Media.Animation.AnimationTimeline a, System.Windows.Media.Animation.HandoffBehavior h = System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace)
        {
            t.BeginAnimation(ScaleTransform.ScaleXProperty, a, h);
            t.BeginAnimation(ScaleTransform.ScaleYProperty, a, h);
        }
        if (!on)
        {
            LogoGlowImage.BeginAnimation(OpacityProperty, null);
            Scale(LogoGlowScale, null);
            Scale(LogoScale, null);
            return;
        }
        double start = 0;
        if (intro && Ui.Motion.Enabled)
        {
            // In: the mark turns up into place from a little smaller with a soft overshoot, a glint crosses it as it
            // lands, then "Vanta" rises out from under its clip. Plays once; nothing loops afterwards.
            var back = new System.Windows.Media.Animation.BackEase { Amplitude = 0.45, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            Scale(LogoScale, Ui.Motion.FromTo(0.5, 1, 820, back, 120));
            LogoTurn.BeginAnimation(RotateTransform.AngleProperty, Ui.Motion.FromTo(-90, 0, 900, back, 120));
            LogoMark.Opacity = 0;
            LogoMark.BeginAnimation(OpacityProperty, Ui.Motion.FromTo(0, 1, 360, Ui.Motion.Out, 120));
            LogoGlint(760);
            WordMark.Opacity = 0;
            WordMark.BeginAnimation(OpacityProperty, Ui.Motion.FromTo(0, 1, 380, Ui.Motion.Out, 520));
            WordMarkT.BeginAnimation(TranslateTransform.YProperty, Ui.Motion.FromTo(20, 0, 620, new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, 520));
            start = 0.9;
        }
        // The redesign keeps the mark still after its entrance: no breathing glow (it read as decoration, and a
        // still logo costs nothing at all).
        _ = start; _ = (Func<double, double, double, System.Windows.Media.Animation.DoubleAnimation>)Breathe;
    }

    /// <summary>A band of light sweeps across the V (masked to its shape), after <paramref name="delay"/> ms.</summary>
    void LogoGlint(double delay = 0)
    {
        if (!Ui.Motion.Enabled) return;
        var sweep = Ui.Motion.FromTo(-1.2, 1.2, 700, new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }, delay);
        var show = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay * Ui.Motion.TimeScale) };
        show.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * Ui.Motion.TimeScale))));
        show.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600 * Ui.Motion.TimeScale))));
        show.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700 * Ui.Motion.TimeScale))));
        LogoShineT.BeginAnimation(TranslateTransform.XProperty, sweep);
        LogoShine.BeginAnimation(OpacityProperty, show);
    }

    DateTime _lastGlint;

    /// <summary>Hover: the glint sweeps across and the mark tips a few degrees and springs back.</summary>
    void Logo_Hover(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!Ui.Motion.Enabled || (DateTime.UtcNow - _lastGlint).TotalMilliseconds < 800) return;
        _lastGlint = DateTime.UtcNow;
        LogoGlint();
        var tip = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
        tip.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(-10, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160 * Ui.Motion.TimeScale)), new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
        tip.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700 * Ui.Motion.TimeScale)), new System.Windows.Media.Animation.ElasticEase { Oscillations = 1, Springiness = 4, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
        LogoTurn.BeginAnimation(RotateTransform.AngleProperty, tip);
    }

    /// <summary>Press: the mark dips; release springs it back and goes Home.</summary>
    void Logo_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        LogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Motion.To(0.84, 110, Ui.Motion.Out));
        LogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Motion.To(0.84, 110, Ui.Motion.Out));
        e.Handled = true;
    }

    void Logo_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var spring = new System.Windows.Media.Animation.ElasticEase { Oscillations = 1, Springiness = 5, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        LogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Motion.To(1, 520, spring));
        LogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Motion.To(1, 520, spring));
        Navigate("home");
    }

    /// <summary>Colours the light behind the glass in the theme's three glow colours.</summary>
    /// <summary>
    /// The layout (the redesign): the sidebar and the page sit together with a 32 px gap; the page grows to 2000 px,
    /// and on wider windows the two stay together in the middle, with the extra space shared on both sides. The tabs
    /// over the page use the same edges, so title, tabs and cards line up.
    /// </summary>
    /// <summary>
    /// Page edges (the target): the page starts after the floating sidebar, at 112 to 168 px depending on the window's
    /// width, and keeps 28 to 80 px on the right. Full-bleed pages (Home) take the whole window and use these edges for
    /// their words themselves.
    /// </summary>
    public static double PadLeft { get; private set; } = 112;
    public static double PadRight { get; private set; } = 28;
    public static event Action PadsChanged;
    /// <summary>The window's content size (for pages that size themselves from the window, like Home).</summary>
    public static Size WindowSize { get; private set; } = new(1280, 720);
    /// <summary>How much the shared pieces (sidebar, top bar) and Home's small words grow on big windows: 1 up to 1080p, 1.33 at 1440p.</summary>
    public static double UiScale { get; private set; } = 1;
    static readonly HashSet<string> FullBleed = new() { "home", "games", "clips", "pc", "gear" };

    void LayoutContent()
    {
        bool changed = false;
        double w = Root.ActualWidth;
        if (w > 0)
        {
            var size = new Size(w, Root.ActualHeight);
            if (size != WindowSize) { WindowSize = size; changed = true; }
            UiScale = Math.Round(Math.Clamp(size.Height / 1080, 1, 1.333), 3);
            var sc = new ScaleTransform(UiScale, UiScale);
            SideBar.LayoutTransform = sc;
            double l = Math.Round(Math.Clamp(w * 0.084, 112, 168)), r = Math.Round(Math.Clamp(w * 0.04, 28, 80));
            if (l != PadLeft || r != PadRight) { PadLeft = l; PadRight = r; changed = true; }
        }
        if (changed) PadsChanged?.Invoke();
        Stage.Margin = _currentKey != null && FullBleed.Contains(_currentKey) ? new Thickness(0) : new Thickness(PadLeft, 8, PadRight, 0);
        SubNavRow.Margin = new Thickness(PadLeft, 0, PadRight, 0);
    }

    /// <summary>Vanta is out of the way (a game has the screen, or Vanta is minimized, hidden or not the window in use):
    /// hover previews, live graphs and background motion pause.</summary>
    public static bool Resting => Instance is not { } w || w._lean || w._resting || !w.IsActive || w.WindowState == WindowState.Minimized;

    void ShowAura()
    {
        var pic = Ui.GameAura.Picture;
        AuraHost.BeginAnimation(OpacityProperty, Ui.Motion.To(_currentKey == "home" && pic != null ? 1 : 0, 500, Ui.Motion.Out));
        if (pic == null) return;
        // Crossfade: the new picture goes on the hidden layer and fades in over about 800 ms.
        var (front, back) = AuraA.Opacity >= 0.5 ? (AuraA, AuraB) : (AuraB, AuraA);
        if (front.Source == null || !Ui.Motion.Enabled || Resting)
        {
            front.BeginAnimation(OpacityProperty, null); back.BeginAnimation(OpacityProperty, null);
            front.Source = pic; front.Opacity = 1; back.Opacity = 0; back.Source = null;
            return;
        }
        back.Source = pic;
        back.BeginAnimation(OpacityProperty, Ui.Motion.FromTo(0, 1, 700, new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }));
        var fade = Ui.Motion.FromTo(1, 0, 700, new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut });
        fade.Completed += (_, _) => { if (front.Opacity < 0.5) front.Source = null; };
        front.BeginAnimation(OpacityProperty, fade);
    }

    void ApplyBackdrop()
    {
        // The old lights behind the glass are gone: the background is the Game Aura picture (purple until a game's art
        // is known), so a new theme only needs the default aura drawn again in its colour.
        Ui.GameAura.ThemeChanged();
    }

    /// <summary>The background no longer drifts: nothing in the window moves on its own, so an idle Vanta draws nothing.</summary>
    void Drift(bool on) { }

    void GoLean(bool dropScreens)
    {
        if (_lean) return;
        _lean = true;
        Drift(false);
        LogoPulse(false);
        LiveStats.Updated -= UpdateMini;
        LiveStats.Stop();
        if (dropScreens && Overlay.Visibility != Visibility.Visible) // nothing running in a dialog
        {
            PageHost.Content = null;
            foreach (var kept in Stage.Children.OfType<UserControl>().ToList()) Stage.Children.Remove(kept);
            _shown = null;
            foreach (var p in _pages.Values) if (p is IReleasable r) try { r.Release(); } catch { }
            _pages.Clear();
        }
        // Memory goes back to Windows only when Pulse is hidden in the tray. Minimized or behind a game, it used to be
        // trimmed too, and coming back to Pulse stuttered for seconds while Windows paged everything back in.
        if (!dropScreens) return;
        // The deep clean-up pauses Pulse for a moment, which would make a running recording drop frames (the recorder
        // waits on Pulse): only when Clips isn't recording. While recording: the gentle version, now and every 2 minutes.
        Dispatcher.BeginInvoke(ClipsService.State != ClipsState.Recording ? Native.GiveBackMemory : Native.GiveBackMemoryGently,
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _leanTrim ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMinutes(2), System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            (_, _) => { if (_lean && !IsVisible) Native.GiveBackMemoryGently(); }, Dispatcher);
        _leanTrim.Start();
    }

    System.Windows.Threading.DispatcherTimer _leanTrim;

    // ───────── Game mode ─────────
    // While a game runs and Vanta isn't the window you're using, Vanta's own window rests: its pages are hidden (not
    // drawn), live readouts stop, the window's thread gives way to everything else, and the smoothness check sleeps.
    // Nothing else changes: clips (the recorder, the hotkey, the sound), macros and remaps, the crosshair, stretched
    // res and match tracking run on their own threads and processes, at their own priority, exactly as before.

    bool _gameMode, _resting;

    void SetGameMode(bool on)
    {
        if (_gameMode == on) return;
        _gameMode = on;
        GameModePill.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Ui.Smoothness.Paused = on;
        if (on)
        {
            if (!IsActive) RestForGame();
            // Said once, the first time: what game mode is and that clips and macros keep working.
            if (!TweakEngine.State.Settings.GameModeExplained)
            {
                TweakEngine.State.Settings.GameModeExplained = true;
                TweakEngine.Save();
                Ui.ClipToast.Show(Loc.T("Vanta is in game mode"),
                    Loc.T("While you play, Vanta's window rests so your game gets your PC. Clips, macros and your crosshair keep working."), Ui.ClipToast.Kind.Ok);
            }
            TweakEngine.AddLog("app", "Game mode on");
        }
        else
        {
            WakeFromGameMode();
            if (IsActive) LeaveLean();
        }
    }

    /// <summary>Behind a game, minimized or in the tray: pages hidden, readouts stopped, the window thread at low priority.</summary>
    void RestForGame()
    {
        GoLean(dropScreens: false);
        if (_resting) return;
        _resting = true;
        Stage.Visibility = Visibility.Hidden;   // not drawn at all while hidden
        try { Dispatcher.Thread.Priority = System.Threading.ThreadPriority.BelowNormal; } catch { }   // only the window's thread
    }

    /// <summary>Back in Vanta (or the game closed): the pages show again at once, the window thread back to normal.</summary>
    void WakeFromGameMode()
    {
        if (!_resting) return;
        _resting = false;
        Stage.Visibility = Visibility.Visible;
        try { Dispatcher.Thread.Priority = System.Threading.ThreadPriority.Normal; } catch { }
    }

    async void GameModePill_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        await Alert(Loc.F("Game mode: {0}", GameSessionService.CurrentGame ?? Loc.T("a game is running")),
            Loc.T("While a game runs, Vanta gets out of its way. When you're in the game (or Vanta is minimized or in the tray), Vanta's window rests: its pages aren't drawn, its live numbers stop updating and it gives way to everything else, so Vanta itself uses close to nothing.") + "\n\n" +
            Loc.T("Everything you use while playing keeps working exactly the same: clips and the clip hotkey, game and voice sound in clips, macros and remaps, your crosshair, stretched res and match tracking. They run on their own, separate from the window.") + "\n\n" +
            Loc.T("Click into Vanta and it wakes up instantly. Game mode ends by itself when the game closes."));

    void LeaveLean()
    {
        if (!_lean) return;
        _lean = false;
        LogoPulse(true);
        Drift(true);
        _leanTrim?.Stop();
        LiveStats.Updated += UpdateMini;
        LiveStats.Start();
        if (_shown == null)
        {
            var key = NavPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "home";
            Dispatcher.BeginInvoke(() => { if (_shown == null) ShowPage(key); }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) { if (_gameMode) RestForGame(); else GoLean(dropScreens: false); }
        else if (IsVisible) { LeaveLean(); WakeFromGameMode(); }
    }

    public void ShowFromTray()
    {
        if (_exiting) return; // quitting: a closed window can't be shown again (that used to throw and leave Pulse stuck)
        LeaveLean();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Ui.TrayIcon.Hide();
    }

    /// <summary>Windows is signing out or shutting down: let the window close instead of hiding in the tray.</summary>
    public void PrepareForExit() { _quitting = true; _sessionEnding = true; }

    /// <summary>
    /// Closes Pulse for real, including Clips, from the window, the tray's Quit or a newer copy taking over. The icon and
    /// the window go at once; the recorder stops off the UI thread; then the app exits. If anything hangs, a watchdog
    /// ends the process, so Quit always quits (before, an error while closing left Pulse running invisibly, and the next
    /// launch only poked that stuck copy).
    /// </summary>
    public async void QuitApp()
    {
        if (_exiting) return;
        _exiting = _quitting = true;
        App.MarkExiting();
        try { Ui.TrayIcon.Hide(); } catch { }
        try { Hide(); } catch { }
        _ = Task.Delay(TimeSpan.FromSeconds(90)).ContinueWith(_ => Environment.Exit(0));
        try { await Ui.ClipsService.ShutdownAsync(TimeSpan.FromSeconds(75)); } catch { }
        try { Ui.MacroService.Shutdown(); } catch { }
        try { Ui.MatchService.Shutdown(); } catch { }
        try { Ui.GameSessionService.Shutdown(); } catch { }
        try { Close(); } catch { }
        try { Application.Current.Shutdown(); }
        catch { Environment.Exit(0); }
    }

    void ShowClipsPill()
    {
        bool rec = ClipsService.State == ClipsState.Recording;
        ClipsPill.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;
        ClipsPillGame.Text = ClipsService.Game ?? Loc.T("Your screen");
    }

    void ClipsPill_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Navigate("clips");

    // ───────── New version ─────────

    string _newVersion;
    CancellationTokenSource _updateCancel;

    /// <summary>Checks for a newer Pulse shortly after start and twice a day; shows a card if there is one.</summary>
    DateTime _lastUpdateCheck;
    Func<Task> _checkForUpdate;

    /// <summary>Also checks when Pulse comes to the front (from the tray, or another launch), at most every 30 minutes.</summary>
    void CheckForUpdateSoon()
    {
        if (_checkForUpdate == null || DateTime.UtcNow - _lastUpdateCheck < TimeSpan.FromMinutes(10)) return;
        _ = _checkForUpdate();
    }

    void StartUpdateChecks()
    {
        _checkForUpdate = () => CheckForUpdate(false);
        Task Check() => CheckForUpdate(false);
        // Every 20 minutes (one small request): a release found while its files were still building is offered soon after.
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(20) };
        t.Tick += async (_, _) => { await Check(); await CheckNotices(); };
        t.Start();
        _ = Task.Delay(8000).ContinueWith(_ => Dispatcher.InvokeAsync(Check));
        _ = Task.Delay(TimeSpan.FromSeconds(90)).ContinueWith(_ => Dispatcher.InvokeAsync(CheckNotices));
    }

    // ───────── Notices: a new graphics driver, the weekly report ─────────

    Action _noticeGo, _noticeSkip;

    void ShowNotice(string title, string text, string go, Action onGo, string skip = null, Action onSkip = null)
    {
        if (UpdateBar.Visibility == Visibility.Visible || NoticeBar.Visibility == Visibility.Visible) return;
        NoticeTitle.Text = title;
        NoticeText.Text = text;
        NoticeBtn.Content = go;
        _noticeGo = onGo;
        _noticeSkip = onSkip;
        NoticeSkipBtn.Content = skip ?? "";
        NoticeSkipBtn.Visibility = skip != null ? Visibility.Visible : Visibility.Collapsed;
        NoticeBar.Visibility = Visibility.Visible;
    }

    void Notice_Click(object sender, RoutedEventArgs e) { NoticeBar.Visibility = Visibility.Collapsed; _noticeGo?.Invoke(); }
    void NoticeLater_Click(object sender, RoutedEventArgs e) => NoticeBar.Visibility = Visibility.Collapsed;
    void NoticeSkip_Click(object sender, RoutedEventArgs e) { NoticeBar.Visibility = Visibility.Collapsed; _noticeSkip?.Invoke(); }

    /// <summary>Once a day: a newer graphics driver? Once a week: last week's report is ready.</summary>
    async Task CheckNotices()
    {
        try
        {
            var r = TweakEngine.State.Report ??= new Core.Reports.ReportState();
            if (r.DriverAlerts && DateTime.UtcNow - r.LastDriverCheck > TimeSpan.FromHours(24))
            {
                var d = await Core.Reports.DriverCheck.Check();
                TweakEngine.Save();
                if (d is { UpdateAvailable: true } && d.Newest.Version != r.SkippedDriver)
                {
                    ShowNotice(Loc.F("NVIDIA driver {0} is out", d.Newest.Version),
                        Loc.F("You have {0}. Update it in the NVIDIA app: Drivers → Download.", d.Installed),
                        Loc.T(Core.Reports.DriverCheck.NvidiaApp() != null ? "Open the NVIDIA app" : "Get the NVIDIA app"), Core.Reports.DriverCheck.OpenNvidiaApp,
                        Loc.T("Skip this driver"), () => { r.SkippedDriver = d.Newest.Version; TweakEngine.Save(); });
                    return;
                }
            }
            // The weekly report: on the first start of a new week, if last week had any play.
            var lastWeek = Core.Reports.PlayLog.WeekStart(DateTime.Now).AddDays(-7);
            if (r.TrackPlay && r.AnnouncedWeek < lastWeek && r.Sessions.Any(s => s.Start >= lastWeek && s.Start < lastWeek.AddDays(7)))
            {
                r.AnnouncedWeek = lastWeek;
                TweakEngine.Save();
                var games = Core.Reports.PlayLog.Week(r.Sessions, lastWeek);
                var hours = games.Sum(g => g.Hours);
                ShowNotice(Loc.T("Your weekly report is ready"),
                    Loc.F("Last week: {0:0.#} hours, mostly {1}.", hours, games.FirstOrDefault()?.Game ?? ""),
                    Loc.T("Open the report"), () => Navigate("report", "last"));
            }
        }
        catch { }
    }

    void VersionChip_Hover(object sender, MouseEventArgs e) =>
        VersionChip.Background = VersionChip.IsMouseOver ? (Brush)FindResource("Surface2Brush") : Brushes.Transparent;

    /// <summary>Checks for an update right away (Settings' "Check now").</summary>
    public void CheckForUpdatesNow() => Version_Click(null, null);

    /// <summary>Clicking the version number checks for an update right away (even one you skipped).</summary>
    async void Version_Click(object sender, MouseButtonEventArgs e)
    {
        if (UpdateBar.Visibility == Visibility.Visible) return;
        Toast(Loc.T("Checking for updates…"), ToastKind.Info);
        var found = await CheckForUpdate(true);
        if (found == null) Toast(Loc.T("Couldn't check for updates. Check your internet connection and try again."), ToastKind.Warning);
        else if (found == false) Toast(Loc.F("You have the newest Vanta ({0}).", Updater.CurrentVersion));
    }

    /// <summary>Shows the update bar when a newer Pulse is out. True: found one; false: up to date; null: couldn't check.</summary>
    async Task<bool?> CheckForUpdate(bool manual)
    {
        {
            _lastUpdateCheck = DateTime.UtcNow;
            var st = TweakEngine.State.Settings;
            if ((!manual && !st.CheckForUpdates) || UpdateBar.Visibility == Visibility.Visible) return false;
            var latest = await Updater.LatestVersion();
            if (latest == null) return null;
            if (!Updater.IsNewer(latest, Updater.CurrentVersion) || (!manual && latest == st.SkippedVersion)) return false;
            _newVersion = latest;
            UpdateTitle.Text = Loc.F("Vanta {0} is out", latest);
            UpdateText.Text = Loc.F("You have {0}. Your settings and clips stay as they are, and Vanta restarts by itself.", Updater.CurrentVersion);
            UpdateBar.Visibility = Visibility.Visible;
            return true;
        }
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        // Pressing it again does nothing while it downloads (it used to cancel, so a second press undid the first).
        if (_newVersion == null || _updateCancel != null) return;
        _updateCancel = new CancellationTokenSource();
        UpdateBtn.IsEnabled = false;
        UpdateBtn.Content = Loc.T("Downloading…");
        UpdateLaterBtn.Visibility = UpdateSkipBtn.Visibility = Visibility.Collapsed;
        UpdateCancelBtn.Visibility = Visibility.Visible;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateText.Text = Loc.T("Downloading the update…");
        var progress = new Progress<(long Got, long Total)>(p =>
        {
            if (p.Total > 0) UpdateFill.Width = ((FrameworkElement)UpdateFill.Parent).ActualWidth * p.Got / p.Total;
            UpdateBtn.Content = p.Total > 0 ? Loc.F("Downloading… {0}%", (int)(p.Got * 100 / p.Total)) : Loc.T("Downloading…");
            UpdateText.Text = p.Total > 0 ? Loc.F("{0} of {1}", Format.Bytes(p.Got), Format.Bytes(p.Total)) : Format.Bytes(p.Got);
        });
        var error = await Updater.Install(_newVersion, progress, _updateCancel.Token);
        _updateCancel = null;
        UpdateCancelBtn.Visibility = Visibility.Collapsed;
        UpdateLaterBtn.Visibility = UpdateSkipBtn.Visibility = Visibility.Visible;
        UpdateBtn.IsEnabled = true;
        if (error == null)
        {
            UpdateText.Text = Loc.T("Restarting into the new version…");
            PrepareForExit();
            QuitApp();
            Application.Current.Shutdown();
            return;
        }
        UpdateText.Text = Loc.T(error);
        UpdateBtn.Content = Loc.T("Try again");
        UpdateLaterBtn.IsEnabled = UpdateSkipBtn.IsEnabled = true;
        UpdateProgress.Visibility = Visibility.Collapsed;
    }

    void UpdateLater_Click(object sender, RoutedEventArgs e) => UpdateBar.Visibility = Visibility.Collapsed;

    void UpdateCancel_Click(object sender, RoutedEventArgs e) => _updateCancel?.Cancel();

    void UpdateSkip_Click(object sender, RoutedEventArgs e)
    {
        TweakEngine.State.Settings.SkippedVersion = _newVersion ?? "";
        TweakEngine.Save();
        UpdateBar.Visibility = Visibility.Collapsed;
    }
}
