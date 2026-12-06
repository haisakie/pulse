using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Games;
using Pulse.Core.Reports;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Home, editorial: your last game as one big number and a sentence, its frame-time line, the numbers that matter in a
/// row, then your PC right now, the checkup and your latest clips. Everything heavy (games, clip files, thumbnails,
/// hardware names) loads off the UI thread; entrances animate opacity and transforms only, so the page stays smooth.
/// </summary>
public partial class HomePage : UserControl, IPage
{
    bool _loaded, _animatedIn;
    Action _mainAction = () => MainWindow.Instance.Navigate("diagnose", DiagnosePage.Last == null ? "run" : null);

    public HomePage()
    {
        InitializeComponent();
        // Load bars grow with a scale transform (no layout pass per frame).
        foreach (var bar in new[] { CpuBar, GpuBar, RamBar })
        {
            bar.Width = double.NaN;
            bar.HorizontalAlignment = HorizontalAlignment.Stretch;
            bar.RenderTransformOrigin = new Point(0, 0.5);
            bar.RenderTransform = new ScaleTransform(0, 1);
        }
        Loaded += (_, _) =>
        {
            LiveStats.Updated += UpdateLive;
            DiagnosePage.Completed += ShowHealth;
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
            MainWindow.Instance.Toast(Loc.T("Vanta will start with Windows, in the tray."));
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
        StartupCard.Visibility = AppStartup.IsOn || TweakEngine.State.Settings.StartupCardDismissed || TweakEngine.State.Settings.AskedStartWithWindows ? Visibility.Collapsed : Visibility.Visible;
        ShowHealth();
        ShowSession(null);   // straight away from saved data; the game's name and button follow once games are known
        AnimateIn();
        _ = LoadClipsAsync();

        if (!_loaded)
        {
            _loaded = true;
            var (cpu, gpu) = await Task.Run(() => (SystemInfo.Cpu, SystemInfo.GpuText));
            CpuName.Text = cpu;
            GpuName.Text = gpu;
        }

        try
        {
            var games = await LatencyPlan.GamesAsync();
            ShowSession(games.Where(g => !g.Game.IsAddTile && g.Game.Id != "other").ToList());
        }
        catch { }
    }

    /// <summary>The first time Home shows: headline, chart and rows rise a few pixels while fading up, one after another.</summary>
    void AnimateIn()
    {
        if (_animatedIn) return;
        _animatedIn = true;
        int i = 0;
        foreach (FrameworkElement el in new FrameworkElement[] { Kick, Headline, Lede, Chart, MetricsRow })
        {
            var t = new TranslateTransform(0, 10);
            el.RenderTransform = t;
            el.Opacity = 0;
            double delay = 40 + i++ * 55;
            el.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 380, Motion.Out, delay));
            t.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(10, 0, 520, Motion.Glide, delay));
        }
    }

    // ───────── The headline: your last game ─────────

    PlaySession LastSession() =>
        TweakEngine.State.Report?.Sessions?
            .Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game))
            .OrderByDescending(x => x.End).FirstOrDefault();

    void ShowSession(List<GameItem> games)
    {
        var last = LastSession();
        if (last == null) { ShowWelcome(); return; }

        var item = games?.FirstOrDefault(g => g.Game.IsNamed(last.Game) || string.Equals(g.Name, last.Game, StringComparison.OrdinalIgnoreCase));
        string name = item?.Name ?? last.Game;
        Kick.Text = Loc.F("{0} in {1} · {2}", Cap(Ago(last.End)), name, Duration(last.Minutes));

        if (last.HasFps)
        {
            HeadNum.Text = $"{last.AvgFps:0}";
            HeadUnit.Text = " fps";
            var (word, _) = GameBanner.Feel(last);
            (LedeStrong.Text, LedeRest.Text) = word switch
            {
                "Smooth" => (Loc.T("It ran smooth."), Loc.F("Your slowest moments still held {0} fps.", $"{last.Low1:0}")),
                "Some stutter" => (Loc.T("Mostly smooth, with a few hitches."), Loc.F("Your slowest moments dropped to {0} fps.", $"{last.Low1:0}")),
                _ => (Loc.T("It ran rough."), Loc.F("Your slowest moments fell to {0} fps. Optimizing the game usually helps.", $"{last.Low1:0}")),
            };
        }
        else
        {
            HeadNum.Text = Duration(last.Minutes);
            HeadUnit.Text = "";
            LedeStrong.Text = Loc.F("You played {0}.", name);
            LedeRest.Text = Loc.T("Vanta couldn't read the frame rate for this one, so there's no smoothness score.");
        }

        ShowChart(last);
        ShowMetrics(last);

        if (item != null)
        {
            var id = item.Game.Id;
            MainBtnText.Text = Loc.F("Optimize {0}", name);
            _mainAction = () => MainWindow.Instance.Navigate("games", id);
        }
    }

    void ShowWelcome()
    {
        Kick.Text = Loc.T("Welcome to Vanta");
        HeadNum.Text = Loc.T("Ready");
        HeadUnit.Text = "";
        LedeStrong.Text = Loc.T("Play a game and Vanta shows how smooth it ran.");
        LedeRest.Text = Loc.T("Every match: your frame rate, your slowest moments and any stutter you'd feel.");
        Chart.SetValues(null);
        ChartEmpty.Visibility = Visibility.Visible;
        ChartAvg.Text = ChartStart.Text = ChartMid.Text = ChartEnd.Text = "";
        MetricsRow.Visibility = Visibility.Collapsed;
        MainBtnText.Text = Loc.T("Run a checkup");
    }

    void ShowChart(PlaySession s)
    {
        var line = s.FrameTimeline;
        if (line is { Count: >= 2 })
        {
            Chart.SetValues(line);
            ChartEmpty.Visibility = Visibility.Collapsed;
            ChartAvg.Text = Loc.F("{0} MS AVG", (line.Average()).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture));
            var start = s.Start;
            ChartStart.Text = start.ToString("t");
            ChartMid.Text = start.AddMinutes(s.Minutes / 2).ToString("t");
            ChartEnd.Text = s.End.ToString("t");
        }
        else
        {
            // Sessions from before the line was recorded: say so instead of drawing a made-up one.
            Chart.SetValues(null);
            ChartEmpty.Visibility = Visibility.Visible;
            ChartEmpty.Text = Loc.T("Your next game draws its frame-time line here. Flat is smooth; spikes are hitches.");
            ChartAvg.Text = s.HasFps && s.AvgFps > 0 ? Loc.F("{0} MS AVG", (1000 / s.AvgFps).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)) : "";
            ChartStart.Text = ChartMid.Text = ChartEnd.Text = "";
        }
    }

    void ShowMetrics(PlaySession s)
    {
        Metrics.Children.Clear();
        MetricsRow.Visibility = Visibility.Visible;
        if (s.HasFps)
        {
            Metrics.Children.Add(Metric($"{s.AvgFps:0}", Loc.T("Average FPS"), null));
            Metrics.Children.Add(Metric($"{s.Low1:0}", Loc.T("1% low"), null));
            if (s.AvgFps > 0) Metrics.Children.Add(Metric(Loc.F("{0} ms", (1000 / s.AvgFps).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)), Loc.T("Frame time"), null));
            // Older sessions didn't count hitches; a "0" there would contradict how it felt.
            if (s.HitchesCounted) Metrics.Children.Add(Metric($"{s.Stutters}", Loc.T("Stutters"), s.Stutters > 0 ? "WarnBrush" : null));
            Metrics.Children.Add(Metric(Duration(s.Minutes), Loc.T("Played"), null));
            var (word, brush) = GameBanner.Feel(s);
            FeltDot.Fill = (Brush)FindResource(brush);
            FeltText.Text = word switch { "Smooth" => Loc.T("Felt smooth"), "Some stutter" => Loc.T("Some stutter"), _ => Loc.T("Felt choppy") };
            FeltDot.Visibility = FeltText.Visibility = Visibility.Visible;
        }
        else
        {
            Metrics.Children.Add(Metric(Duration(s.Minutes), Loc.T("Played"), null));
            Metrics.Children.Add(Metric(Ago(s.End), Loc.T("Last played"), null));
            FeltDot.Visibility = FeltText.Visibility = Visibility.Collapsed;
        }
    }

    FrameworkElement Metric(string value, string label, string brush)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 56, 0) };
        sp.Children.Add(new TextBlock
        {
            Text = value, FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 24, FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource(brush ?? "TextBrush"),
        });
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 4, 0, 0) });
        return sp;
    }

    void MainBtn_Click(object sender, RoutedEventArgs e) => _mainAction();
    void AllGames_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.Navigate("games");

    // ───────── Your PC right now ─────────

    void UpdateLive()
    {
        if (LiveStats.Cpu.Count == 0) return;
        CpuText.Text = $"{LiveStats.CpuNow * 100:0}%";
        GpuText.Text = LiveStats.GpuNow is double g ? $"{g * 100:0}%" : "n/a";
        RamText.Text = $"{LiveStats.RamNow * 100:0}%";
        RamName.Text = Loc.F("{0} of {1} in use", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0));
        Grow(CpuBar, LiveStats.CpuNow);
        Grow(GpuBar, LiveStats.GpuNow ?? 0);
        Grow(RamBar, LiveStats.RamNow);
    }

    static void Grow(FrameworkElement bar, double v)
    {
        if (bar.RenderTransform is ScaleTransform st)
            st.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(Math.Clamp(v, 0, 1), 450, Motion.Out));
    }

    void Monitor_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainWindow.Instance.Navigate("monitor");

    // ───────── Checkup ─────────

    void ShowHealth()
    {
        var f = DiagnosePage.Last;
        if (f == null || f.Count == 0)
        {
            CheckText.Text = Loc.T("Not run yet. In about a minute Vanta looks for real problems, like a monitor stuck at 60 Hz or memory running slow.");
            return;
        }
        var issues = f.Where(x => x.Severity is Severity.Problem or Severity.Check).OrderBy(x => x.Severity == Severity.Problem ? 0 : 1).ThenBy(x => x.Rank).ToList();
        int ok = f.Count(x => x.Severity == Severity.Ok);
        CheckWhen.Text = Loc.F("{0} of {1} pass", ok, f.Count);
        CheckText.Inlines.Clear();
        if (issues.Count == 0) CheckText.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Everything looks good. No problems in the last checkup.")));
        else
        {
            CheckText.Inlines.Add(new System.Windows.Documents.Run(issues.Count == 1 ? Loc.T("1 thing to fix") : Loc.F("{0} things to fix", issues.Count)) { Foreground = (Brush)FindResource("TextBrush") });
            CheckText.Inlines.Add(new System.Windows.Documents.Run(Loc.T(", the biggest first:")));
        }
        IssueList.ItemsSource = issues.Take(3).ToList();
        CheckBtnText.Text = Loc.T(issues.Count == 0 ? "Run it again  →" : "Fix these  →");
    }

    void Health_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance.Navigate("diagnose", DiagnosePage.Last == null ? "run" : null);

    // ───────── Recent clips ─────────

    sealed record ClipRow(string Path, string Title, string Meta, string Length, ImageSource Thumb);

    async Task LoadClipsAsync()
    {
        List<ClipRow> rows;
        try
        {
            var s = TweakEngine.State.Clips ??= new ClipSettings();
            rows = await Task.Run(() => ClipLibrary.List(s)
                .OrderByDescending(c => c.Created).Take(3)
                .Select(c => new ClipRow(c.Path, c.Heading, Loc.F("{0} · {1}", c.Game, Ago(c.Created)),
                    c.Seconds > 0 ? $"{(int)c.Seconds / 60}:{(int)c.Seconds % 60:00}" : "",
                    ClipsPage.LoadImage(c.Thumbnail)))   // frozen, so safe to hand to the UI thread
                .ToList());
        }
        catch { rows = new(); }

        ClipList.ItemsSource = rows;
        ClipsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Count == 0)
        {
            var c = TweakEngine.State.Clips;
            ClipsEmpty.Text = c is { Enabled: true }
                ? Loc.F("No clips yet. Press {0} in a game to save the last {1} seconds.", ClipsService.HotkeyText(c.HotkeyModifiers, c.HotkeyKey), c.ReplaySeconds)
                : Loc.T("Clips is off. Turn it on to save your best moments with a hotkey.");
        }
    }

    void Clip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ClipRow r) MainWindow.Instance.Navigate("clips", "open:" + r.Path);
    }

    void Clips_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.Navigate("clips");

    // ───────── Helpers ─────────

    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s[1..];

    static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 60) return Loc.T("just now");
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return Loc.T("yesterday");
        return Loc.F("{0} days ago", (int)d.TotalDays);
    }

    static string Duration(double minutes) => minutes < 60 ? Loc.F("{0} min", (int)Math.Round(minutes)) : Loc.F("{0} h {1} min", (int)(minutes / 60), (int)Math.Round(minutes % 60));
}
