using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Input;
using Pulse.Core.Reports;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Home, in glass: a greeting with what you're playing right now (and its frame rate), four tiles for your last
/// session, its frame rate over time with the best and worst stretch marked, the input lag checkup as a ring with the
/// fixes that matter, and your latest clips as big pictures. Heavy work (clip files, pictures, checks) runs off the UI
/// thread; motion is opacity and transforms only.
/// </summary>
public sealed class HomePage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;
    static readonly CultureInfo C = CultureInfo.CurrentCulture;

    readonly StackPanel _root = new() { Margin = new Thickness(0, 4, 0, 32) };
    readonly TextBlock _greet = new(), _greetSub = new(), _nowText = new();
    readonly Ellipse _nowDot = new() { Width = 9, Height = 9, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Border _startup = new();
    readonly Grid _tiles = new();
    readonly TextBlock _gameKick = new(), _gameName = new(), _gameFps = new(), _gameNote = new();
    readonly StackPanel _gameStats = new() { Orientation = Orientation.Horizontal };
    readonly Border _gameArt = new() { CornerRadius = new CornerRadius(0, 24, 24, 0), HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0, IsHitTestVisible = false };
    readonly Border _gameIcon = new() { Width = 40, Height = 40, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 14, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    string _artFor, _countedFor;
    readonly Ellipse _gameDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _fixes = new();
    readonly TextBlock _ringNum = new(), _ringOf = new(), _ringNote = new(), _healthBadge = new();
    readonly Path _ringArc = new();
    readonly Grid _clips = new();
    readonly Grid _weekBars = new() { Height = 120 };
    readonly TextBlock _weekTotal = new();
    readonly (TextBlock val, Border bar, TextBlock sub)[] _pc = new (TextBlock, Border, TextBlock)[4];
    readonly TextBlock _clipsEmpty = new();
    readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _checking;

    public HomePage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };

        // ── Start with Windows (asked once) ──
        _startup.Style = Res<Style>("Card");
        _startup.Padding = new Thickness(20, 12, 14, 12);
        _startup.Margin = new Thickness(0, 0, 0, 16);
        var sg = new Grid();
        sg.ColumnDefinitions.Add(new ColumnDefinition());
        sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sg.Children.Add(new TextBlock { Text = Loc.T("Start Vanta with Windows, so clips and game boosts are ready when you play."), FontSize = 13, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var on = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Turn on"), Margin = new Thickness(12, 0, 0, 0) };
        on.Click += (_, _) =>
        {
            if (AppStartup.Set(true)) { _startup.Visibility = Visibility.Collapsed; W.Toast(Loc.T("Vanta will start with Windows, in the tray.")); }
            else W.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning);
        };
        var no = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Not now"), Margin = new Thickness(8, 0, 0, 0) };
        no.Click += (_, _) => { TweakEngine.State.Settings.StartupCardDismissed = true; TweakEngine.Save(); _startup.Visibility = Visibility.Collapsed; };
        Grid.SetColumn(on, 1); Grid.SetColumn(no, 2);
        sg.Children.Add(on); sg.Children.Add(no);
        _startup.Child = sg;
        _root.Children.Add(_startup);

        // ── Greeting, and what you're playing ──
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hl = new StackPanel();
        _greet.FontSize = 28; _greet.FontWeight = FontWeights.SemiBold; _greet.Foreground = B("TextBrush");
        _greetSub.FontSize = 14; _greetSub.Foreground = B("TextDimBrush"); _greetSub.Margin = new Thickness(0, 4, 0, 0);
        hl.Children.Add(_greet); hl.Children.Add(_greetSub);
        head.Children.Add(hl);
        var now = new Border
        {
            CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 7, 14, 7), VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand,
            Background = B("CardFill"), BorderBrush = B("EdgeBrush"), BorderThickness = new Thickness(1),
            ToolTip = Loc.T("The game you're playing and its frame rate right now. Click for the game's page."),
        };
        var nsp = new StackPanel { Orientation = Orientation.Horizontal };
        _nowText.FontSize = 13; _nowText.FontWeight = FontWeights.Normal; _nowText.Foreground = B("TextBrush"); _nowText.VerticalAlignment = VerticalAlignment.Center;
        nsp.Children.Add(_nowDot); nsp.Children.Add(_nowText);
        now.Child = nsp;
        now.MouseLeftButtonUp += (_, _) => W.Navigate("games");
        Grid.SetColumn(now, 1);
        head.Children.Add(now);
        _root.Children.Add(head);

        // ── Four tiles ──
        _tiles.Margin = new Thickness(0, 22, 0, 0);

        _root.Children.Add(_tiles);

        // ── Chart and health ──
        var mid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        mid.Children.Add(GameCard());
        var health = HealthCard();
        Grid.SetColumn(health, 1);
        mid.Children.Add(health);
        _root.Children.Add(mid);

        // ── Clips ──
        var ch = new Grid { Margin = new Thickness(0, 26, 0, 12) };
        ch.Children.Add(new TextBlock { Text = Loc.T("Recent clips"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
        var all = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("See all"), HorizontalAlignment = HorizontalAlignment.Right };
        all.Click += (_, _) => W.Navigate("clips");
        ch.Children.Add(all);
        _root.Children.Add(ch);
        for (int i = 0; i < 3; i++) _clips.ColumnDefinitions.Add(new ColumnDefinition());
        _root.Children.Add(_clips);
        _clipsEmpty.FontSize = 14; _clipsEmpty.Foreground = B("TextDimBrush"); _clipsEmpty.TextWrapping = TextWrapping.Wrap; _clipsEmpty.Visibility = Visibility.Collapsed;
        _root.Children.Add(_clipsEmpty);

        // ── Your week, your PC right now, and the tools people come back for ──
        var bottom = new Grid { Margin = new Thickness(0, 26, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        var wk = WeekCard(); var pc = PcCard(); var tools = ToolsCard();
        Grid.SetColumn(pc, 1); Grid.SetColumn(tools, 2);
        bottom.Children.Add(wk); bottom.Children.Add(pc); bottom.Children.Add(tools);
        _root.Children.Add(bottom);
        // A static event would keep this page alive after Vanta lets go of it: subscribe only while it's on screen.
        Action onStats = () => Dispatcher.BeginInvoke(new Action(UpdatePc));
        Loaded += (_, _) => LiveStats.Updated += onStats;
        Unloaded += (_, _) => LiveStats.Updated -= onStats;

        _live.Tick += (_, _) => { ShowNow(); if (GameSessionService.GameRunning) ShowGame(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) _live.Start(); else _live.Stop(); };
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public async void OnShown(object parameter)
    {
        var st = TweakEngine.State.Settings;
        _startup.Visibility = AppStartup.IsOn || st.StartupCardDismissed || st.AskedStartWithWindows ? Visibility.Collapsed : Visibility.Visible;
        var h = DateTime.Now.Hour;
        _greet.Text = Loc.T(h < 5 ? "Good evening" : h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening");
        ShowNow();
        ShowTiles();
        ShowGame();
        _ = LoadClipsAsync();
        ShowWeek();
        UpdatePc();
        await ShowHealthAsync();
    }

    // ───────── Sessions ─────────

    static List<PlaySession> Sessions() =>
        TweakEngine.State.Report?.Sessions?.Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game)).OrderByDescending(x => x.End).ToList() ?? new();

    /// <summary>Your latest session Vanta could measure the frame rate of (an aim trainer or launcher can be the very last one).</summary>
    static PlaySession FpsSession() => Sessions().FirstOrDefault(s => s.HasFps);

    // ───────── What you're playing ─────────

    void ShowNow()
    {
        var game = GameSessionService.CurrentGame;
        if (GameSessionService.GameRunning && !string.IsNullOrEmpty(game))
        {
            var ms = GameSessionService.GameFrameMs;
            _nowDot.Fill = B("GoodBrush");
            _nowText.Text = ms > 0 ? Loc.F("{0} · {1} fps", game, Math.Round(1000 / ms)) : Loc.F("Playing {0}", game);
            _greetSub.Text = ms > 0 ? Loc.F("You're in {0}, averaging {1} fps right now.", game, Math.Round(1000 / ms)) : Loc.F("You're in {0} right now.", game);
            return;
        }
        var last = Sessions().FirstOrDefault();
        _nowDot.Fill = B("TextFaintBrush");
        if (last == null)
        {
            _nowText.Text = Loc.T("No game yet");
            _greetSub.Text = Loc.T("Play a game and Vanta shows how smooth it ran.");
            return;
        }
        _nowText.Text = last.HasFps ? Loc.F("Last: {0} · {1} fps avg", last.Game, Math.Round(last.AvgFps)) : Loc.F("Last: {0}", last.Game);
        _greetSub.Text = Loc.T("Everything's ready for your next match.");
    }

    // ───────── Tiles ─────────

    void ShowTiles()
    {
        _tiles.Children.Clear();
        var all = Sessions();
        var last = FpsSession() ?? all.FirstOrDefault();
        var prev = last == null ? null : all.Skip(1).FirstOrDefault(s => s.HasFps && string.Equals(s.Game, last.Game, StringComparison.OrdinalIgnoreCase));
        var today = all.Where(s => s.End.Date == DateTime.Today).ToList();
        var clips = TweakEngine.State.Clips ??= new ClipSettings();
        int clipCount = 0, clipsToday = 0;
        try
        {
            var list = ClipLibrary.List(clips);
            clipCount = list.Count;
            clipsToday = list.Count(c => c.Created.Date == DateTime.Today);
        }
        catch { }

        string Change(double now, double before) => before > 0 ? $"{(now - before) / before:+0%;-0%;0%}" : null;
        var fpsOk = last is { HasFps: true };
        var feel = last != null && last.HasFps ? GameBanner.Feel(last) : ("—", "TextBrush");
        var tiles = new (string Label, string Num, string Unit, string Note, string NoteBrush)[]
        {
            (Loc.T("1% low"), fpsOk ? $"{last.Low1:0}" : "—", fpsOk ? "fps" : "",
                fpsOk && prev != null ? Change(last.Low1, prev.Low1) is string c1 ? Loc.F("{0} vs last time", c1) : null : null,
                fpsOk && prev != null && last.Low1 < prev.Low1 ? "WarnBrush" : "GoodBrush"),
            (Loc.T("Frame time"), fpsOk ? (1000 / last.AvgFps).ToString("0.0", C) : "—", fpsOk ? "ms" : "", fpsOk ? Loc.T("average") : null, "TextDimBrush"),
            (Loc.T("Smoothness"), fpsOk ? Loc.T(feel.Item1) : "—", "", fpsOk && last.HitchesCounted ? Loc.F(last.Stutters == 1 ? "{0} stutter" : "{0} stutters", last.Stutters) : null, "TextDimBrush"),
            (Loc.T("Played today"), Duration(today.Sum(s => s.Minutes)), "", today.Count > 0 ? Loc.F(today.Count == 1 ? "{0} session" : "{0} sessions", today.Count) : null, "TextDimBrush"),
            (Loc.T("Clips saved"), $"{clipCount}", "", clipsToday > 0 ? Loc.F("+{0} today", clipsToday) : null, "TextDimBrush"),
        };
        while (_tiles.ColumnDefinitions.Count < tiles.Length) _tiles.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < tiles.Length; i++)
        {
            var t = tiles[i];
            var card = new Border { Style = Res<Style>("Card"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(i == 0 ? 0 : 6, 0, i == tiles.Length - 1 ? 0 : 6, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = t.Label.ToUpper(C), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("TextFaintBrush") });
            var num = new TextBlock { Margin = new Thickness(0, 8, 0, 0), FontSize = t.Num.Length > 6 ? 20 : 28, MinHeight = 37, FontWeight = FontWeights.SemiBold, Foreground = i == 2 && fpsOk ? B(feel.Item2) : B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            var numRun = new System.Windows.Documents.Run(t.Num);
            num.Inlines.Add(numRun);
            if (double.TryParse(t.Num, NumberStyles.Number, C, out var nv) && t.Num.All(ch => char.IsDigit(ch) || ch == ',')) CountUp(numRun, nv, "N0", 150 + i * 40);
            if (t.Unit.Length > 0) num.Inlines.Add(new System.Windows.Documents.Run(" " + t.Unit) { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = B("TextDimBrush") });
            sp.Children.Add(num);
            sp.Children.Add(new TextBlock { Text = t.Note ?? " ", FontSize = 12, Foreground = B(t.NoteBrush), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            card.Child = sp;
            Grid.SetColumn(card, i);
            Rise(card, i * 40);
            _tiles.Children.Add(card);
        }
    }

    static readonly Color[] Tints = { Color.FromRgb(0x6C, 0x7B, 0xFF), Color.FromRgb(0xB0, 0x6B, 0xFF), Color.FromRgb(0x3D, 0xC8, 0xE6), Color.FromRgb(0xFF, 0x8A, 0x65) };

    FrameworkElement IconTile(string kind, int tint)
    {
        var c = Tints[tint % Tints.Length];
        var g = new Grid { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left };
        g.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)) });
        var path = kind switch
        {
            "trend" => "M3 17 L9 11 L13 15 L21 7 M15 7 H21 V13",
            "down" => "M12 4 V17 M6 11 L12 17 L18 11",
            "clock" => "M12 3.5 A8.5 8.5 0 1 1 11.99 3.5 M12 7.5 V12 L15 14",
            "clips" => "M3 5 H16 V19 H3 Z M16 10 L21 7 V17 L16 14",
            _ => "M4 12 H20",
        };
        g.Children.Add(new Viewbox
        {
            Width = 18, Height = 18,
            Child = new Canvas { Width = 24, Height = 24, Children = { new Path { Data = Geometry.Parse(path), Stroke = new SolidColorBrush(c), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round } } },
        });
        return g;
    }

    // ───────── The game you're playing (or played last) and its average frame rate ─────────

    FrameworkElement GameCard()
    {
        // The game's own art (from your PC) fills the right side of the card and fades into it; its icon sits by its name.
        var card = new Border { Style = Res<Style>("HeroCard"), Margin = new Thickness(0, 0, 14, 0), Padding = new Thickness(0) };
        var layers = new Grid();
        _gameArt.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0), new(Color.FromArgb(0xB0, 0, 0, 0), 0.45), new(Color.FromArgb(0xFF, 0, 0, 0), 1) }, 0);
        layers.SizeChanged += (_, e) => _gameArt.Width = Math.Max(0, e.NewSize.Width * 0.62);
        layers.Children.Add(_gameArt);
        var sp = new StackPanel { Margin = new Thickness(30, 26, 30, 26) };
        layers.Children.Add(sp);
        var kick = new StackPanel { Orientation = Orientation.Horizontal };
        _gameKick.FontSize = 12; _gameKick.FontWeight = FontWeights.Normal; _gameKick.Foreground = B("TextDimBrush");
        kick.Children.Add(_gameDot); kick.Children.Add(_gameKick);
        sp.Children.Add(kick);
        _gameName.FontSize = 26; _gameName.FontWeight = FontWeights.SemiBold; _gameName.Foreground = B("TextBrush"); _gameName.Margin = new Thickness(0, 10, 0, 0); _gameName.TextTrimming = TextTrimming.CharacterEllipsis;
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        _gameName.Margin = new Thickness(0);
        _gameName.VerticalAlignment = VerticalAlignment.Center;
        nameRow.Children.Add(_gameIcon);
        nameRow.Children.Add(_gameName);
        sp.Children.Add(nameRow);
        _gameFps.FontFamily = Res<FontFamily>("DisplayFont"); _gameFps.FontWeight = FontWeights.SemiBold; _gameFps.FontSize = 96; _gameFps.Margin = new Thickness(0, 2, 0, 0); _gameFps.Foreground = B("TextBrush");
        sp.Children.Add(_gameFps);
        _gameStats.Margin = new Thickness(0, 16, 0, 0);
        sp.Children.Add(_gameStats);
        sp.Children.Add(_timeline);
        _gameNote.FontSize = 13.5; _gameNote.Foreground = B("TextDimBrush"); _gameNote.Margin = new Thickness(0, 18, 0, 0); _gameNote.TextWrapping = TextWrapping.Wrap;
        sp.Children.Add(_gameNote);
        card.Child = layers;
        Rise(card, 120);
        Lift(card);
        return card;
    }

    void ShowGame()
    {
        _gameStats.Children.Clear();
        var running = GameSessionService.GameRunning ? GameSessionService.CurrentGame : null;
        if (!string.IsNullOrEmpty(running))
        {
            var ms = GameSessionService.GameFrameMs;
            _gameDot.Fill = B("GoodBrush");
            _gameKick.Text = Loc.T("Playing now");
            _gameName.Text = running;
            _ = ShowArtAsync(running);
            SetFps(ms > 0 ? 1000 / ms : (double?)null, Loc.T("right now"));
            if (ms > 0) _gameStats.Children.Add(Stat(Loc.F("{0} ms", (ms).ToString("0.0", C)), Loc.T("Frame time")));
            _gameNote.Text = ms > 0 ? Loc.T("Live from your game. The full session shows here when you close it.") : Loc.T("Vanta is measuring your frame rate. Turn on the performance overlay or session tracking on the Games page if it stays empty.");
            return;
        }
        var last = FpsSession() ?? Sessions().FirstOrDefault();
        _gameDot.Fill = B("AccentBrush");
        if (last == null)
        {
            _gameKick.Text = Loc.T("Your games");
            _gameName.Text = Loc.T("No game played yet");
            SetFps(null, "");
            _gameNote.Text = Loc.T("Play a game and Vanta shows the game you played and the frame rate you got, right here.");
            return;
        }
        _gameKick.Text = Loc.F("Last played {0} · {1}", Ago(last.End), Duration(last.Minutes));
        _gameName.Text = last.Game;
        _ = ShowArtAsync(last.Game);
        if (last.HasFps)
        {
            SetFps(last.AvgFps, Loc.T("average"));
            DrawTimeline(last.FrameTimeline);
            var (word, _) = GameBanner.Feel(last);
            _gameNote.Text = word switch
            {
                "Smooth" => Loc.F("It ran smooth. Your slowest moments still held {0} fps.", Math.Round(last.Low1)),
                "Some stutter" => Loc.F("Mostly smooth, with a few hitches. Your slowest moments dropped to {0} fps.", Math.Round(last.Low1)),
                _ => Loc.F("It ran rough: your slowest moments fell to {0} fps. Optimizing the game on the Games page usually helps.", Math.Round(last.Low1)),
            };
        }
        else
        {
            SetFps(null, "");
            _gameStats.Children.Add(Stat(Duration(last.Minutes), Loc.T("Played")));
            _gameNote.Text = Loc.T("Vanta couldn't read this game's frame rate this time.");
        }
    }

    /// <summary>
    /// The game's wide art from your PC (its launcher's header picture), else its cover, else a frame from your latest
    /// clip of it; and its icon. Loaded off the UI thread, once per game.
    /// </summary>
    async Task ShowArtAsync(string game)
    {
        if (string.IsNullOrEmpty(game) || _artFor == game) return;
        _artFor = game;
        ImageSource art = null, icon = null;
        try
        {
            var games = await Core.Games.LatencyPlan.GamesAsync();
            var item = games.FirstOrDefault(g => g.Game.IsNamed(game) || string.Equals(g.Name, game, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                art = Core.Games.GameArt.Hero(item.Game) ?? item.CoverImage;
                icon = item.Icon;
            }
            if (art == null)
            {
                var s = TweakEngine.State.Clips ??= new ClipSettings();
                var thumb = await Task.Run(() => ClipLibrary.List(s).Where(c => c.Thumbnail != null && string.Equals(c.Game, game, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(c => c.Created).FirstOrDefault()?.Thumbnail);
                if (thumb != null) art = await Task.Run(() => ClipsPage.LoadImage(thumb));
            }
        }
        catch { }
        if (_artFor != game) return;
        if (art != null)
        {
            _gameArt.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
            var zoom = new ScaleTransform(1.06, 1.06);
            _gameArt.RenderTransformOrigin = new Point(1, 0.5);
            _gameArt.RenderTransform = zoom;
            _gameArt.BeginAnimation(OpacityProperty, Motion.To(0.9, 700, Motion.Out));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 1600));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 1600));
        }
        else { _gameArt.BeginAnimation(OpacityProperty, null); _gameArt.Opacity = 0; }
        if (icon != null)
        {
            _gameIcon.Background = new ImageBrush(icon) { Stretch = Stretch.UniformToFill };
            _gameIcon.Visibility = Visibility.Visible;
        }
        else _gameIcon.Visibility = Visibility.Collapsed;
    }

    readonly Grid _timeline = new() { Height = 72, Margin = new Thickness(0, 14, 0, 0), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>
    /// The session's frame times as one line on a fixed 0–33 ms scale (so a bad session looks bad), a faint rule at
    /// 16.7 ms (60 fps), and dots where it spiked. Drawn once; it draws in left to right.
    /// </summary>
    void DrawTimeline(IReadOnlyList<float> ms)
    {
        _timeline.Children.Clear();
        if (ms == null || ms.Count < 8) { _timeline.Visibility = Visibility.Collapsed; return; }
        _timeline.Visibility = Visibility.Visible;
        const double top = 33.3;
        double w = 520, h = 64;
        var med = ms.OrderBy(x => x).ElementAt(ms.Count / 2);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = 0; i < ms.Count; i++)
            {
                var p = new Point(i * w / (ms.Count - 1), h - Math.Clamp(ms[i] / top, 0, 1) * h);
                if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, false);
            }
        }
        geo.Freeze();
        var canvas = new Canvas { Width = w, Height = h, ClipToBounds = true };
        double rule = h - 16.7 / top * h;
        canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = rule, Y2 = rule, Stroke = B("BorderBrush"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } });
        canvas.Children.Add(new Path { Data = geo, Stroke = B("AccentBrush"), StrokeThickness = 1.5 });
        for (int i = 0; i < ms.Count; i++)
            if (ms[i] > med * 2.5)
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = B("WarnBrush") };
                Canvas.SetLeft(dot, i * w / (ms.Count - 1) - 2.5);
                Canvas.SetTop(dot, Math.Max(0, h - Math.Clamp(ms[i] / top, 0, 1) * h - 2.5));
                canvas.Children.Add(dot);
            }
        var box = new Viewbox { Stretch = Stretch.Fill, Height = h, Child = canvas };
        _timeline.Children.Add(box);
        _timeline.Children.Add(new TextBlock { Text = Loc.T("Frame time this session · 0–33 ms"), FontSize = 11, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -14) });
        // Draw in, left to right (a clip scaling open: no layout per frame).
        if (Motion.Enabled)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, w, h)) { Transform = new ScaleTransform(0, 1) };
            canvas.Clip = clip;
            ((ScaleTransform)clip.Transform).BeginAnimation(ScaleTransform.ScaleXProperty, Motion.FromTo(0, 1, 600, Motion.Out, 250));
        }
    }

    void SetFps(double? fps, string word)
    {
        _gameFps.Inlines.Clear();
        if (fps is not double f) { _gameFps.Inlines.Add(new System.Windows.Documents.Run("—") { Foreground = B("TextFaintBrush") }); return; }
        var big = new System.Windows.Documents.Run($"{f:0}");
        _gameFps.Inlines.Add(big);
        if (!GameSessionService.GameRunning && _countedFor != _gameName.Text) { _countedFor = _gameName.Text; CountUp(big, Math.Round(f), "0", 200); }
        _gameFps.Inlines.Add(new System.Windows.Documents.Run(" fps") { Foreground = B("TextFaintBrush"), FontSize = 40 });
        if (word.Length > 0) _gameFps.Inlines.Add(new System.Windows.Documents.Run("  " + word) { Foreground = B("TextDimBrush"), FontSize = 18, FontFamily = Res<FontFamily>("UiFont"), FontWeight = FontWeights.Normal });
    }

    FrameworkElement Stat(string value, string label, string brush = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 36, 0) };
        sp.Children.Add(new TextBlock { Text = value, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = B(brush ?? "TextBrush") });
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 3, 0, 0) });
        return sp;
    }

    // ───────── Input lag checkup, as a ring ─────────

    FrameworkElement HealthCard()
    {
        var card = new Border { Style = Res<Style>("Card"), Padding = new Thickness(22, 20, 22, 18) };
        var sp = new StackPanel();
        var hg = new Grid();
        hg.Children.Add(new TextBlock { Text = Loc.T("Lag check"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
        var badge = new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = _healthBadge };
        _healthBadge.FontSize = 12;
        hg.Children.Add(badge);
        sp.Children.Add(hg);

        var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        // The score as a number (no ring): "8 of 11" pass.
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _ringNum.FontSize = 40; _ringNum.FontWeight = FontWeights.SemiBold; _ringNum.Foreground = B("TextBrush");
        _ringOf.FontSize = 12; _ringOf.Foreground = B("TextDimBrush");
        mid.Children.Add(_ringNum); mid.Children.Add(_ringOf);
        row.Children.Add(mid);
        _ringNote.FontSize = 13; _ringNote.Foreground = B("TextDimBrush"); _ringNote.TextWrapping = TextWrapping.Wrap; _ringNote.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_ringNote, 1);
        row.Children.Add(_ringNote);
        sp.Children.Add(row);

        _fixes.Margin = new Thickness(0, 14, 0, 0);
        sp.Children.Add(_fixes);
        var open = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Open Input lag"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        open.Click += (_, _) => W.Navigate("lag");
        sp.Children.Add(open);
        card.Child = sp;
        Rise(card, 180);
        Lift(card);
        return card;
    }

    static Geometry Arc(double fraction, double size = 96, double stroke = 10)
    {
        fraction = Math.Clamp(fraction, 0.001, 0.999);
        double r = (size - stroke) / 2, c = size / 2, a = fraction * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { fig });
    }

    /// <summary>The ring fills to its value over about a second.</summary>
    void SweepRing(double to)
    {
        if (!Motion.Enabled) { _ringArc.Data = Arc(to); return; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        EventHandler tick = null;
        tick = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / 1000.0);
            _ringArc.Data = Arc(to * (1 - Math.Pow(1 - t, 3)));
            if (t >= 1) CompositionTarget.Rendering -= tick;
        };
        CompositionTarget.Rendering += tick;
    }

    async Task ShowHealthAsync()
    {
        if (_checking) return;
        _checking = true;
        _ringNum.Text = "…";
        _ringOf.Text = "";
        _ringNote.Text = Loc.T("Checking what adds lag on this PC…");
        try
        {
            var list = await Task.Run(LagCheck.Run);
            int good = list.Count(f => f.State == LagState.Good);
            int total = list.Count(f => f.State != LagState.Info);
            var fixes = list.Where(f => f.State == LagState.Fix).ToList();
            _ringNum.Text = $"{good}";
            _ringOf.Text = Loc.F("of {0} pass", total);
            _healthBadge.Text = Loc.T(fixes.Count == 0 ? "Good" : fixes.Count <= 2 ? "Almost" : "Needs fixes");
            _healthBadge.Foreground = B(fixes.Count == 0 ? "GoodBrush" : "WarnBrush");
            _ringNote.Text = fixes.Count == 0 ? Loc.T("Nothing is adding lag. Check again after big Windows or driver updates.")
                : Loc.F(fixes.Count == 1 ? "{0} quick fix would help your games." : "{0} quick fixes would help your games.", fixes.Count);
            _fixes.Children.Clear();
            foreach (var f in fixes.Take(3))
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(new TextBlock { Text = "▲", FontSize = 10, Foreground = B("WarnBrush"), Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
                var tb = new TextBlock { Text = f.Title, FontSize = 13, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);
                _fixes.Children.Add(g);
            }
        }
        catch { _ringNote.Text = Loc.T("Open Input lag to check this PC."); }
        finally { _checking = false; }
    }

    // ───────── Clips ─────────

    sealed record ClipRow(string Path, string Title, string Meta, string Length, ImageSource Thumb);

    async Task LoadClipsAsync()
    {
        List<ClipRow> rows;
        try
        {
            var s = TweakEngine.State.Clips ??= new ClipSettings();
            rows = await Task.Run(() => ClipLibrary.List(s).OrderByDescending(c => c.Created).Take(3)
                .Select(c => new ClipRow(c.Path, c.Heading, Loc.F("{0} · {1}", c.Game, Ago(c.Created)),
                    c.Seconds > 0 ? $"{(int)c.Seconds / 60}:{(int)c.Seconds % 60:00}" : "", ClipsPage.LoadImage(c.Thumbnail)))
                .ToList());
        }
        catch { rows = new(); }

        _clips.Children.Clear();
        _clipsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Count == 0)
        {
            var c = TweakEngine.State.Clips;
            _clipsEmpty.Text = c is { Enabled: true }
                ? Loc.F("No clips yet. Press {0} in a game to save the last {1} seconds.", ClipsService.HotkeyText(c.HotkeyModifiers, c.HotkeyKey), c.ReplaySeconds)
                : Loc.T("Clips is off. Turn it on to save your best moments with a hotkey.");
        }
        for (int i = 0; i < rows.Count; i++) _clips.Children.Add(ClipCard(rows[i], i));
    }

    FrameworkElement ClipCard(ClipRow r, int i)
    {
        var host = new Grid { Height = 210, Margin = new Thickness(i == 0 ? 0 : 7, 0, i == 2 ? 0 : 7, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var zoom = new ScaleTransform(1, 1, 0.5, 0.5);
        var pic = new Border { CornerRadius = new CornerRadius(20), Background = r.Thumb != null ? new ImageBrush(r.Thumb) { Stretch = Stretch.UniformToFill, RelativeTransform = zoom } : new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), BorderBrush = B("EdgeBrush"), BorderThickness = new Thickness(1) };
        // The picture zooms in gently under the mouse, inside its rounded corners.
        host.MouseEnter += (_, _) => { zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1.07, 500, Motion.Out)); zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1.07, 500, Motion.Out)); };
        host.MouseLeave += (_, _) => { zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 500, Motion.Out)); zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 500, Motion.Out)); };
        host.Children.Add(pic);
        // A soft dark fade at the bottom so the glass bar reads over any picture.
        host.Children.Add(new Border { CornerRadius = new CornerRadius(20), Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.45), new(Color.FromArgb(0x99, 0, 0, 0), 1) }, 90) });
        if (r.Length.Length > 0)
            host.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 12, 12, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x0A, 0x0A, 0x12)), Child = new TextBlock { Text = r.Length, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
            });
        var bar = new Border
        {
            CornerRadius = new CornerRadius(26), Margin = new Thickness(12), Height = 52, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(18, 0, 8, 0),
            Background = new LinearGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 90),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
        };
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition());
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = r.Meta, FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)), TextTrimming = TextTrimming.CharacterEllipsis });
        bg.Children.Add(words);
        var play = new Grid { Width = 36, Height = 36, VerticalAlignment = VerticalAlignment.Center };
        play.Children.Add(new Ellipse { Fill = Brushes.White });
        play.Children.Add(new Path { Data = Geometry.Parse("M14 11 L26 18 L14 25 Z"), Fill = new SolidColorBrush(Color.FromRgb(0x11, 0x13, 0x1F)), Margin = new Thickness(-2, -2, 0, 0) });
        Grid.SetColumn(play, 1);
        bg.Children.Add(play);
        bar.Child = bg;
        host.Children.Add(bar);
        var path = r.Path;
        host.MouseLeftButtonUp += (_, _) => W.Navigate("clips", "open:" + path);
        System.Windows.Automation.AutomationProperties.SetName(host, Loc.F("Play {0}", r.Title));
        Grid.SetColumn(host, i);
        Rise(host, 240 + i * 60);
        return host;
    }

    // ───────── Bottom row ─────────

    Border SmallCard(int col, string title, out StackPanel body)
    {
        var card = new Border { Style = Res<Style>("Card"), Padding = new Thickness(22, 20, 22, 20), Margin = new Thickness(col == 0 ? 0 : 7, 0, col == 2 ? 0 : 7, 0) };
        body = new StackPanel();
        var hg = new Grid();
        hg.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
        body.Children.Add(hg);
        card.Child = body;
        Rise(card, 300 + col * 60);
        Lift(card);
        return card;
    }

    FrameworkElement WeekCard()
    {
        var card = SmallCard(0, "Your week", out var sp);
        _weekTotal.FontSize = 12.5; _weekTotal.Foreground = B("TextDimBrush"); _weekTotal.HorizontalAlignment = HorizontalAlignment.Right; _weekTotal.VerticalAlignment = VerticalAlignment.Center;
        ((Grid)sp.Children[0]).Children.Add(_weekTotal);
        _weekBars.Margin = new Thickness(0, 18, 0, 0);
        sp.Children.Add(_weekBars);
        return card;
    }

    void ShowWeek()
    {
        _weekBars.Children.Clear(); _weekBars.ColumnDefinitions.Clear(); _weekBars.RowDefinitions.Clear();
        var all = Sessions();
        var days = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).ToList();
        var mins = days.Select(d => all.Where(x => x.End.Date == d).Sum(x => x.Minutes)).ToList();
        double max = Math.Max(30, mins.Max());
        _weekTotal.Text = Loc.F("{0} played", Duration(mins.Sum()));
        _weekBars.RowDefinitions.Add(new RowDefinition());
        _weekBars.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        var accent = Res<Brush>("AccentGradientV");
        var rest = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        for (int i = 0; i < 7; i++)
        {
            _weekBars.ColumnDefinitions.Add(new ColumnDefinition());
            var bar = new Border
            {
                CornerRadius = new CornerRadius(6, 6, 3, 3), Margin = new Thickness(5, 0, 5, 0), MaxWidth = 26, VerticalAlignment = VerticalAlignment.Bottom,
                Height = Math.Max(4, 96 * mins[i] / max), Background = i == 6 ? accent : rest,
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 0), ToolTip = $"{days[i]:dddd}: {Duration(mins[i])}",
            };
            Grid.SetColumn(bar, i);
            _weekBars.Children.Add(bar);
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 620, Motion.Glide, 360 + i * 40));
            var d = new TextBlock { Text = days[i].ToString("ddd", C)[..1], FontSize = 11, Foreground = B(i == 6 ? "TextBrush" : "TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(d, i); Grid.SetRow(d, 1);
            _weekBars.Children.Add(d);
        }
    }

    FrameworkElement PcCard()
    {
        var card = SmallCard(1, "Your PC right now", out var sp);
        var names = new[] { "Processor", "Graphics", "Memory", "Storage" };
        for (int i = 0; i < 4; i++)
        {
            var row = new Grid { Margin = new Thickness(0, i == 0 ? 16 : 12, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = Loc.T(names[i]), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            var sub = new TextBlock { FontSize = 11, Foreground = B("TextFaintBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            left.Children.Add(sub);
            row.Children.Add(left);
            var val = new TextBlock { Text = "—", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);
            sp.Children.Add(row);
            var track = new Grid { Height = 5, Margin = new Thickness(0, 6, 0, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)) });
            var fill = new Border { CornerRadius = new CornerRadius(2.5), Background = Res<Brush>("AccentGradient"), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform(0, 1) };
            track.Children.Add(fill);
            sp.Children.Add(track);
            _pc[i] = (val, fill, sub);
        }
        _ = Task.Run(() => (SystemInfo.Cpu, SystemInfo.GpuText)).ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) Dispatcher.BeginInvoke(() => { _pc[0].sub.Text = t.Result.Cpu; _pc[1].sub.Text = t.Result.GpuText; }); });
        card.MouseLeftButtonUp += (_, _) => W.Navigate("monitor");
        card.Cursor = System.Windows.Input.Cursors.Hand;
        return card;
    }

    void SetBar(int i, double v, string text)
    {
        _pc[i].val.Text = text;
        if (_pc[i].bar.RenderTransform is ScaleTransform st) st.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(Math.Clamp(v, 0, 1), 450, Motion.Out));
    }

    void UpdatePc()
    {
        try
        {
            if (LiveStats.Cpu.Count > 0)
            {
                SetBar(0, LiveStats.CpuNow, $"{LiveStats.CpuNow * 100:0}%");
                SetBar(1, LiveStats.GpuNow ?? 0, LiveStats.GpuNow is double g ? $"{g * 100:0}%" : "n/a");
                SetBar(2, LiveStats.RamNow, $"{LiveStats.RamNow * 100:0}%");
                _pc[2].sub.Text = Loc.F("{0} of {1} in use", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0));
            }
            var d = SystemInfo.SystemDrive;
            if (d.TotalSize > 0)
            {
                double used = 1 - (double)d.AvailableFreeSpace / d.TotalSize;
                SetBar(3, used, $"{used * 100:0}%");
                _pc[3].sub.Text = Loc.F("{0} free on {1}", Format.Bytes(d.AvailableFreeSpace), d.Name.TrimEnd('\\'));
            }
        }
        catch { }
    }

    FrameworkElement ToolsCard()
    {
        var card = SmallCard(2, "Quick tools", out var sp);
        var tools = new (string Key, string Name, string Line)[]
        {
            ("slate", "Clean slate", "Keep only the apps you choose"),
            ("lag", "Input lag", "Find and fix what adds delay"),
            ("startup", "Startup apps", "Choose what starts with Windows"),
            ("speed", "Speed test", "Ping, jitter and download speed"),
        };
        for (int i = 0; i < tools.Length; i++)
        {
            var t = tools[i];
            var g = new Grid { Margin = new Thickness(0, i == 0 ? 12 : 4, 0, 0), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, MinHeight = 44 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = IconTile(i switch { 0 => "clips", 1 => "trend", 2 => "clock", _ => "down" }, i);
            tile.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(tile);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = Loc.T(t.Name), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            words.Children.Add(new TextBlock { Text = Loc.T(t.Line), FontSize = 11.5, Foreground = B("TextFaintBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(words, 1);
            g.Children.Add(words);
            var arrow = new TextBlock { Text = "›", FontSize = 20, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 2);
            g.Children.Add(arrow);
            var key = t.Key;
            g.MouseLeftButtonUp += (_, _) => W.Navigate(key);
            sp.Children.Add(g);
        }
        return card;
    }

    // ───────── Motion ─────────

    /// <summary>Counts a number up from 0 over about 0.9 s, easing out (text only, no layout per frame beyond the run).</summary>
    static void CountUp(System.Windows.Documents.Run run, double to, string format, int delayMs = 0)
    {
        if (!Motion.Enabled || to <= 0) { run.Text = to.ToString(format, C); return; }
        run.Text = 0.ToString(format, C);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        EventHandler tick = null;
        tick = (_, _) =>
        {
            double t = (clock.Elapsed.TotalMilliseconds - delayMs) / 900.0;
            if (t < 0) return;
            if (t >= 1) { run.Text = to.ToString(format, C); CompositionTarget.Rendering -= tick; return; }
            double e = 1 - Math.Pow(1 - t, 4);
            run.Text = (to * e).ToString(format, C);
        };
        CompositionTarget.Rendering += tick;
    }

    /// <summary>Cards rise a touch and their edge brightens under the mouse.</summary>
    void Lift(FrameworkElement el)
    {
        var s = new ScaleTransform(1, 1);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        var group = el.RenderTransform is TranslateTransform tt ? new TransformGroup { Children = { s, tt } } : new TransformGroup { Children = { s } };
        el.RenderTransform = group;
        el.MouseEnter += (_, _) => { s.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1.012, 260, Motion.Out)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1.012, 260, Motion.Out)); };
        el.MouseLeave += (_, _) => { s.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 320, Motion.Out)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 320, Motion.Out)); };
    }

    // ───────── Helpers ─────────

    static void Rise(FrameworkElement el, int delay)
    {
        var t = new TranslateTransform(0, 18);
        el.RenderTransform = t;
        el.Opacity = 0;
        el.BeginAnimation(OpacityProperty, Motion.To(1, 420, Motion.Out, delay));
        t.BeginAnimation(TranslateTransform.YProperty, Motion.To(0, 560, Motion.Glide, delay));
    }

    static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 60) return Loc.T("just now");
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return Loc.T("yesterday");
        return Loc.F("{0} days ago", (int)d.TotalDays);
    }

    static string Duration(double minutes) => minutes < 60 ? Loc.F("{0} min", (int)Math.Round(minutes)) : Loc.F("{0}h {1}m", (int)(minutes / 60), (int)Math.Round(minutes % 60));
}
