using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
/// Home (the target design): the game's world. The window's backdrop is the game you're playing or played last, in
/// its own art (see <see cref="GameAura"/>); over it, at the page's left edge, when you played, the game's name huge,
/// Play and View session; the session's frame rate big on the right; and across the whole window the session's
/// frame-rate line, in a colour from the art, with its worst dips marked. Under that: your games (click one to show
/// it), your three latest clips, and one status line (is the PC ready, processor, graphics, memory, played this week).
/// Nothing is invented: no session, no frame rate or no clip means that part says so, with one action.
/// The old Home cards moved: your week → Weekly report and "Played this week" here; quick tools → PC and search;
/// storage → Health; the start-with-Windows question → the status line.
/// </summary>
public sealed class HomePage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;
    static readonly CultureInfo C = CultureInfo.CurrentCulture;

    readonly Grid _root = new();
    readonly Grid _hero = new();             // the top: words, number and line over the art
    readonly Grid _lower = new();            // your games | recent clips
    readonly StackPanel _games = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
    readonly StackPanel _gamesBlock = new();
    readonly Grid _clips = new();
    readonly ContentControl _clipsState = new();
    readonly Grid _status = new();
    readonly StackPanel _statusLeft = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _startup = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    TextBlock _ready, _cpu, _gpu, _ram, _week;
    Path _readyIcon;
    readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(1) };
    TextBlock _liveFps;
    string _heroFor, _picked;
    int _toFix = -1;

    public HomePage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root, Focusable = false };
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.Children.Add(_hero);

        // ── Your games | Recent clips ──
        _lower.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _lower.ColumnDefinitions.Add(new ColumnDefinition());
        _gamesBlock.Children.Add(Heading("Your games"));
        _games.ClipToBounds = false;
        _gamesBlock.Children.Add(_games);
        _gamesBlock.Margin = new Thickness(0, 0, 48, 0);
        _lower.Children.Add(_gamesBlock);
        var clipsBlock = new StackPanel();
        clipsBlock.Children.Add(Heading("Recent clips"));
        var clipsHost = new Grid();
        clipsHost.Children.Add(_clips);
        clipsHost.Children.Add(_clipsState);
        clipsBlock.Children.Add(clipsHost);
        Grid.SetColumn(clipsBlock, 1);
        _lower.Children.Add(clipsBlock);
        Grid.SetRow(_lower, 1);
        _root.Children.Add(_lower);
        for (int i = 0; i < 3; i++) _clips.ColumnDefinitions.Add(new ColumnDefinition());

        // ── Status line ──
        BuildStatus();
        S(_status);
        Grid.SetRow(_status, 2);
        _root.Children.Add(_status);

        SizeChanged += (_, _) => Fit();
        Action pads = () => Dispatcher.BeginInvoke(new Action(Fit));
        Action onStats = () => Dispatcher.BeginInvoke(new Action(UpdateStatus));
        Action onAura = () => Dispatcher.BeginInvoke(new Action(() => { _heroFor = null; ShowHero(); }));
        // Static events would keep this page alive after Vanta lets go of it: subscribe only while it's on screen.
        Loaded += (_, _) => { LiveStats.Updated += onStats; MainWindow.PadsChanged += pads; GameAura.Changed += onAura; };
        Unloaded += (_, _) => { LiveStats.Updated -= onStats; MainWindow.PadsChanged -= pads; GameAura.Changed -= onAura; };
        // The live frame rate ticks once a second, only while Home is on screen and Vanta isn't resting.
        _live.Tick += (_, _) =>
        {
            if (MainWindow.Resting) return;
            if (GameSessionService.GameRunning != (_heroFor?.StartsWith("running:") == true)) { _picked = null; _heroFor = null; ShowHero(); ShowGames(); return; }
            if (_liveFps != null && GameSessionService.GameFrameMs is var ms && ms > 0) _liveFps.Text = $"{1000 / ms:0}";
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) _live.Start(); else _live.Stop(); };
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    TextBlock Heading(string text) => S(new TextBlock { Text = Loc.T(text), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), Margin = new Thickness(0, 0, 0, 12) });

    public void OnShown(object parameter)
    {
        _heroFor = null;
        _picked = null;
        Fit();
        ShowHero();
        ShowGames();
        _ = LoadClipsAsync();
        UpdateStatus();
        _ = CheckLagAsync();
    }

    // ───────── Size ─────────

    static double WindowHeight => Math.Max(MainWindow.WindowSize.Height, 600);
    static double WindowWidth => Math.Max(MainWindow.WindowSize.Width, 800);
    /// <summary>Height of the band the frame-rate line is drawn in, under the hero's words.</summary>
    static double TraceHeight => Math.Round(Math.Clamp(WindowHeight * 0.1, 64, 140));

    /// <summary>
    /// Sizes from the window (the target): the hero's words end at 59% of the window's height (at least 400 px), the
    /// frame-rate line under them, then games and clips take what's left above the status line, so the whole page fits
    /// the window. The title is 8.2% of the window's width (64 to 160 px, 190 on very wide screens).
    /// </summary>
    void Fit()
    {
        double l = MainWindow.PadLeft, r = MainWindow.PadRight, H = WindowHeight, Wd = WindowWidth;
        _scale.ScaleX = _scale.ScaleY = MainWindow.UiScale;
        double words = Math.Max(H * 0.59, 400) - 64;   // the page starts under the 64 px top bar
        _hero.Height = words + TraceHeight;
        if (_hero.RowDefinitions.Count == 2) _hero.RowDefinitions[1].Height = new GridLength(TraceHeight);
        _lower.Margin = new Thickness(l, 0, r, 0);
        _status.Margin = new Thickness(l, 20, r, 20);
        double content = Math.Clamp(H - 64 - _hero.Height - (34 + 70) * MainWindow.UiScale, 120, H * 0.19);
        if (_title != null)
        {
            _title.FontSize = Wd >= 2200 ? 190 : Math.Clamp(Wd * 0.082, 64, 160);
            _titleBox.MaxWidth = Math.Max(200, Wd - l - r - 320);
        }
        if (_words != null) _words.Margin = new Thickness(l, 0, 0, 24);
        double num = Math.Clamp(Wd * 0.058, 72, 150);
        if (_bigNumber != null) { _bigNumber.FontSize = num; _bigNumber.Margin = new Thickness(0, 0, -4, -num * 0.1); }
        if (_number != null) _number.Margin = new Thickness(0, 0, r, 24);
        // A tall cover stands at the top right, ending well above the frame-rate number.
        if (_poster != null) { _poster.Margin = new Thickness(0, 24, r, 0); _poster.MaxHeight = Math.Clamp(words - 24 - num - 110, 0, 300); _poster.Visibility = _poster.MaxHeight < 120 ? Visibility.Collapsed : Visibility.Visible; }
        _clipHeight = content;
        foreach (FrameworkElement c in _clips.Children) c.Height = content;
        double s = content / 196;
        foreach (FrameworkElement t in _games.Children) if (t.Tag is bool sel) { t.Width = (sel ? 148 : 112) * s; t.Height = (sel ? 196 : 150) * s; }
    }
    TextBlock _bigNumber;

    /// <summary>One scale for Home's small words and buttons, so they grow with big windows like the target (1 at 1080p, up to 1.33 at 1440p).</summary>
    readonly ScaleTransform _scale = new(1, 1);
    T S<T>(T e) where T : FrameworkElement { e.LayoutTransform = _scale; return e; }
    double _clipHeight = 196;

    // ───────── Sessions ─────────

    static List<PlaySession> Sessions() =>
        TweakEngine.State.Report?.Sessions?.Where(x => x.Minutes >= 2 && !string.IsNullOrWhiteSpace(x.Game)).OrderByDescending(x => x.End).ToList() ?? new();

    // ───────── Hero ─────────

    TextBlock _title;
    Viewbox _titleBox;
    FrameworkElement _words, _number, _poster;

    void ShowHero()
    {
        var running = GameSessionService.GameRunning ? GameSessionService.CurrentGame : null;
        var all = Sessions();
        string game = _picked ?? running ?? all.FirstOrDefault()?.Game;
        bool live = running != null && string.Equals(game, running, StringComparison.OrdinalIgnoreCase);
        var last = all.FirstOrDefault(s => string.Equals(s.Game, game, StringComparison.OrdinalIgnoreCase));
        var key = (live ? "running:" : "last:") + game + last?.End.Ticks + GameAura.Game;
        if (_heroFor == key) return;
        _heroFor = key;
        _liveFps = null;
        _bigNumber = null;
        _hero.Children.Clear();
        _hero.RowDefinitions.Clear();
        _hero.RowDefinitions.Add(new RowDefinition());
        _hero.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TraceHeight) });

        if (game == null) GameAura.ShowDefault(); else GameAura.ShowGame(game);
        bool forThis = game != null && string.Equals(GameAura.Game, game, StringComparison.OrdinalIgnoreCase);

        // A tall cover (no wide art for this game) stands as a sharp poster on the right instead of being stretched.
        _poster = null;
        if (forThis && GameAura.Picture == null && GameAura.Art is ImageSource cover)
        {
            var p = new Border { CornerRadius = new CornerRadius(16), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill }, Width = 200, Height = 300 };
            _poster = new Viewbox { Child = p, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, MaxHeight = 300 };
            _hero.Children.Add(_poster);
        }

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        _words = words;
        _title = new TextBlock { FontFamily = Res<FontFamily>("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, Margin = new Thickness(-4, 0, 0, 0) };
        _titleBox = new Viewbox { Child = _title, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform };

        if (game == null)
        {
            words.Children.Add(Kicker(Loc.T("Your games")));
            _title.Text = Loc.T("No game played yet");
            words.Children.Add(_titleBox);
            words.Children.Add(new TextBlock { Text = Loc.T("Play a game and Vanta shows how long you played and how smooth it ran, right here."), FontSize = 16, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 560, Margin = new Thickness(0, 8, 0, 0) });
            words.Children.Add(Buttons((Loc.T("Open Games"), () => W.Navigate("games"), false), default));
            _hero.Children.Add(words);
            _number = null;
            Fit();
            Enter(words, 0);
            return;
        }

        var week = all.Where(s => string.Equals(s.Game, game, StringComparison.OrdinalIgnoreCase) && s.End > DateTime.Today.AddDays(-6)).ToList();
        _title.Text = game;
        int? steam = null;
        try { steam = Core.Games.GameArt.SteamAppId(game); } catch { }
        Action play = steam is int id ? () => { try { Process.Start(new ProcessStartInfo($"steam://rungameid/{id}") { UseShellExecute = true }); } catch { W.Toast(Loc.T("Steam didn't open."), ToastKind.Warning); } } : null;

        FrameworkElement number;
        if (live)
        {
            words.Children.Add(Kicker(week.Count > 0 ? Loc.F("Playing now · {0} this week", Dates.Duration(week.Sum(s => s.Minutes))) : Loc.T("Playing now"), true));
            words.Children.Add(_titleBox);
            words.Children.Add(Buttons((Loc.T("Open game page"), () => W.Navigate("games"), false), default));
            var ms = GameSessionService.GameFrameMs;
            if (ms > 0)
            {
                number = BigNumber($"{1000 / ms:0}", Loc.T("fps right now"), null);
                _liveFps = (TextBlock)((StackPanel)number).Children[0];
            }
            else number = Side(new TextBlock { Text = Loc.T("Vanta is reading this game's frame rate. It shows here in a few seconds if the game allows it."), FontSize = 15, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
        }
        else
        {
            var meta = Loc.F("Last played {0}", Dates.Ago(last.End)) + " · " + Dates.Duration(last.Minutes);
            if (week.Count > 1) meta += " · " + Loc.F("{0} sessions this week", week.Count);
            words.Children.Add(Kicker(meta));
            words.Children.Add(_titleBox);
            // Play only when Vanta knows how to start the game (Steam); otherwise View session is the main button.
            words.Children.Add(play != null
                ? Buttons((Loc.T("Play"), play, true), (Loc.T("View session"), () => W.Navigate("report")))
                : Buttons((Loc.T("View session"), () => W.Navigate("report"), false), default));
            if (last.HasFps)
            {
                string sub = Loc.F("fps average · 1% low {0}", Math.Round(last.Low1));
                // Compared with your session before it in the same game: written out, never colour alone.
                string vs = null;
                var prev = all.SkipWhile(s => s != last).Skip(1).FirstOrDefault(s => s.HasFps && string.Equals(s.Game, last.Game, StringComparison.OrdinalIgnoreCase));
                if (prev != null && prev.AvgFps > 0)
                {
                    double ch = (last.AvgFps - prev.AvgFps) / prev.AvgFps;
                    vs = Math.Abs(ch) < 0.03 ? Loc.T("About the same as last time") : Loc.F(ch > 0 ? "{0:+0%} vs last time" : "{0:+0%;-0%} vs last time", ch);
                }
                if (last.HitchesCounted) vs = string.Join(" · ", new[] { vs, Loc.F(last.Stutters == 1 ? "{0} hitch" : "{0} hitches", last.Stutters) }.Where(x => x != null));
                number = BigNumber($"{last.AvgFps:0}", sub, vs);
                if (last.FrameTimeline is { Count: >= 8 } tl)
                {
                    var trace = new Trace(tl, GameAura.Game == game ? GameAura.Accent : Color.FromRgb(0x7D, 0x6B, 0xFF), Res<FontFamily>("UiFont"))
                    { ToolTip = Loc.T("Frame rate over the session") };
                    Grid.SetRow(trace, 1);
                    _hero.Children.Add(trace);
                }
            }
            else number = Side(History(all), FixFps());
        }
        _hero.Children.Add(words);
        if (number != null) { number.HorizontalAlignment = HorizontalAlignment.Right; number.VerticalAlignment = VerticalAlignment.Bottom; _hero.Children.Add(number); }
        _number = number;
        Fit();
        Enter(words, 0);
        if (number != null) Enter(number, 60);
    }

    FrameworkElement Kicker(string text, bool liveDot = false)
    {
        var sp = S(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) });
        if (liveDot) sp.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = B("GoodBrush"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = text, FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    /// <summary>One purple main button (with a play mark for Play) and, when given, one glass second button.</summary>
    FrameworkElement Buttons((string Text, Action Click, bool PlayMark) main, (string Text, Action Click) second)
    {
        var sp = S(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) });
        object content = main.Text;
        if (main.PlayMark)
        {
            var c = new StackPanel { Orientation = Orientation.Horizontal };
            c.Children.Add(new Path { Data = Geometry.Parse("M0 0 L11 6.5 L0 13 Z"), Fill = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            c.Children.Add(new TextBlock { Text = main.Text, VerticalAlignment = VerticalAlignment.Center });
            content = c;
        }
        var b = new Button { Style = Res<Style>("CtaButton"), Content = content };
        System.Windows.Automation.AutomationProperties.SetName(b, main.Text);
        b.Click += (_, _) => main.Click();
        sp.Children.Add(b);
        if (second.Text != null)
        {
            var g = new Button { Style = Res<Style>("CtaGlassButton"), Content = second.Text, Margin = new Thickness(12, 0, 0, 0) };
            g.Click += (_, _) => second.Click();
            sp.Children.Add(g);
        }
        return sp;
    }

    FrameworkElement BigNumber(string value, string unit, string extra)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        double size = Math.Clamp(WindowWidth * 0.058, 72, 150);
        _bigNumber = new TextBlock { Text = value, FontFamily = Res<FontFamily>("DisplayFont"), FontSize = size, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -4, -size * 0.1) };
        sp.Children.Add(_bigNumber);
        sp.Children.Add(S(new TextBlock { Text = unit, FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Right }));
        if (extra != null) sp.Children.Add(S(new TextBlock { Text = extra, FontSize = 14, Foreground = B("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) }));
        return sp;
    }

    /// <summary>The right-hand block when there's no frame rate to show big: a small glass panel.</summary>
    FrameworkElement Side(params FrameworkElement[] parts)
    {
        var sp = new StackPanel();
        foreach (var p in parts) sp.Children.Add(p);
        return S(new Border { Child = sp, Padding = new Thickness(20, 16, 20, 16), CornerRadius = new CornerRadius(16), MaxWidth = 380,
            Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x14, 0x14, 0x1C)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x21, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) });
    }

    FrameworkElement FixFps()
    {
        var fix = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Fix FPS reading"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0),
            ToolTip = Loc.T("Vanta counts frames with Intel's PresentMon while you play. Check that \"Count FPS while you play\" is on in Weekly report.") };
        fix.Click += (_, _) => W.Navigate("report");
        return fix;
    }

    /// <summary>The last few sessions (any game), so a hero without a frame rate still says something real.</summary>
    FrameworkElement History(List<PlaySession> all)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = Loc.T("No frame rate for this session. Recent sessions:"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        foreach (var s in all.Take(3))
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.Children.Add(new TextBlock { Text = s.Game, FontSize = 14, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            var d = new TextBlock { Text = Dates.Duration(s.Minutes), FontSize = 14, Foreground = B("TextDimBrush"), TextAlignment = TextAlignment.Right };
            var w = new TextBlock { Text = Dates.Ago(s.End), FontSize = 14, Foreground = B("TextDimBrush"), TextAlignment = TextAlignment.Right };
            Grid.SetColumn(d, 1); Grid.SetColumn(w, 2);
            g.Children.Add(d); g.Children.Add(w);
            sp.Children.Add(g);
        }
        return sp;
    }

    /// <summary>
    /// The session's frame rate as one line across the whole window, in the art's colour, with a soft fill under it
    /// and its three deepest dips marked ("65 fps hitch"). Drawn once per size (OnRender); nothing animates.
    /// </summary>
    sealed class Trace : FrameworkElement
    {
        readonly List<double> _fps;
        readonly Color _c;
        readonly Typeface _face;
        public Trace(List<float> frameMs, Color c, FontFamily font)
        {
            _fps = frameMs.Where(m => m > 0).Select(m => 1000.0 / m).ToList();
            _c = c;
            _face = new Typeface(font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
            IsHitTestVisible = true;
            Background = Brushes.Transparent;
        }
        Brush Background { get; }

        /// <summary>Up to three dips well under the session's usual frame rate, spread apart.</summary>
        internal static List<int> Dips(List<double> fps)
        {
            var sorted = fps.OrderBy(x => x).ToList();
            double median = sorted[sorted.Count / 2];
            var picks = new List<int>();
            foreach (var i in Enumerable.Range(1, fps.Count - 2).OrderBy(i => fps[i]))
            {
                if (fps[i] > median * 0.8 || picks.Count == 3) break;
                if (fps[i] > fps[i - 1] || fps[i] > fps[i + 1]) continue;
                if (picks.Any(p => Math.Abs(p - i) < fps.Count / 8)) continue;
                picks.Add(i);
            }
            return picks;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            if (_fps.Count < 2 || w <= 0) return;
            double top = 8, band = h - 44;
            double lo = _fps.Min(), hi = _fps.Max();
            if (hi - lo < 10) { lo -= 5; hi += 5; }
            Point P(int i) => new(w * i / (_fps.Count - 1), top + band * (1 - (_fps[i] - lo) / (hi - lo)));
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(P(0), false, false);
                for (int i = 1; i < _fps.Count; i++) g.LineTo(P(i), true, true);
            }
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(0, h), true, true);
                for (int i = 0; i < _fps.Count; i++) g.LineTo(P(i), false, false);
                g.LineTo(new Point(w, h), false, false);
            }
            line.Freeze(); area.Freeze();
            var fill = new LinearGradientBrush(Color.FromArgb(0x45, _c.R, _c.G, _c.B), Color.FromArgb(0, _c.R, _c.G, _c.B), 90);
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(_c), 2) { LineJoin = PenLineJoin.Round }, line);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var i in Dips(_fps))
            {
                var p = P(i);
                dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(_c), 2), p, 5, 5);
                var t = new FormattedText(Loc.F("{0} fps hitch", Math.Round(_fps[i])), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _face, 13, Brushes.White, dpi);
                double x = Math.Min(p.X + 10, w - t.Width - 8);
                dc.DrawText(t, new Point(x, Math.Min(p.Y - t.Height / 2, h - t.Height - 2)));
            }
        }
    }

    // ───────── Your games ─────────

    /// <summary>Games you've played (newest first), as cover tiles; the one on show is bigger with a white outline. No cover: just the name.</summary>
    void ShowGames()
    {
        _games.Children.Clear();
        var all = Sessions();
        var names = all.Select(s => s.Game).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (GameSessionService.GameRunning && GameSessionService.CurrentGame is string run && !names.Contains(run, StringComparer.OrdinalIgnoreCase)) names.Insert(0, run);
        names = names.Take(3).ToList();
        _gamesBlock.Visibility = names.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        string shown = _picked ?? (GameSessionService.GameRunning ? GameSessionService.CurrentGame : all.FirstOrDefault()?.Game);
        for (int i = 0; i < names.Count; i++)
        {
            var name = names[i];
            bool sel = string.Equals(name, shown, StringComparison.OrdinalIgnoreCase);
            var tile = new Grid { Tag = sel, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.Hand };
            var pic = new Border { CornerRadius = new CornerRadius(14), Background = B("Surface2Brush"), Margin = new Thickness(sel ? 4 : 0) };
            tile.Children.Add(pic);
            tile.Children.Add(new Border { CornerRadius = new CornerRadius(14), Margin = pic.Margin, IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.5), new(Color.FromArgb(0xB0, 0, 0, 0), 1) }, 90) });
            tile.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.WrapWithOverflow, MaxHeight = 40, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(sel ? 16 : 12, 0, 10, sel ? 16 : 12) });
            if (sel) tile.Children.Add(new Border { CornerRadius = new CornerRadius(18), BorderBrush = Brushes.White, BorderThickness = new Thickness(3), IsHitTestVisible = false });
            _ = Cover(name, pic);
            Press.Attach(tile);
            tile.MouseLeftButtonUp += (_, _) => { _picked = name; ShowHero(); ShowGames(); };
            tile.ToolTip = Loc.F("Show {0}", name);
            System.Windows.Automation.AutomationProperties.SetName(tile, Loc.F("Show {0}", name));
            _games.Children.Add(tile);
            Enter(tile, 120 + i * 40);
        }
        Fit();
    }

    static async Task Cover(string game, Border into)
    {
        ImageSource img = null;
        try { img = Core.Games.GameArt.Bundled(game) ?? await GameAura.ArtFor(game); } catch { }
        if (img != null) into.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
    }

    // ───────── Clips ─────────

    sealed record ClipRow(string Path, string Title, string Game, string When, string Length, ImageSource Thumb);

    async Task LoadClipsAsync()
    {
        List<ClipRow> rows;
        try
        {
            var s = TweakEngine.State.Clips ??= new ClipSettings();
            rows = await Task.Run(() => ClipLibrary.List(s).OrderByDescending(c => c.Created).Take(3)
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
        for (int i = 0; i < rows.Count; i++)
        {
            var card = ClipCard(rows[i], i);
            Grid.SetColumn(card, i);
            _clips.Children.Add(card);
        }
        Fit();
    }

    /// <summary>A clip: its picture, title and "game · length · when" written on it, and a glass play button in the corner.</summary>
    FrameworkElement ClipCard(ClipRow r, int i)
    {
        var host = new Grid { Margin = new Thickness(i == 0 ? 0 : 8, 0, i == 2 ? 0 : 8, 0), Cursor = Cursors.Hand, Height = _clipHeight };
        var picture = r.Thumb != null ? new ImageBrush(r.Thumb) { Stretch = Stretch.UniformToFill } : null;
        var pic = new Border { CornerRadius = new CornerRadius(16), Background = (Brush)picture ?? B("Surface2Brush"), BorderBrush = B("EdgeBrush"), BorderThickness = new Thickness(1) };
        host.Children.Add(pic);
        host.Children.Add(new Border { CornerRadius = new CornerRadius(16), IsHitTestVisible = false, Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.45), new(Color.FromArgb(0xC0, 0, 0, 0), 1) }, 90) });
        var words = S(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 76, 16), IsHitTestVisible = false });
        words.Children.Add(new TextBlock { Text = r.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { r.Game, r.Length, r.When }.Where(x => !string.IsNullOrEmpty(x))), FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        host.Children.Add(words);
        var play = S(GlassPlay(r.Thumb, 46));
        play.HorizontalAlignment = HorizontalAlignment.Right; play.VerticalAlignment = VerticalAlignment.Bottom; play.Margin = new Thickness(0, 0, 14, 14);
        host.Children.Add(play);

        // Hover: the picture plays through frames of the clip (from its filmstrip), only while Vanta is in use.
        DispatcherTimer preview = null;
        BitmapSource strip = null;
        int frameAt = 0;
        host.MouseEnter += async (_, _) =>
        {
            if (MainWindow.Resting || picture == null) return;
            strip ??= await Task.Run(() => LoadStrip(r.Path));
            if (strip == null || !host.IsMouseOver || MainWindow.Resting) return;
            var moving = new ImageBrush(strip) { Stretch = Stretch.UniformToFill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            preview = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
            preview.Tick += (_, _) =>
            {
                if (MainWindow.Resting || !host.IsMouseOver) { preview.Stop(); pic.Background = picture; return; }
                moving.Viewbox = new Rect(frameAt / 16.0, 0, 1 / 16.0, 1);
                frameAt = (frameAt + 1) % 16;
                pic.Background = moving;
            };
            preview.Start();
        };
        host.MouseLeave += (_, _) => { preview?.Stop(); pic.Background = (Brush)picture ?? B("Surface2Brush"); };
        Press.Attach(host);
        var path = r.Path;
        host.MouseLeftButtonUp += (_, _) => W.Navigate("clips", "open:" + path);
        System.Windows.Automation.AutomationProperties.SetName(host, Loc.F("Play {0}", r.Title));
        host.ToolTip = Loc.F("Play {0}", r.Title);
        Enter(host, 160 + i * 40);
        return host;
    }

    // ───────── Status line ─────────

    void BuildStatus()
    {
        _status.ColumnDefinitions.Add(new ColumnDefinition());
        _status.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _status.Children.Add(_statusLeft);

        // Is the PC ready: what Input lag finds to fix (checked once each time Home opens, off the screen's thread).
        var ready = Item(null, "lag", Loc.T("Open Input lag"));
        _readyIcon = new Path { Width = 14, Height = 14, Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        ((StackPanel)ready.Child).Children.Insert(0, _readyIcon);
        _ready = (TextBlock)((StackPanel)ready.Child).Children[1];
        _ready.FontWeight = FontWeights.SemiBold;
        _statusLeft.Children.Add(ready);
        (_cpu = Add("Processor", "monitor")).Text = "";
        (_gpu = Add("Graphics", "monitor")).Text = "";
        (_ram = Add("Memory", "monitor")).Text = "";
        (_week = Add("Played this week", "report")).Text = "";

        // Start Vanta with Windows (asked once): a quiet line at the right, not a card.
        _startup.Children.Add(new TextBlock { Text = Loc.T("Start Vanta with Windows?"), FontSize = 14, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
        var on = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Turn on"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Start Vanta with Windows, so clips and game boosts are ready when you play.") };
        on.Click += (_, _) =>
        {
            if (AppStartup.Set(true)) { _startup.Visibility = Visibility.Collapsed; W.Toast(Loc.T("Vanta will start with Windows, in the tray.")); }
            else W.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning);
        };
        var no = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Not now"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = B("TextDimBrush") };
        no.Click += (_, _) => { TweakEngine.State.Settings.StartupCardDismissed = true; TweakEngine.Save(); _startup.Visibility = Visibility.Collapsed; };
        _startup.Children.Add(on); _startup.Children.Add(no);
        Grid.SetColumn(_startup, 1);
        _status.Children.Add(_startup);

        TextBlock Add(string label, string page)
        {
            var b = Item(Loc.T(label), page, page == "report" ? Loc.T("Open Weekly report") : Loc.T("Open Health"));
            var sp = (StackPanel)b.Child;
            var val = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(val);
            _statusLeft.Children.Add(b);
            return val;
        }
    }

    Border Item(string label, string page, string tip)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = label ?? "", FontSize = 15, Foreground = B(label == null ? "TextBrush" : "TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
        var b = new Border { Child = sp, Background = Brushes.Transparent, Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 0, 34, 0), Cursor = Cursors.Hand, ToolTip = tip };
        b.MouseLeftButtonUp += (_, _) => W.Navigate(page);
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    async Task CheckLagAsync()
    {
        try { _toFix = await Task.Run(() => Core.Input.LagCheck.Run().Count(f => f.State == Core.Input.LagState.Fix)); }
        catch { _toFix = -1; }
        UpdateStatus();
    }

    void UpdateStatus()
    {
        if (_ready == null) return;
        var st = TweakEngine.State.Settings;
        _startup.Visibility = AppStartup.IsOn || st.StartupCardDismissed || st.AskedStartWithWindows ? Visibility.Collapsed : Visibility.Visible;
        _ready.Text = _toFix switch { < 0 => Loc.T("Checking your PC"), 0 => Loc.T("Your PC is ready"), 1 => Loc.T("1 thing to fix"), _ => Loc.F("{0} things to fix", _toFix) };
        _readyIcon.Data = Geometry.Parse(_toFix > 0 ? "M12 4 V14 M12 19 h0.01" : "M4 12 L9.5 17.5 L20 7");
        _readyIcon.Stroke = B(_toFix > 0 ? "WarnBrush" : _toFix == 0 ? "GoodBrush" : "TextDimBrush");
        _readyIcon.Visibility = _toFix < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (MainWindow.Resting && _cpu.Text.Length > 0) return;
        try
        {
            if (LiveStats.Cpu.Count > 0)
            {
                _cpu.Text = $"{LiveStats.CpuNow * 100:0}%";
                _gpu.Text = LiveStats.GpuNow is double g ? $"{g * 100:0}%" : "";
                _ram.Text = $"{LiveStats.RamNow * 100:0}%";
                ((FrameworkElement)_ram.Parent).ToolTip = Loc.F("{0} of {1} in use", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0));
            }
            foreach (var t in new[] { _cpu, _gpu, _ram }) ((FrameworkElement)((FrameworkElement)t.Parent).Parent).Visibility = t.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { }
        var week = Sessions().Where(s => s.End > DateTime.Today.AddDays(-6)).Sum(s => s.Minutes);
        _week.Text = week > 0 ? Dates.Duration(week) : "";
        ((FrameworkElement)((FrameworkElement)_week.Parent).Parent).Visibility = week > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Clip length as the Clips page writes it (rounded to the second, so both pages agree).</summary>
    static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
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
