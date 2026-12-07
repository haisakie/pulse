using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Games;
using Pulse.Core.Reports;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Home, editorial: your last game as one big line over its own art, its frame-time line (or your week of play),
/// the numbers that matter in a row, your latest clips as pictures, then your PC right now, the checkup and the rest
/// of Vanta one click away. Everything heavy (games, clip files, pictures, hardware names) loads off the UI thread;
/// motion is opacity and transforms only.
/// </summary>
public partial class HomePage : UserControl, IPage
{
    bool _loaded;
    Action _mainAction = () => MainWindow.Instance.Navigate("diagnose", DiagnosePage.Last == null ? "run" : null);
    string _artFor;          // the game whose art is showing
    bool _artFromGame;       // true when it's the game's own header (a clip frame may replace anything less)

    public HomePage()
    {
        InitializeComponent();
        // Load bars grow with a scale transform (no layout pass per frame).
        foreach (var bar in new[] { CpuBar, GpuBar, RamBar, DiskBar })
        {
            bar.HorizontalAlignment = HorizontalAlignment.Stretch;
            bar.RenderTransformOrigin = new Point(0, 0.5);
            bar.RenderTransform = new ScaleTransform(0, 1);
        }
        BuildTools();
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
        ShowSession(null);   // straight away from saved data; the game's name, art and button follow once games are known
        _ = LoadClipsAsync();
        _ = ShowDiskAsync();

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

    // ───────── The headline: your last game ─────────

    static List<PlaySession> Sessions() =>
        TweakEngine.State.Report?.Sessions?.Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game)).ToList() ?? new();

    void ShowSession(List<GameItem> games)
    {
        var last = Sessions().OrderByDescending(x => x.End).FirstOrDefault();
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
            // No frame rate for this one: the game itself is the headline.
            HeadNum.Text = name;
            HeadUnit.Text = "";
            LedeStrong.Text = Loc.F("{0} played, {1}.", Duration(last.Minutes), Ago(last.End));
            LedeRest.Text = Loc.T("Vanta couldn't read its frame rate this time, so there's no smoothness score.");
        }

        ShowChart(last);
        ShowMetrics(last);
        if (games != null) ShowGameArt(item, last.Game);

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
        Chart.Visibility = Visibility.Visible;
        WeekBars.Visibility = Visibility.Collapsed;
        ChartEmpty.Visibility = Visibility.Visible;
        ChartTitle.Text = Loc.T("FRAME TIME");
        ChartAvg.Text = ChartStart.Text = ChartMid.Text = ChartEnd.Text = "";
        MetricsRow.Visibility = Visibility.Collapsed;
        MainBtnText.Text = Loc.T("Run a checkup");
    }

    void ShowChart(PlaySession s)
    {
        var line = s.FrameTimeline;
        if (line is { Count: >= 2 })
        {
            ChartTitle.Text = Loc.T("FRAME TIME");
            Chart.Visibility = Visibility.Visible;
            Chart.SetValues(line);
            WeekBars.Visibility = ChartEmpty.Visibility = Visibility.Collapsed;
            ChartAvg.Text = Loc.F("{0} MS AVG", line.Average().ToString("0.0", System.Globalization.CultureInfo.CurrentCulture));
            ChartStart.Text = s.Start.ToString("t");
            ChartMid.Text = s.Start.AddMinutes(s.Minutes / 2).ToString("t");
            ChartEnd.Text = s.End.ToString("t");
        }
        else ShowWeek();   // no line for this game: your week of play fills the slot instead of an empty box
    }

    /// <summary>The last seven days of play, a bar a day (today in full violet), with the hours on top.</summary>
    void ShowWeek()
    {
        Chart.Visibility = ChartEmpty.Visibility = Visibility.Collapsed;
        WeekBars.Visibility = Visibility.Visible;
        ChartStart.Text = ChartMid.Text = ChartEnd.Text = "";
        var today = DateTime.Today;
        var all = Sessions();
        var days = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).ToList();
        var minutes = days.Select(d => all.Where(s => s.End.Date == d).Sum(s => s.Minutes)).ToList();
        double total = minutes.Sum(), max = Math.Max(30, minutes.Max());
        ChartTitle.Text = Loc.T("THIS WEEK");
        ChartAvg.Text = Loc.F("{0} PLAYED", Duration(total).ToUpper(System.Globalization.CultureInfo.CurrentCulture));

        WeekBars.Children.Clear();
        WeekBars.ColumnDefinitions.Clear();
        WeekBars.RowDefinitions.Clear();
        WeekBars.RowDefinitions.Add(new RowDefinition());
        WeekBars.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
        var accent = (Brush)FindResource("AccentBrush");
        for (int i = 0; i < 7; i++)
        {
            WeekBars.ColumnDefinitions.Add(new ColumnDefinition());
            var bar = new Border
            {
                Background = accent, Opacity = i == 6 ? 1 : 0.45, CornerRadius = new CornerRadius(2, 2, 0, 0), Margin = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(2, 70 * minutes[i] / max),
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 0),
                ToolTip = $"{days[i]:dddd}: {Duration(minutes[i])}",
            };
            Grid.SetColumn(bar, i);
            WeekBars.Children.Add(bar);
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 620, Motion.Glide, 120 + i * 40));
            var day = new TextBlock
            {
                Text = days[i].ToString("ddd", System.Globalization.CultureInfo.CurrentCulture)[..1].ToUpper(System.Globalization.CultureInfo.CurrentCulture),
                FontSize = 11, Foreground = (Brush)FindResource(i == 6 ? "TextBrush" : "TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            };
            Grid.SetColumn(day, i);
            Grid.SetRow(day, 1);
            WeekBars.Children.Add(day);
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
            // No frame rate: your week in numbers instead.
            var week = Sessions().Where(x => x.End >= DateTime.Today.AddDays(-6)).ToList();
            Metrics.Children.Add(Metric(Duration(s.Minutes), Loc.T("This session"), null));
            Metrics.Children.Add(Metric(Duration(week.Sum(x => x.Minutes)), Loc.T("Played this week"), null));
            Metrics.Children.Add(Metric($"{week.Count}", Loc.T("Sessions this week"), null));
            Metrics.Children.Add(Metric($"{week.Select(x => x.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count()}", Loc.T("Games this week"), null));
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

    // ───────── The art behind the headline ─────────

    /// <summary>The game's own wide header art (Steam), else its cover; a frame from your latest clip of it can replace
    /// the cover once clips load (see <see cref="LoadClipsAsync"/>).</summary>
    void ShowGameArt(GameItem item, string game)
    {
        if (_artFor == game && _artFromGame) return;
        var hero = item == null ? null : GameArt.Hero(item.Game);
        if (hero != null) { SetArt(hero, game, true); return; }
        if (_artFor != game && item?.CoverImage is ImageSource cover) SetArt(cover, game, false);
    }

    void SetArt(ImageSource img, string game, bool fromGame)
    {
        _artFor = game;
        _artFromGame = fromGame;
        HeroArtImage.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
        // Settles in: fades up while easing back from a slight zoom.
        var zoom = new ScaleTransform(1.06, 1.06);
        HeroArt.RenderTransformOrigin = new Point(1, 0.5);
        HeroArt.RenderTransform = zoom;
        HeroArt.BeginAnimation(OpacityProperty, Motion.To(1, 700, Motion.Out));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 1600));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 1600));
    }

    static ImageSource LoadWide(string path)
    {
        if (path == null || !System.IO.File.Exists(path)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            img.DecodePixelWidth = 1280;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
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

    async Task ShowDiskAsync()
    {
        try
        {
            var (free, total, name) = await Task.Run(() => { var d = SystemInfo.SystemDrive; return (d.AvailableFreeSpace, d.TotalSize, d.Name.TrimEnd('\\')); });
            if (total <= 0) return;
            double used = 1 - (double)free / total;
            DiskName.Text = Loc.F("{0} free on {1}", Format.Bytes(free), name);
            DiskText.Text = $"{used * 100:0}%";
            Grow(DiskBar, used);
            if (_debloatStatus != null) _debloatStatus.Text = Loc.F("{0} free on {1}", Format.Bytes(free), name);
        }
        catch { }
    }

    static void Grow(FrameworkElement bar, double v)
    {
        if (bar.RenderTransform is ScaleTransform st)
            st.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(Math.Clamp(v, 0, 1), 450, Motion.Out));
    }

    void Monitor_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainWindow.Instance.Navigate("monitor");
    void Debloat_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainWindow.Instance.Navigate("cleanup");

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

    // ───────── More in Vanta ─────────

    TextBlock _debloatStatus;

    /// <summary>The tools people come back for, each a row with what it does: one click to any of them.</summary>
    void BuildTools()
    {
        var tools = new (string Key, string Icon, string Name, string Line)[]
        {
            ("cleanup", "cleanup", "Debloat", "Free up space safely"),
            ("startup", "startup", "Startup apps", "Choose what starts with Windows"),
            ("macros", "macros", "Macros", "Clickers, key sequences, G Hub scripts"),
            ("crosshair", "crosshair", "Crosshair", "An overlay crosshair for any game"),
            ("speed", "measure", "Speed test", "Download, upload, ping and lag"),
            ("gpu", "tweaks", "GPU tuning", "Your graphics card's best settings for games"),
        };
        foreach (var t in tools)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new LineIcon { Kind = t.Icon, Width = 16, Height = 16, Foreground = (Brush)FindResource("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = Loc.T(t.Name), FontSize = 14, FontWeight = FontWeights.Medium });
            var line = new TextBlock { Text = Loc.T(t.Line), FontSize = 11.5, Foreground = (Brush)FindResource("TextFaintBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            if (t.Key == "cleanup") _debloatStatus = line;
            words.Children.Add(line);
            Grid.SetColumn(words, 1);
            grid.Children.Add(words);
            var arrow = new TextBlock { Text = "→", FontSize = 14, Foreground = (Brush)FindResource("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 2);
            grid.Children.Add(arrow);
            var key = t.Key;
            var row = new Button { Style = (Style)FindResource("RowButton"), Content = grid };
            row.Click += (_, _) => MainWindow.Instance.Navigate(key);
            ToolList.Children.Add(row);
        }
    }

    // ───────── Recent clips ─────────

    sealed record ClipRow(string Path, string Title, string Meta, string Length, ImageSource Thumb);

    async Task LoadClipsAsync()
    {
        List<ClipRow> rows;
        string game = Sessions().OrderByDescending(x => x.End).FirstOrDefault()?.Game;
        ImageSource frame = null;
        try
        {
            var s = TweakEngine.State.Clips ??= new ClipSettings();
            (rows, frame) = await Task.Run(() =>
            {
                var list = ClipLibrary.List(s).OrderByDescending(c => c.Created).ToList();
                var r = list.Take(4)
                    .Select(c => new ClipRow(c.Path, c.Heading, Loc.F("{0} · {1}", c.Game, Ago(c.Created)),
                        c.Seconds > 0 ? $"{(int)c.Seconds / 60}:{(int)c.Seconds % 60:00}" : "",
                        ClipsPage.LoadImage(c.Thumbnail)))   // frozen, so safe to hand to the UI thread
                    .ToList();
                // A frame from your latest clip of the last game, for the art behind the headline.
                var mine = game == null ? null : list.FirstOrDefault(c => c.Thumbnail != null && string.Equals(c.Game, game, StringComparison.OrdinalIgnoreCase));
                return (r, mine == null ? null : LoadWide(mine.Thumbnail));
            });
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
        if (frame != null && !(_artFor == game && _artFromGame)) SetArt(frame, game, false);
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
