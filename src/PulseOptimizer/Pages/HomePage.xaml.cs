using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Pulse.Core;
using Pulse.Core.Games;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>The dashboard: PC health, live load, shortcuts and the game library.</summary>
public partial class HomePage : UserControl, IPage
{
    bool _loaded;

    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            LiveStats.Updated += UpdateLive;
            DiagnosePage.Completed += ShowHealth;
            LiveDot.BeginAnimation(OpacityProperty, Motion.Idle(new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }, 20));
            UpdateLive();
        };
        Unloaded += (_, _) =>
        {
            LiveStats.Updated -= UpdateLive;
            DiagnosePage.Completed -= ShowHealth;
        };
    }

    void StartupOn_Click(object sender, RoutedEventArgs e)
    {
        if (AppStartup.Set(true))
        {
            StartupCard.Visibility = Visibility.Collapsed;
            MainWindow.Instance.Toast(Loc.T("Pulse will start with Windows, in the tray."));
        }
        else MainWindow.Instance.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning);
    }

    void StartupDismiss_Click(object sender, RoutedEventArgs e)
    {
        TweakEngine.State.Settings.StartupCardDismissed = true;
        TweakEngine.Save();
        StartupCard.Visibility = Visibility.Collapsed;
    }

    public async void OnShown(object parameter)
    {
        var hour = DateTime.Now.Hour;
        Greeting.Text = Loc.T(hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening");
        ShowHealth();
        UpdateStats();
        StartupCard.Visibility = AppStartup.IsOn || TweakEngine.State.Settings.StartupCardDismissed || TweakEngine.State.Settings.AskedStartWithWindows ? Visibility.Collapsed : Visibility.Visible;

        if (!_loaded)
        {
            _loaded = true;
            var (cpu, gpu, ram, os) = await Task.Run(() => (SystemInfo.Cpu, SystemInfo.GpuText, Format.Bytes(SystemInfo.TotalRam, 0), SystemInfo.OsName));
            PcLine.Text = Loc.F("{0} on {1}", cpu, os);
            CpuName.Text = cpu;
            GpuName.Text = gpu;
            RamName.Text = Loc.F("{0} installed", ram);
        }

        var games = await LatencyPlan.GamesAsync();
        GamesLoading.Visibility = Visibility.Collapsed;
        var real = games.Where(g => !g.Game.IsAddTile && g.Game.Id != "other").ToList();
        // Your own games first; fill up to 8 with supported ones so the strip is never empty.
        var mine = real.Where(g => g.Installed || g.Running).ToList();
        GameStrip.ItemsSource = mine.Concat(real.Except(mine)).Take(Math.Max(8, mine.Count)).ToList();
        ShowHero(real);
        int installed = real.Count(g => g.Installed);
        GameStat.Text = installed == 0 ? Loc.F("{0} games supported", real.Count) : Loc.F("{0} installed, {1} supported", installed, real.Count);
    }

    void UpdateStats()
    {
        var d = SystemInfo.SystemDrive;
        DeclutterStat.Text = Loc.F("{0} free on {1}", Format.Bytes(d.AvailableFreeSpace), d.Name.TrimEnd('\\'));
        int n = TweakEngine.State.Applied.Count;
        TweakStat.Text = n == 0 ? Loc.T("None applied yet") : Loc.F("{0} applied, all undoable", n);
        var c = TweakEngine.State.Clips;
        ClipStat.Text = c is { Enabled: true }
            ? Loc.F("{0} saves the last {1} s", ClipsService.HotkeyText(c.HotkeyModifiers, c.HotkeyKey), c.ReplaySeconds)
            : Loc.T("Save your best moments with a hotkey");
    }

    void UpdateLive()
    {
        ClipsUse.Text = ClipsService.State == ClipsState.Recording
            ? Loc.F("Clips is using {0}% CPU and {1}", ClipsService.CpuPercent.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture), Format.Bytes(ClipsService.TotalMemory))
            : Loc.T(TweakEngine.State.Clips is { Enabled: true } ? "Clips is waiting for a game. It uses nothing until then." : "Clips is off. It uses nothing until you turn it on.");
        if (LiveStats.Cpu.Count == 0) return;
        CpuText.Text = $"{LiveStats.CpuNow * 100:0}%";
        GpuText.Text = LiveStats.GpuNow is double g ? $"{g * 100:0}%" : "n/a";
        RamText.Text = $"{LiveStats.RamNow * 100:0}%";
        RamName.Text = Loc.F("{0} of {1} in use", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0));
        CpuSpark.SetValues(LiveStats.Cpu);
        GpuSpark.SetValues(LiveStats.Gpu);
        RamSpark.SetValues(LiveStats.Ram);
    }

    void ShowHealth()
    {
        var f = DiagnosePage.Last;
        if (f == null || f.Count == 0) return;
        int ok = f.Count(x => x.Severity == Severity.Ok);
        var issues = f.Where(x => x.Severity is Severity.Problem or Severity.Check).OrderBy(x => x.Severity == Severity.Problem ? 0 : 1).ThenBy(x => x.Rank).ToList();
        HealthBig.Text = $"{ok}/{f.Count}";
        HealthSmall.Text = Loc.T("checks pass");
        HealthRing.Value = 0;
        HealthRing.AnimateTo(100.0 * ok / f.Count);
        HealthTitle.Text = issues.Count == 0 ? Loc.T("Everything looks good") : issues.Count == 1 ? Loc.T("1 thing to fix") : Loc.F("{0} things to fix", issues.Count);
        HealthText.Text = Loc.T(issues.Count == 0 ? "No problems found in the last checkup." : "The biggest ones first:");
        IssueList.ItemsSource = issues.Take(3).ToList();
        HealthBtnText.Text = Loc.T(issues.Count == 0 ? "Run again" : "Fix these now");
    }

    void Health_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance.Navigate("diagnose", DiagnosePage.Last == null ? "run" : null);

    void Tile_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance.Navigate((sender as FrameworkElement)?.Tag as string);

    // ───────── The hero ─────────

    Action _heroAction = () => MainWindow.Instance.Navigate("diagnose");
    GameBanner _banner;

    /// <summary>
    /// The game you played last (from the play sessions Pulse records for the weekly report): its art, how it ran,
    /// and a button to optimize it. Before any session it stays the welcome: run a checkup.
    /// </summary>
    void ShowHero(List<GameItem> games)
    {
        var sessions = TweakEngine.State.Report?.Sessions;
        var last = sessions?.Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game)).OrderByDescending(x => x.End).FirstOrDefault();
        if (last == null) return;
        var item = games.FirstOrDefault(g => g.Game.IsNamed(last.Game) || string.Equals(g.Name, last.Game, StringComparison.OrdinalIgnoreCase));
        string name = item?.Name ?? last.Game;

        // The game's banner (the same one each game has on the Games page) takes the welcome's place.
        if (Hero.Parent is Panel host)
        {
            _banner ??= new GameBanner(320);
            if (_banner.Parent == null) host.Children.Insert(host.Children.IndexOf(Hero), _banner);
            Hero.Visibility = Visibility.Collapsed;
            _banner.Show(item, name, Loc.T("Continue playing"), GameBanner.SessionsOf(item?.Game, name));
            _banner.ClearButtons();
            if (item != null) { var gid = item.Game.Id; _banner.AddButton(Loc.F("Optimize {0}", name), true, () => MainWindow.Instance.Navigate("games", gid)); }
            _banner.AddButton(Loc.T("Your games"), item == null, () => MainWindow.Instance.Navigate("games"));
            return;
        }

        HeroKicker.Text = Loc.T("Continue playing");
        HeroTitle.Text = name;
        HeroMeta.Text = Loc.F("Last played {0}, for {1}.", Ago(last.End), Duration(last.Minutes));

        // How it ran: average, 1% low, and a plain word for how smooth that is.
        HeroStats.Children.Clear();
        if (last.HasFps)
        {
            double ratio = last.AvgFps > 0 ? last.Low1 / last.AvgFps : 0;
            var (word, brush) = ratio >= 0.7 ? ("Smooth", "GoodBrush") : ratio >= 0.5 ? ("Some stutter", "WarnBrush") : ("Choppy", "BadBrush");
            HeroStats.Children.Add(Stat(last.AvgFps, Loc.T("average FPS"), 0));
            HeroStats.Children.Add(Stat(last.Low1, Loc.T("1% low"), 90));
            HeroStats.Children.Add(Stat(Loc.T(word), Loc.T("how it felt"), brush));
        }
        else HeroStats.Children.Add(Stat(Duration(last.Minutes), Loc.T("played"), null));
        HeroStats.Visibility = Visibility.Visible;

        if (item != null)
        {
            HeroBtnText.Text = Loc.F("Optimize {0}", name);
            var id = item.Game.Id;
            _heroAction = () => MainWindow.Instance.Navigate("games", id);
        }

        // Art: Steam's wide hero when this PC has it; otherwise the game's colors with its cover standing on the right.
        var wide = item == null ? null : GameArt.Hero(item.Game);
        if (wide != null)
        {
            HeroArt.Background = new System.Windows.Media.ImageBrush(wide) { Stretch = System.Windows.Media.Stretch.UniformToFill, AlignmentX = System.Windows.Media.AlignmentX.Right };
            // The art settles in: it fades up while easing back from a slight zoom.
            var zoom = new System.Windows.Media.ScaleTransform(1.08, 1.08);
            HeroArt.RenderTransform = zoom;
            HeroArt.BeginAnimation(OpacityProperty, Motion.FromTo(0, 0.95, 700, Motion.Out));
            zoom.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, Motion.FromTo(1.08, 1, 1600));
            zoom.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, Motion.FromTo(1.08, 1, 1600));
            HeroLight.Visibility = Visibility.Collapsed;
        }
        else if (item != null)
        {
            HeroBase.Background = item.Tint;
            if (item.Tint is System.Windows.Media.SolidColorBrush tint) HeroLightStop.Color = System.Windows.Media.Color.FromArgb(0x66, tint.Color.R, tint.Color.G, tint.Color.B);
            var cover = item.CoverImage ?? GameArt.Bundled(item.Name);
            if (cover != null)
            {
                HeroCoverCard.Background = new System.Windows.Media.ImageBrush(cover) { Stretch = System.Windows.Media.Stretch.UniformToFill };
                HeroCoverCard.Visibility = Visibility.Visible;
                // The cover drops into place with a little spring.
                var lift = new System.Windows.Media.TranslateTransform();
                HeroCoverCard.RenderTransform = new System.Windows.Media.TransformGroup { Children = { new System.Windows.Media.RotateTransform(4), lift } };
                HeroCoverCard.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 400, Motion.Out, 120));
                lift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, Motion.FromTo(40, 0, 900, Motion.Snap, 120));
            }
        }
    }

    /// <summary>A number that counts up as the hero comes in.</summary>
    FrameworkElement Stat(double value, string label, double delay)
    {
        var el = Stat("0", label, null);
        Motion.CountUp((TextBlock)((StackPanel)el).Children[0], value, "0", 1100, 250 + delay);
        return el;
    }

    FrameworkElement Stat(string value, string label, string brush)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 32, 0) };
        sp.Children.Add(new TextBlock
        {
            Text = value, FontFamily = (System.Windows.Media.FontFamily)FindResource("DisplayFont"), FontSize = 24, FontWeight = FontWeights.Bold,
            Foreground = (System.Windows.Media.Brush)FindResource(brush ?? "TextBrush"),
        });
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = (System.Windows.Media.Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
        return sp;
    }

    static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 60) return Loc.T("just now");
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return Loc.T("yesterday");
        return Loc.F("{0} days ago", (int)d.TotalDays);
    }

    static string Duration(double minutes) => minutes < 60 ? Loc.F("{0} min", (int)Math.Round(minutes)) : Loc.F("{0} h {1} min", (int)(minutes / 60), (int)Math.Round(minutes % 60));

    void HeroBtn_Click(object sender, RoutedEventArgs e) => _heroAction();

    void Game_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GameItem g) MainWindow.Instance.Navigate("games", g.Game.Id);
    }
}
