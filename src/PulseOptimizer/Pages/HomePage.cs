using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Reports;
using Pulse.Ui;
using Path = System.Windows.Shapes.Path;

namespace Pulse.Pages;

/// <summary>
/// Home (the redesign). From the top: the game you're playing or played last, as a wide hero with its artwork, its
/// name, time played and one main button, with its frame rate and a frame-rate graph only when Vanta really measured
/// them (otherwise your recent sessions and a way to fix the reading); a row of stats that only shows stats with real
/// values; your latest clips as big pictures that preview on hover; then your week, your PC right now and quick tools,
/// side by side at one height. The page's background takes on the game's colours (Game Aura).
/// Nothing is invented: no session, no clip or no reading means that part says so in one line, with one action.
/// </summary>
public sealed class HomePage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;
    static readonly CultureInfo C = CultureInfo.CurrentCulture;

    readonly StackPanel _root = new() { Margin = new Thickness(0, 8, 0, 48) };
    readonly Border _startup = new();
    readonly TextBlock _greet = new(), _greetSub = new();
    readonly Border _hero = new();
    readonly Grid _stats = new() { Margin = new Thickness(0, 16, 0, 0) };
    readonly AutoColumns _clips = new() { MinItemWidth = 360, MinColumns = 3, MaxColumns = 5, Gap = 16 };
    readonly ContentControl _clipsState = new();
    readonly Grid _weekBars = new();
    readonly TextBlock _weekTotal = new();
    readonly (TextBlock val, Border bar, TextBlock sub)[] _pc = new (TextBlock, Border, TextBlock)[4];
    readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(1) };
    TextBlock _liveFps;
    string _heroFor;

    public HomePage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };

        // ── Start with Windows (asked once), as a compact bar ──
        _startup.Style = Res<Style>("SmallCard");
        _startup.Padding = new Thickness(16, 8, 8, 8);
        _startup.Margin = new Thickness(0, 0, 0, 16);
        var sg = new Grid();
        sg.ColumnDefinitions.Add(new ColumnDefinition());
        sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sg.Children.Add(new TextBlock { Text = Loc.T("Start Vanta with Windows, so clips and game boosts are ready when you play."), FontSize = 15, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        // A setup nudge, so it stays quiet: the hero's button is the main action on Home.
        var on = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Turn on"), Margin = new Thickness(12, 0, 0, 0) };
        on.Click += (_, _) =>
        {
            if (AppStartup.Set(true)) { _startup.Visibility = Visibility.Collapsed; W.Toast(Loc.T("Vanta will start with Windows, in the tray.")); }
            else W.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning);
        };
        var no = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Not now"), Margin = new Thickness(16, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = B("TextDimBrush") };
        no.Click += (_, _) => { TweakEngine.State.Settings.StartupCardDismissed = true; TweakEngine.Save(); _startup.Visibility = Visibility.Collapsed; };
        Grid.SetColumn(on, 1); Grid.SetColumn(no, 2);
        sg.Children.Add(on); sg.Children.Add(no);
        _startup.Child = sg;
        _root.Children.Add(_startup);

        // ── Page title ──
        _greet.Style = Res<Style>("H1");
        _greetSub.FontSize = 15; _greetSub.Foreground = B("TextDimBrush"); _greetSub.Margin = new Thickness(0, 4, 0, 24);
        _root.Children.Add(_greet);
        _root.Children.Add(_greetSub);

        // ── Hero ──
        _hero.CornerRadius = new CornerRadius(20);
        _hero.BorderBrush = B("EdgeBrush");
        _hero.BorderThickness = new Thickness(1);
        _hero.Background = B("CardFill");
        _hero.ClipToBounds = true;
        _hero.MinHeight = 300;
        _root.Children.Add(_hero);

        // ── Stats that have real values ──
        _root.Children.Add(_stats);

        // ── Recent clips ──
        var ch = new Grid { Margin = new Thickness(0, 32, 0, 12) };
        ch.Children.Add(new TextBlock { Text = Loc.T("Recent clips"), Style = Res<Style>("H2") });
        var all = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("See all clips"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        all.Click += (_, _) => W.Navigate("clips");
        ch.Children.Add(all);
        _root.Children.Add(ch);
        _root.Children.Add(_clips);
        _root.Children.Add(_clipsState);

        // ── Your week, your PC right now, quick tools: one row, one height ──
        var bottom = new Grid { Margin = new Thickness(0, 32, 0, 0) };
        for (int i = 0; i < 3; i++) bottom.ColumnDefinitions.Add(new ColumnDefinition());
        var wk = WeekCard(); var pc = PcCard(); var tools = ToolsCard();
        Grid.SetColumn(pc, 1); Grid.SetColumn(tools, 2);
        bottom.Children.Add(wk); bottom.Children.Add(pc); bottom.Children.Add(tools);
        _root.Children.Add(bottom);

        // A static event would keep this page alive after Vanta lets go of it: subscribe only while it's on screen.
        Action onStats = () => Dispatcher.BeginInvoke(new Action(UpdatePc));
        Loaded += (_, _) => LiveStats.Updated += onStats;
        Unloaded += (_, _) => LiveStats.Updated -= onStats;
        // The live frame rate ticks once a second, only while Home is on screen and Vanta isn't resting.
        _live.Tick += (_, _) =>
        {
            if (MainWindow.Resting) return;
            if (GameSessionService.GameRunning != (_heroFor == "running:" + GameSessionService.CurrentGame)) { ShowHero(); return; }
            if (_liveFps != null && GameSessionService.GameFrameMs is var ms && ms > 0) _liveFps.Text = $"{1000 / ms:0}";
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) _live.Start(); else _live.Stop(); };
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public void OnShown(object parameter)
    {
        var st = TweakEngine.State.Settings;
        _startup.Visibility = AppStartup.IsOn || st.StartupCardDismissed || st.AskedStartWithWindows ? Visibility.Collapsed : Visibility.Visible;
        var h = DateTime.Now.Hour;
        _greet.Text = Loc.T(h < 5 ? "Good evening" : h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening");
        _greetSub.Text = GameSessionService.GameRunning ? Loc.F("You're in {0} right now.", GameSessionService.CurrentGame) : Loc.T("Everything's ready for your next match.");
        _heroFor = null;
        ShowHero();
        ShowStats();
        _ = LoadClipsAsync();
        ShowWeek();
        UpdatePc();
    }

    // ───────── Sessions ─────────

    static List<PlaySession> Sessions() =>
        TweakEngine.State.Report?.Sessions?.Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game)).OrderByDescending(x => x.End).ToList() ?? new();

    // ───────── Hero ─────────

    void ShowHero()
    {
        var running = GameSessionService.GameRunning ? GameSessionService.CurrentGame : null;
        var all = Sessions();
        var last = all.FirstOrDefault();
        string game = running ?? last?.Game;
        var key = running != null ? "running:" + running : "last:" + last?.Game + last?.End.Ticks;
        if (_heroFor == key) return;
        _heroFor = key;
        _liveFps = null;

        // Layers, back to front: the game's colours (Game Aura) as a soft light on the right, the artwork over it on
        // the right, a dark gradient from the left so the words always read, then the words. Under them, across the
        // whole hero, the frame-rate graph when there is one.
        var layers = new Grid();
        layers.RowDefinitions.Add(new RowDefinition());
        layers.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var glow = new Border { IsHitTestVisible = false };
        Grid.SetRowSpan(glow, 2);
        layers.Children.Add(glow);
        var art = new Border { Opacity = 0, IsHitTestVisible = false };
        art.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.25), new(Color.FromArgb(0xC0, 0, 0, 0), 0.5), new(Color.FromArgb(0xFF, 0, 0, 0), 0.75) }, 0);
        Grid.SetRowSpan(art, 2);
        layers.Children.Add(art);
        var bg = (Color)FindResource("BgColor");
        var scrim = new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF0, bg.R, bg.G, bg.B), 0), new(Color.FromArgb(0xB8, bg.R, bg.G, bg.B), 0.4), new(Color.FromArgb(0x00, bg.R, bg.G, bg.B), 0.8),
            }, 0),
        };
        Grid.SetRowSpan(scrim, 2);
        layers.Children.Add(scrim);
        var body = new StackPanel { Margin = new Thickness(32, 24, 32, 24), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        layers.Children.Add(body);
        // A tall cover (the ones built into Vanta are book-shaped) shows as a sharp poster on the right.
        var poster = new Border { Width = 168, Height = 252, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 24, 48, 24), Visibility = Visibility.Collapsed, BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), IsHitTestVisible = false };
        layers.Children.Add(poster);
        void Tint()
        {
            // No artwork: the hero still carries the game's colours, from the aura, instead of an empty dark half.
            var a = GameAura.A;
            var g = new RadialGradientBrush { Center = new Point(0.85, 0.3), GradientOrigin = new Point(0.85, 0.3), RadiusX = 0.6, RadiusY = 1.1 };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0x90, a.R, a.G, a.B), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, a.R, a.G, a.B), 1));
            glow.Background = g;
        }

        if (game == null)
        {
            body.Children.Add(Kicker(null, Loc.T("Your games")));
            body.Children.Add(new TextBlock { Text = Loc.T("No game played yet"), Style = Res<Style>("Hero"), Margin = new Thickness(0, 12, 0, 8) });
            body.Children.Add(States.Empty(Loc.T("Play a game and Vanta shows how long you played and how smooth it ran, right here."), Loc.T("Open Games"), () => W.Navigate("games")));
            _hero.Child = layers;
            GameAura.ShowDefault();
            Tint();
            Enter(_hero, 0);
            return;
        }

        GameAura.ShowGame(game);
        _ = LoadArtAsync(game, art, poster, Tint);

        var week = all.Where(s => string.Equals(s.Game, game, StringComparison.OrdinalIgnoreCase) && s.End > DateTime.Today.AddDays(-6)).ToList();
        if (running != null)
        {
            body.Children.Add(Kicker("GoodBrush", Loc.T("Playing now")));
            body.Children.Add(new TextBlock { Text = running, Style = Res<Style>("Hero"), Margin = new Thickness(0, 12, 0, 4) });
            body.Children.Add(Meta(week.Count > 0 ? Loc.F("{0} played this week", Dates.Duration(week.Sum(s => s.Minutes))) : Loc.T("Your first session of the week")));
            var ms = GameSessionService.GameFrameMs;
            if (ms > 0)
            {
                var big = BigNumber($"{1000 / ms:0}", Loc.T("fps right now"));
                _liveFps = (TextBlock)((StackPanel)big).Children[0];
                body.Children.Add(big);
            }
            else body.Children.Add(Note(Loc.T("Vanta is reading this game's frame rate. It shows here in a few seconds if the game allows it.")));
            body.Children.Add(Actions(Loc.T("Open game page"), () => W.Navigate("games")));
        }
        else
        {
            body.Children.Add(Kicker("AccentBrush", Loc.F("Last played · {0}", Dates.Ago(last.End))));
            body.Children.Add(new TextBlock { Text = last.Game, Style = Res<Style>("Hero"), Margin = new Thickness(0, 12, 0, 4) });
            var meta = Loc.F("{0} played", Dates.Duration(last.Minutes));
            if (week.Count > 1) meta += " · " + Loc.F("{0} sessions this week", week.Count);
            body.Children.Add(Meta(meta));
            if (last.HasFps)
            {
                body.Children.Add(BigNumber($"{last.AvgFps:0}", Loc.T("fps average")));
                var parts = new List<string> { Loc.F("1% low {0} fps", Math.Round(last.Low1)) };
                if (last.HitchesCounted) parts.Add(Loc.F(last.Stutters == 1 ? "{0} hitch" : "{0} hitches", last.Stutters));
                body.Children.Add(new TextBlock { Text = string.Join(" · ", parts), FontSize = 15, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 4, 0, 0) });
                // Compared with your session before it in the same game: written out, never colour alone.
                var prev = all.Skip(1).FirstOrDefault(s => s.HasFps && string.Equals(s.Game, last.Game, StringComparison.OrdinalIgnoreCase));
                if (prev != null && prev.AvgFps > 0)
                {
                    double ch = (last.AvgFps - prev.AvgFps) / prev.AvgFps;
                    body.Children.Add(States.Status(Math.Abs(ch) < 0.03 ? States.StatusKind.Info : ch > 0 ? States.StatusKind.Good : States.StatusKind.Warn,
                        Math.Abs(ch) < 0.03 ? Loc.T("About the same as last time") : Loc.F(ch > 0 ? "{0:+0%} vs last time" : "{0:+0%;-0%} vs last time", ch)).Also(x => x.Margin = new Thickness(0, 8, 0, 0)));
                }
                if (last.FrameTimeline is { Count: >= 8 } tl)
                {
                    var graph = Graph(tl);
                    Grid.SetRow(graph, 1);
                    layers.Children.Add(graph);
                }
            }
            else
            {
                // No frame rate for this session: recent sessions instead of empty numbers, and a way to fix it.
                body.Children.Add(History(all));
                var fix = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Fix FPS reading"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0),
                    ToolTip = Loc.T("Vanta counts frames with Intel's PresentMon while you play. Check that \"Count FPS while you play\" is on in Weekly report.") };
                fix.Click += (_, _) => W.Navigate("report");
                body.Children.Add(fix);
            }
            body.Children.Add(Actions(Loc.T("View session"), () => W.Navigate("report")));
        }
        _hero.Child = layers;
        Enter(_hero, 0);
    }

    FrameworkElement Kicker(string dot, string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (dot != null) sp.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = B(dot), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    TextBlock Meta(string text) => new() { Text = text, FontSize = 15, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap };

    TextBlock Note(string text) => new() { Text = text, FontSize = 15, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 24, 0, 0), LineHeight = 22 };

    FrameworkElement BigNumber(string value, string unit)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        sp.Children.Add(new TextBlock { Text = value, FontFamily = Res<FontFamily>("DisplayFont"), FontSize = 56, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), MinWidth = 96, VerticalAlignment = VerticalAlignment.Bottom });
        sp.Children.Add(new TextBlock { Text = unit, FontSize = 18, FontWeight = FontWeights.Medium, Foreground = B("TextDimBrush"), Margin = new Thickness(12, 0, 0, 12), VerticalAlignment = VerticalAlignment.Bottom });
        return sp;
    }

    FrameworkElement Actions(string main, Action click)
    {
        var b = new Button { Style = Res<Style>("PrimaryButton"), Content = main, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0), MinWidth = 140 };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Frame rate over the session (from the frame times Vanta kept), with its scale and time span written on it.</summary>
    FrameworkElement Graph(List<float> frameMs)
    {
        var fps = frameMs.Where(m => m > 0).Select(m => 1000.0 / m).ToList();
        if (fps.Count < 2) return new Border();
        double lo = Math.Floor(fps.Min() / 10) * 10, hi = Math.Ceiling(fps.Max() / 10) * 10;
        if (hi - lo < 20) hi = lo + 20;
        var fig = new PathFigure { StartPoint = new Point(0, 1 - (fps[0] - lo) / (hi - lo)) };
        var area = new PathFigure { StartPoint = new Point(0, 1), IsClosed = true };
        area.Segments.Add(new LineSegment(fig.StartPoint, false));
        for (int i = 1; i < fps.Count; i++)
        {
            var p = new Point((double)i / (fps.Count - 1), 1 - (fps[i] - lo) / (hi - lo));
            fig.Segments.Add(new LineSegment(p, true));
            area.Segments.Add(new LineSegment(p, false));
        }
        area.Segments.Add(new LineSegment(new Point(1, 1), false));
        var accent = Res<Brush>("AccentBrush");
        var grid = new Grid { Height = 80, Margin = new Thickness(32, 0, 32, 24), HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scale = new Grid { Margin = new Thickness(0, 0, 8, 0) };
        scale.Children.Add(new TextBlock { Text = $"{hi:0}", FontSize = 13, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Top });
        scale.Children.Add(new TextBlock { Text = $"{lo:0}", FontSize = 13, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Bottom });
        grid.Children.Add(scale);
        var plot = new Grid();
        Grid.SetColumn(plot, 1);
        plot.Children.Add(new Path { Data = new PathGeometry(new[] { area }), Stretch = Stretch.Fill, Fill = new SolidColorBrush(Color.FromArgb(0x38, 0x7C, 0x6C, 0xFF)) });
        plot.Children.Add(new Path { Data = new PathGeometry(new[] { fig }), Stretch = Stretch.Fill, Stroke = accent, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
        plot.Children.Add(new Border { BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1) });
        grid.Children.Add(plot);
        var span = new TextBlock { Text = Loc.T("Frame rate over the session"), FontSize = 13, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 4, 0, 0) };
        Grid.SetColumn(span, 1); Grid.SetRow(span, 1);
        grid.Children.Add(span);
        return grid;
    }

    /// <summary>The last few sessions (any game), so a hero without a frame rate still says something real.</summary>
    FrameworkElement History(List<PlaySession> all)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 24, 0, 0) };
        sp.Children.Add(new TextBlock { Text = Loc.T("Recent sessions"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 0, 0, 8) });
        foreach (var s in all.Take(3))
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            g.Children.Add(new TextBlock { Text = s.Game, FontSize = 15, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            var d = new TextBlock { Text = Dates.Duration(s.Minutes), FontSize = 15, Foreground = B("TextDimBrush") };
            var w = new TextBlock { Text = Dates.Ago(s.End), FontSize = 15, Foreground = B("TextDimBrush") };
            Grid.SetColumn(d, 1); Grid.SetColumn(w, 2);
            g.Children.Add(d); g.Children.Add(w);
            sp.Children.Add(g);
        }
        return sp;
    }

    async Task LoadArtAsync(string game, Border target, Border poster, Action noArt)
    {
        var img = await GameAura.ArtFor(game);
        if (target.Parent == null) return;
        if (img == null) { noArt(); return; }
        if (img is BitmapSource bs && bs.PixelWidth < bs.PixelHeight * 1.3)
        {
            // A cover, not wide art: stretched across the hero it would look blurry and blocky, so the backdrop is a
            // tiny copy smoothed up (a soft blur, made once) and the cover itself stands sharp on the right.
            BitmapSource soft = bs;
            try { soft = new TransformedBitmap(bs, new ScaleTransform(32.0 / bs.PixelWidth, 32.0 / bs.PixelWidth)); soft.Freeze(); } catch { }
            RenderOptions.SetBitmapScalingMode(target, BitmapScalingMode.Linear);
            target.Background = new ImageBrush(soft) { Stretch = Stretch.UniformToFill };
            poster.Background = new ImageBrush(bs) { Stretch = Stretch.UniformToFill };
            poster.Visibility = Visibility.Visible;
            poster.Opacity = 0;
            poster.BeginAnimation(OpacityProperty, Motion.To(1, 400, Motion.Out));
            target.BeginAnimation(OpacityProperty, Motion.To(0.7, 400, Motion.Out));
            return;
        }
        target.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
        target.BeginAnimation(OpacityProperty, Motion.To(1, 400, Motion.Out));
    }

    // ───────── Stats ─────────

    void ShowStats()
    {
        _stats.Children.Clear();
        _stats.ColumnDefinitions.Clear();
        var all = Sessions();
        var fps = all.FirstOrDefault(s => s.HasFps);
        var prev = fps == null ? null : all.SkipWhile(s => s != fps).Skip(1).FirstOrDefault(s => s.HasFps && string.Equals(s.Game, fps.Game, StringComparison.OrdinalIgnoreCase));
        var today = all.Where(s => s.End.Date == DateTime.Today).ToList();
        var week = all.Where(s => s.End > DateTime.Today.AddDays(-6)).ToList();
        int clips = 0, clipsToday = 0;
        try
        {
            var list = ClipLibrary.List(TweakEngine.State.Clips ??= new ClipSettings());
            clips = list.Count;
            clipsToday = list.Count(c => c.Created.Date == DateTime.Today);
        }
        catch { }

        // Only stats that have a real value: no dashes, no empty tiles. The row reflows to however many there are.
        var tiles = new List<(string Label, string Value, string Unit, string Change, bool? Better)>();
        string Change(double now, double before) => before > 0 ? $"{(now - before) / before:+0%;-0%;0%}" : null;
        // The hero already shows the last session's frame rate; the row only repeats it when it's from an earlier game.
        if (fps != null && fps != all.FirstOrDefault() && !GameSessionService.GameRunning)
        {
            tiles.Add((Loc.F("Average FPS · {0}", fps.Game), $"{fps.AvgFps:0}", "fps", prev != null ? Change(fps.AvgFps, prev.AvgFps) : null, prev == null ? null : fps.AvgFps >= prev.AvgFps));
            tiles.Add((Loc.T("1% low"), $"{fps.Low1:0}", "fps", prev != null ? Change(fps.Low1, prev.Low1) : null, prev == null ? null : fps.Low1 >= prev.Low1));
        }
        if (today.Count > 0) tiles.Add((Loc.T("Played today"), Dates.Duration(today.Sum(s => s.Minutes)), "", Loc.F(today.Count == 1 ? "{0} session" : "{0} sessions", today.Count), null));
        if (week.Count > 0) tiles.Add((Loc.T("Played this week"), Dates.Duration(week.Sum(s => s.Minutes)), "", Loc.F(week.Count == 1 ? "{0} session" : "{0} sessions", week.Count), null));
        if (clips > 0) tiles.Add((Loc.T("Clips saved"), $"{clips}", "", clipsToday > 0 ? Loc.F("+{0} today", clipsToday) : null, null));
        var most = week.GroupBy(x => x.Game).OrderByDescending(g => g.Sum(x => x.Minutes)).FirstOrDefault();
        if (most != null && week.Select(x => x.Game).Distinct().Count() > 1) tiles.Add((Loc.T("Most played this week"), most.Key, "", Dates.Duration(most.Sum(x => x.Minutes)), null));
        _stats.Visibility = tiles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            _stats.ColumnDefinitions.Add(new ColumnDefinition());
            var card = new Border { Style = Res<Style>("SmallCard"), Margin = new Thickness(i == 0 ? 0 : 8, 0, i == tiles.Count - 1 ? 0 : 8, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = t.Label, FontSize = 13, Foreground = B("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            var num = new TextBlock { Margin = new Thickness(0, 8, 0, 0), FontSize = 28, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            num.Inlines.Add(new System.Windows.Documents.Run(t.Value));
            if (t.Unit.Length > 0) num.Inlines.Add(new System.Windows.Documents.Run(" " + t.Unit) { FontSize = 15, FontWeight = FontWeights.Medium, Foreground = B("TextDimBrush") });
            sp.Children.Add(num);
            if (t.Change != null)
            {
                // A change is written out (+12%, "vs last time"), never shown by colour alone.
                var col = t.Better switch { true => "GoodBrush", false => "WarnBrush", _ => "TextDimBrush" };
                var words = t.Better == null ? t.Change : t.Change + " " + Loc.T("vs last time");
                sp.Children.Add(new TextBlock { Text = words, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = B(col), Margin = new Thickness(0, 4, 0, 0) });
            }
            card.Child = sp;
            Grid.SetColumn(card, i);
            Enter(card, 40 + i * 30);
            _stats.Children.Add(card);
        }
    }

    // ───────── Clips ─────────

    sealed record ClipRow(string Path, string Title, string Game, string When, string Length, ImageSource Thumb);

    async Task LoadClipsAsync()
    {
        List<ClipRow> rows;
        try
        {
            var s = TweakEngine.State.Clips ??= new ClipSettings();
            rows = await Task.Run(() => ClipLibrary.List(s).OrderByDescending(c => c.Created).Take(5)
                .Select(c => new ClipRow(c.Path, c.Heading, c.Game, Dates.Ago(c.Created), c.Seconds > 0 ? Length(c.Seconds) : "", ClipsPage.LoadImage(c.Thumbnail)))
                .ToList());
        }
        catch { rows = new(); }

        _clips.Children.Clear();
        _clipsState.Content = null;
        if (rows.Count == 0)
        {
            var c = TweakEngine.State.Clips;
            _clipsState.Content = c is { Enabled: true }
                ? States.Empty(Loc.F("No clips yet. Press {0} in a game to save the last {1} seconds.", ClipsService.HotkeyText(c.HotkeyModifiers, c.HotkeyKey), c.ReplaySeconds))
                : States.Empty(Loc.T("Clips is off. Turn it on to save your best moments with a hotkey."), Loc.T("Open Clips"), () => W.Navigate("clips"), primary: false);
        }
        for (int i = 0; i < rows.Count; i++) _clips.Children.Add(ClipCard(rows[i], i));
    }

    /// <summary>Clip length as the Clips page writes it (rounded to the second, so both pages agree).</summary>
    static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    FrameworkElement ClipCard(ClipRow r, int i)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 4, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var host = new Grid();
        var frame = new AspectBox { Child = host };
        var picture = r.Thumb != null ? new ImageBrush(r.Thumb) { Stretch = Stretch.UniformToFill } : null;
        var pic = new Border { CornerRadius = new CornerRadius(20), Background = (Brush)picture ?? B("Surface2Brush"), BorderBrush = B("EdgeBrush"), BorderThickness = new Thickness(1) };
        host.Children.Add(pic);
        host.Children.Add(new Border { CornerRadius = new CornerRadius(20), IsHitTestVisible = false, Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(0x80, 0, 0, 0), 1) }, 90) });
        if (r.Length.Length > 0)
            host.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12), Height = 24, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 12, 12, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0x0A, 0x0B, 0x10)),
                Child = new TextBlock { Text = r.Length, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
            });
        var play = GlassPlay(r.Thumb, 64);
        play.HorizontalAlignment = HorizontalAlignment.Center; play.VerticalAlignment = VerticalAlignment.Center;
        play.Opacity = 0.9;
        host.Children.Add(play);
        outer.Children.Add(frame);
        // Title, game and when, under the picture so they never fight with it.
        outer.Children.Add(new TextBlock { Text = r.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 12, 4, 0) });
        outer.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { r.Game, r.When }.Where(x => !string.IsNullOrEmpty(x))), FontSize = 13, Foreground = B("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 4, 4, 0) });

        // Hover: the card lifts a little and the picture plays through frames of the clip (from its filmstrip),
        // only while Vanta is the window in use. Paused during games, minimized or unfocused.
        var lift = new TranslateTransform();
        outer.RenderTransform = lift;
        DispatcherTimer preview = null;
        BitmapSource strip = null;
        int frameAt = 0;
        outer.MouseEnter += async (_, _) =>
        {
            lift.BeginAnimation(TranslateTransform.YProperty, Motion.To(-4, 150, Motion.Out));
            play.BeginAnimation(OpacityProperty, Motion.To(1, 150, Motion.Out));
            if (MainWindow.Resting || picture == null) return;
            strip ??= await Task.Run(() => LoadStrip(r.Path));
            if (strip == null || !outer.IsMouseOver || MainWindow.Resting) return;
            var moving = new ImageBrush(strip) { Stretch = Stretch.UniformToFill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            preview = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
            preview.Tick += (_, _) =>
            {
                if (MainWindow.Resting || !outer.IsMouseOver) { preview.Stop(); pic.Background = picture; return; }
                moving.Viewbox = new Rect(frameAt / 16.0, 0, 1 / 16.0, 1);
                frameAt = (frameAt + 1) % 16;
                pic.Background = moving;
            };
            preview.Start();
        };
        outer.MouseLeave += (_, _) =>
        {
            lift.BeginAnimation(TranslateTransform.YProperty, Motion.To(0, 150, Motion.Out));
            play.BeginAnimation(OpacityProperty, Motion.To(0.9, 150, Motion.Out));
            preview?.Stop();
            pic.Background = (Brush)picture ?? B("Surface2Brush");
        };
        Press.Attach(frame);
        var path = r.Path;
        outer.MouseLeftButtonUp += (_, _) => W.Navigate("clips", "open:" + path);
        System.Windows.Automation.AutomationProperties.SetName(outer, Loc.F("Play {0}", r.Title));
        outer.ToolTip = Loc.F("Play {0}", r.Title);
        Enter(outer, 120 + i * 40);
        return outer;
    }

    /// <summary>The clip's filmstrip (16 frames across the clip, made when it was first opened in the editor), if there is one.</summary>
    static BitmapSource LoadStrip(string clip)
    {
        try
        {
            var path = ClipLibrary.StripFor(clip);
            if (!System.IO.File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(path);
            img.DecodePixelWidth = 16 * 240;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    /// <summary>
    /// A round glass play button, like a lens over the picture: inside it the picture is magnified and tinted (so it
    /// reads as glass bending what's behind it), with a light rim on top and a white play mark. Drawn once; nothing
    /// is blurred live.
    /// </summary>
    internal static FrameworkElement GlassPlay(ImageSource behind, double size)
    {
        var g = new Grid { Width = size, Height = size, IsHitTestVisible = false };
        if (behind != null)
            g.Children.Add(new Ellipse { Fill = new ImageBrush(behind) { Stretch = Stretch.UniformToFill, Viewbox = new Rect(0.38, 0.3, 0.24, 0.4), ViewboxUnits = BrushMappingMode.RelativeToBoundingBox } });
        g.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)) });
        g.Children.Add(new Ellipse
        {
            StrokeThickness = 1.5,
            Stroke = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 0.5), new(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF), 1) }, 90),
        });
        g.Children.Add(new Ellipse
        {
            Margin = new Thickness(size * 0.12, size * 0.06, size * 0.12, size * 0.5),
            Fill = new LinearGradientBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90),
        });
        double s = size / 64;
        g.Children.Add(new Path { Data = Geometry.Parse("M26 20 L46 32 L26 44 Z"), Fill = Brushes.White, Stretch = Stretch.None, RenderTransform = new ScaleTransform(s, s), Margin = new Thickness(0) });
        return g;
    }

    // ───────── Bottom row ─────────

    Border BottomCard(int col, string title, out Grid body, out Grid head)
    {
        var card = new Border { Style = Res<Style>("Card"), Margin = new Thickness(col == 0 ? 0 : 8, 0, col == 2 ? 0 : 8, 0) };
        body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        head = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        head.Children.Add(new TextBlock { Text = Loc.T(title), Style = Res<Style>("CardTitle") });
        body.Children.Add(head);
        card.Child = body;
        Enter(card, 200 + col * 40);
        return card;
    }

    FrameworkElement WeekCard()
    {
        var card = BottomCard(0, "Your week", out var body, out var head);
        _weekTotal.FontSize = 13; _weekTotal.Foreground = B("TextDimBrush"); _weekTotal.HorizontalAlignment = HorizontalAlignment.Right; _weekTotal.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(_weekTotal);
        _weekBars.MinHeight = 140;
        Grid.SetRow(_weekBars, 1);
        body.Children.Add(_weekBars);
        card.ToolTip = Loc.T("Time played each day, from Vanta's play log on this PC.");
        return card;
    }

    void ShowWeek()
    {
        _weekBars.Children.Clear(); _weekBars.ColumnDefinitions.Clear(); _weekBars.RowDefinitions.Clear();
        var all = Sessions();
        var days = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).ToList();
        var mins = days.Select(d => all.Where(x => x.End.Date == d).Sum(x => x.Minutes)).ToList();
        _weekTotal.Text = mins.Sum() > 0 ? Loc.F("{0} played", Dates.Duration(mins.Sum())) : "";
        if (mins.Sum() <= 0)
        {
            var empty = States.Empty(Loc.T("Nothing played this week yet. Your play time shows here day by day."));
            _weekBars.Children.Add(empty);
            return;
        }
        double max = Math.Max(30, mins.Max());
        _weekBars.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        _weekBars.RowDefinitions.Add(new RowDefinition());
        _weekBars.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        for (int i = 0; i < 7; i++)
        {
            _weekBars.ColumnDefinitions.Add(new ColumnDefinition());
            // Each bar fills its share of the column's height (so the card has no empty band at any size).
            var col = new Grid { Margin = new Thickness(4, 0, 4, 0), MaxWidth = 32 };
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(max - mins[i] + 0.001, GridUnitType.Star) });
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(mins[i], max * 0.03), GridUnitType.Star) });
            var bar = new Border
            {
                CornerRadius = new CornerRadius(6, 6, 2, 2), Background = i == 6 ? B("AccentBrush") : B("SurfaceHoverBrush"),
                ToolTip = $"{days[i].ToString("dddd", C)}: {Dates.Duration(mins[i])}",
            };
            Grid.SetRow(bar, 2);
            col.Children.Add(bar);
            // Each day's time written just over its bar (days with no play stay unlabelled).
            if (mins[i] >= 1)
            {
                var hrs = new TextBlock { Text = mins[i] < 60 ? $"{mins[i]:0}m" : $"{mins[i] / 60:0.#}h", FontSize = 13, Foreground = B("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(-16, 0, -16, 4), TextAlignment = TextAlignment.Center };
                Grid.SetRow(hrs, 1);
                col.Children.Add(hrs);
            }
            Grid.SetColumn(col, i); Grid.SetRow(col, 1);
            _weekBars.Children.Add(col);
            var d = new TextBlock { Text = days[i].ToString("ddd", C), FontSize = 13, Foreground = B(i == 6 ? "TextBrush" : "TextDimBrush"), FontWeight = i == 6 ? FontWeights.SemiBold : FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(d, i); Grid.SetRow(d, 2);
            _weekBars.Children.Add(d);
        }
    }

    FrameworkElement PcCard()
    {
        var card = BottomCard(1, "Your PC right now", out var body, out _);
        var rows = new UniformGrid { Columns = 1 };
        Grid.SetRow(rows, 1);
        body.Children.Add(rows);
        var names = new[] { "Processor", "Graphics", "Memory", "Storage" };
        for (int i = 0; i < 4; i++)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = Loc.T(names[i]), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            var sub = new TextBlock { FontSize = 13, Foreground = B("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            left.Children.Add(sub);
            row.Children.Add(left);
            // Fixed width and fixed-width digits: the numbers change every second without anything moving.
            var val = new TextBlock { Text = "", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Top, MinWidth = 48, TextAlignment = TextAlignment.Right };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);
            sp.Children.Add(row);
            var track = new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = B("Surface2Brush") });
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = B("AccentBrush"), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform(0, 1) };
            track.Children.Add(fill);
            sp.Children.Add(track);
            rows.Children.Add(sp);
            _pc[i] = (val, fill, sub);
        }
        _ = Task.Run(() => (SystemInfo.Cpu, SystemInfo.GpuText)).ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) Dispatcher.BeginInvoke(() => { _pc[0].sub.Text = t.Result.Cpu; _pc[1].sub.Text = t.Result.GpuText; }); });
        card.MouseLeftButtonUp += (_, _) => W.Navigate("monitor");
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.ToolTip = Loc.T("Open Health for the whole picture");
        return card;
    }

    void SetBar(int i, double v, string text)
    {
        _pc[i].val.Text = text;
        if (_pc[i].bar.RenderTransform is ScaleTransform st)
        {
            if (MainWindow.Resting || !Motion.Enabled) { st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.ScaleX = Math.Clamp(v, 0, 1); }
            else st.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(Math.Clamp(v, 0, 1), 450, Motion.Out));
        }
    }

    void UpdatePc()
    {
        if (MainWindow.Resting && _pc[0].val.Text.Length > 0) return;
        try
        {
            if (LiveStats.Cpu.Count > 0)
            {
                SetBar(0, LiveStats.CpuNow, $"{LiveStats.CpuNow * 100:0}%");
                if (LiveStats.GpuNow is double g) SetBar(1, g, $"{g * 100:0}%");
                else { _pc[1].val.Text = ""; _pc[1].sub.ToolTip = Loc.T("Windows doesn't report this graphics card's load."); }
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
        var card = BottomCard(2, "Quick tools", out var body, out _);
        var rows = new UniformGrid { Columns = 1 };
        Grid.SetRow(rows, 1);
        body.Children.Add(rows);
        // Each tool with an icon of what it does: a broom for clean-up, a cursor with motion lines for input lag,
        // a power switch for startup apps, a gauge for the speed test.
        var tools = new (string Key, string Name, string Line, string Icon)[]
        {
            ("slate", "Clean slate", "Keep only the apps you choose", "M4 20 L12 12 M12 12 L16 8 L19 11 L15 15 Z M15 15 L18 20 M10 14 L6 18"),
            ("lag", "Input lag", "Find and fix what adds delay", "M6 4 L6 17 L9.5 13.5 L12 19 L14 18 L11.5 12.5 L16 12.5 Z M17 5 L20 5 M18 8 L21 8"),
            ("startup", "Startup apps", "Choose what starts with Windows", "M12 3 V11 M7.2 6.2 A7.5 7.5 0 1 0 16.8 6.2"),
            ("speed", "Speed test", "Ping, jitter and download speed", "M4.4 17 A8.5 8.5 0 1 1 19.6 17 M12 14 L16 9.5 M12 14 h0.01"),
        };
        foreach (var t in tools)
        {
            var g = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, MinHeight = 48, Margin = new Thickness(-8, 0, -8, 4) };
            var hover = new Border { CornerRadius = new CornerRadius(10), Background = B("GhostHoverFill"), Opacity = 0 };
            Grid.SetColumnSpan(hover, 3);
            g.Children.Add(hover);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = new Grid { Width = 36, Height = 36, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            tile.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = B("Surface2Brush") });
            tile.Children.Add(new Viewbox
            {
                Width = 20, Height = 20,
                Child = new Canvas { Width = 24, Height = 24, Children = { new Path { Data = Geometry.Parse(t.Icon), Stroke = B("TextBrush"), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round } } },
            });
            g.Children.Add(tile);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = Loc.T(t.Name), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            words.Children.Add(new TextBlock { Text = Loc.T(t.Line), FontSize = 13, Foreground = B("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(words, 1);
            g.Children.Add(words);
            var arrow = new TextBlock { Text = "\uE76C", FontFamily = Res<FontFamily>("IconFont"), FontSize = 12, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
            Grid.SetColumn(arrow, 2);
            g.Children.Add(arrow);
            g.MouseEnter += (_, _) => hover.BeginAnimation(OpacityProperty, Motion.To(1, 150, Motion.Out));
            g.MouseLeave += (_, _) => hover.BeginAnimation(OpacityProperty, Motion.To(0, 150, Motion.Out));
            var key = t.Key;
            g.MouseLeftButtonUp += (_, _) => W.Navigate(key);
            System.Windows.Automation.AutomationProperties.SetName(g, Loc.T(t.Name));
            rows.Children.Add(g);
        }
        return card;
    }

    // ───────── Motion ─────────

    /// <summary>Comes in with a short fade and an 8-pixel rise (opacity and a transform only); none with reduced motion.</summary>
    static void Enter(FrameworkElement el, int delay)
    {
        if (!Motion.Enabled) return;
        var t = el.RenderTransform as TranslateTransform ?? new TranslateTransform();
        el.RenderTransform = t;
        el.Opacity = 0;
        el.BeginAnimation(OpacityProperty, Motion.To(1, 240, Motion.Out, delay));
        t.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(8, 0, 300, Motion.Out, delay));
    }
}
