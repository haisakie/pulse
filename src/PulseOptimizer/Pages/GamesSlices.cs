using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pulse.Core;
using Pulse.Core.Games;
using Pulse.Ui;
using Path = System.Windows.Shapes.Path;

namespace Pulse.Pages;

/// <summary>
/// Games (the target design): your games as full-height panels side by side, each in its own art. The chosen one opens
/// wide (about 700 ms) and shows how far its checklist is, its name huge, its first checks (tick them right there),
/// Finish setup and Play. The others show their name and "N of M ready". The last, narrow panel opens All games:
/// the full library, adding a game, the 35 more supported games and Find something new. Under the panels, one line
/// with the three switches that work in every game (Game mode, Boost while I play, Performance overlay) and the way to
/// the overlay's options and the connection and stutter tools. Finish setup opens the single game page: the same
/// panel, full window, with its whole checklist, the pro settings, the delay check and the sessions.
/// </summary>
public partial class GamesPage
{
    Grid _slicesView;
    SlicePanel _slices;
    CheckBox _barGameMode, _barBoost, _barOverlay;
    Button _barOverlayOptions;
    string _picked;
    bool _detailFromLibrary;
    const double BarHeight = 92;

    static double WinH => Math.Max(MainWindow.WindowSize.Height, 600);
    static double WinW => Math.Max(MainWindow.WindowSize.Width, 800);
    static double TitleSize => WinW >= 2200 ? 190 : Math.Clamp(WinW * 0.082, 64, 160);

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    void BuildSlicesView()
    {
        _slicesView = new Grid();
        _slicesView.RowDefinitions.Add(new RowDefinition());
        _slicesView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BarHeight) });
        _slices = new SlicePanel { Gap = 3 };
        _slicesView.Children.Add(_slices);
        _slicesLoading = new TextBlock { Text = Loc.T("Finding your games…"), FontSize = 15, Foreground = B("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _slicesView.Children.Add(_slicesLoading);

        // ── The line under the panels: the three switches for every game, then the way to their options and tools ──
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(bar, 1);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _barGameMode = BarSwitch(left, "Game mode", "Sets Windows to its Best performance power mode while you play, and back afterwards. Stays on the Balanced plan, which AMD Ryzen X3D and Intel P-core/E-core processors need. Helps most on laptops.", GameModeSwitch);
        _barBoost = BarSwitch(left, "Boost while I play", "Busy background apps like browsers and launchers get a lower priority and OneDrive pauses. Voice, music and recording apps are never touched. Its hitch comparison is in All games.", BoostSwitch);
        _barOverlay = BarSwitch(left, "Performance overlay", "FPS, 1% low, frame times, CPU and GPU load and temperature in a corner of the game. Ctrl+Shift+O hides it.", OverlaySwitch);
        bar.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _barOverlayOptions = BarLink(right, "Overlay options", () => ShowLibrary(WhileAnchor));
        BarLink(right, "Lag check, ping and stutters", () => ShowLibrary(ToolsAnchor));
        Grid.SetColumn(right, 1);
        bar.Children.Add(right);
        _slicesView.Children.Add(bar);
        _bar = bar;

        PageRoot.Children.Insert(0, _slicesView);

        // All games: the pages Vanta has for single games, at the top (they used to be tabs over Games).
        var pagesRow = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        pagesRow.Children.Add(new TextBlock { Text = Loc.T("Game pages"), Style = Res<Style>("H2") });
        var pageButtons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (key, name) in new[] { ("valorant", "VALORANT"), ("roblox", "Roblox"), ("poe2", "Path of Exile 2") })
        {
            var b = new Button { Style = Res<Style>("GhostButton"), Content = name, Margin = new Thickness(0, 0, 10, 10), ToolTip = Loc.F("Open the {0} page", name) };
            b.Click += (_, _) => MainWindow.Instance.Navigate(key);
            pageButtons.Children.Add(b);
        }
        pagesRow.Children.Add(pageButtons);
        LibraryPanel.Children.Insert(LibraryPanel.Children.IndexOf(WhileAnchor), pagesRow);

        Action pads = () => Dispatcher.BeginInvoke(new Action(Fit));
        Loaded += (_, _) => { MainWindow.PadsChanged += pads; Fit(); };
        Unloaded += (_, _) => MainWindow.PadsChanged -= pads;
    }
    Grid _bar;
    TextBlock _slicesLoading;

    CheckBox BarSwitch(Panel into, string label, string tip, CheckBox mirrorOf)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 44, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Loc.T(tip) };
        var cb = new CheckBox { Style = Res<Style>("Switch"), VerticalAlignment = VerticalAlignment.Center, Focusable = true };
        System.Windows.Automation.AutomationProperties.SetName(cb, Loc.T(label));
        sp.Children.Add(cb);
        sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        // The switch here and the one in All games are the same setting: this one sets that one and saves through it.
        void Flip(bool on)
        {
            mirrorOf.IsChecked = on;
            Session_Click(mirrorOf, null);
            SyncBar();
        }
        cb.Click += (_, _) => Flip(cb.IsChecked == true);
        sp.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not DependencyObject d || !IsInside(d, cb)) Flip(cb.IsChecked != true); };
        into.Children.Add(sp);
        return cb;
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }

    Button BarLink(Panel into, string text, Action click)
    {
        var b = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T(text), Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = B("TextDimBrush") };
        b.Click += (_, _) => click();
        into.Children.Add(b);
        return b;
    }

    void SyncBar()
    {
        if (_barGameMode == null) return;
        _barGameMode.IsChecked = Session.GameMode;
        _barBoost.IsChecked = Session.Boost;
        _barOverlay.IsChecked = Session.Overlay;
        _barOverlayOptions.Visibility = Session.Overlay ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Page edges and sizes from the window (the page is full-bleed: the panels reach the window's edges).</summary>
    void Fit()
    {
        double l = MainWindow.PadLeft, r = MainWindow.PadRight, wide = Math.Min(WinW * 0.62, 1180);
        _bar.Margin = new Thickness(l, 0, r, 0);
        LibraryPanel.Margin = new Thickness(l, 6, r, 40);
        PlanPanel.Margin = new Thickness(l, 24, r, 40);
        DetailBar.Margin = new Thickness(l, 8, r, 0);
        if (_detailHero != null) _detailHero.MinHeight = Math.Max(WinH - 64, 536);
        if (_detailWords != null) { _detailWords.Margin = new Thickness(l, 96, 24, 40); _detailWords.MaxWidth = wide; }
        foreach (var t in _titles) t.FontSize = TitleSize;
        foreach (FrameworkElement b in _bigs) { b.Margin = new Thickness(b.Tag is true ? l : 56, 0, 24, 44); b.MaxWidth = wide; }
        // A cover poster only where the open panel has room for it beside the words.
        int n = _slices?.Children.Count ?? 0;
        double open = n == 0 ? 0 : WinW * 4.6 / (4.6 + 0.6 + Math.Max(0, n - 2));
        foreach (var p in _parts) if (p.Poster != null) p.Poster.Visibility = open - l - wide - 56 >= 260 ? Visibility.Visible : Visibility.Collapsed;
    }
    readonly List<TextBlock> _titles = new();
    readonly List<FrameworkElement> _bigs = new();

    // ───────── The panels ─────────

    /// <summary>Your games for the panels: on this PC or played with Vanta in the last month, the one running or last played first.</summary>
    List<GameItem> SliceGames()
    {
        var sessions = TweakEngine.State.Report?.Sessions ?? new();
        DateTime Last(GameItem g) => sessions.Where(x => g.Game.IsNamed(x.Game)).Select(x => x.End).DefaultIfEmpty(DateTime.MinValue).Max();
        var list = _games.Where(g => !g.Game.IsAddTile && g.Game.Id != "other"
                && (g.Installed || g.Running || g.Game.IsCustom || Last(g) >= DateTime.Now.AddDays(-30)))
            .OrderByDescending(g => g.Running).ThenByDescending(Last).ThenBy(g => g.Name).ToList();
        if (list.Count == 0 && _games.FirstOrDefault(g => g.Game.Id == "other") is GameItem other) list.Add(other);
        return list.Take(5).ToList();
    }

    void ShowSlices()
    {
        _slicesLoading.Visibility = Visibility.Collapsed;
        _slices.Children.Clear();
        _titles.RemoveAll(t => t.Tag as string != "detail");
        _bigs.Clear();
        var games = SliceGames();
        if (_picked == null || games.All(g => g.Game.Id != _picked)) _picked = games.FirstOrDefault()?.Game.Id;
        for (int i = 0; i < games.Count; i++) _slices.Children.Add(Slice(games[i], i == 0));
        _slices.Children.Add(AllGamesSlice(_games.Count(g => !games.Contains(g) && !g.Game.IsAddTile)));
        SyncBar();
        Fit();
    }

    sealed class SliceParts
    {
        public GameItem Game;
        public Border Fill, Dim, Poster;
        public FrameworkElement Mini, Big;
        public TextBlock MiniCount;
        public List<PlanStep> Steps;
    }
    readonly List<SliceParts> _parts = new();

    FrameworkElement Slice(GameItem g, bool first)
    {
        var p = new SliceParts { Game = g, Steps = LatencyPlan.Build(g.Game, _hw, _monitor) };
        var root = new Grid { ClipToBounds = true, Cursor = Cursors.Hand, Background = B("Surface2Brush") };
        System.Windows.Automation.AutomationProperties.SetName(root, g.Name);

        // Art: the game's wide art fills the panel; a tall cover fills it while narrow and stands as a sharp poster
        // when the panel is open (a cover stretched across a wide panel would be blurry).
        ImageSource wide = null, cover = null;
        try { wide = GameArt.Hero(g.Game) ?? GameArt.HeroByName(g.Name); } catch { }
        try { cover = GameArt.Bundled(g.Name, 640) ?? g.CoverImage; } catch { }
        p.Fill = new Border { IsHitTestVisible = false };
        var fillArt = wide ?? cover;
        if (fillArt != null) p.Fill.Background = new ImageBrush(fillArt) { Stretch = Stretch.UniformToFill, AlignmentX = wide != null ? AlignmentX.Center : AlignmentX.Center };
        else p.Fill.Background = g.Tint;
        root.Children.Add(p.Fill);
        if (wide == null && cover != null)
        {
            p.Poster = new Border { Width = 240, Height = 360, CornerRadius = new CornerRadius(16), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 96, 56, 0),
                Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill }, BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Opacity = 0, IsHitTestVisible = false };
        }
        p.Dim = new Border { Background = new SolidColorBrush(Color.FromRgb(5, 5, 9)), Opacity = 0.45, IsHitTestVisible = false };
        root.Children.Add(p.Dim);
        root.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xF0, 5, 5, 9), 0), new(Color.FromArgb(0x73, 5, 5, 9), 0.45), new(Color.FromArgb(0, 5, 5, 9), 0.72) }, 270),
        });

        if (p.Poster != null) root.Children.Add(p.Poster);   // over the shading: the cover stays sharp and bright

        // Closed: the name and how far its checklist is.
        var mini = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(first ? MainWindow.PadLeft : 26, 0, 12, 34), IsHitTestVisible = false };
        mini.Children.Add(new TextBlock { Text = g.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        p.MiniCount = new TextBlock { FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 6, 0, 0) };
        mini.Children.Add(p.MiniCount);
        p.Mini = mini;
        root.Children.Add(mini);
        _parts.RemoveAll(x => x.Game == g);
        _parts.Add(p);

        bool on = g.Game.Id == _picked;
        p.Big = BigContent(p, first);
        root.Children.Add(p.Big);
        SetOpen(p, on, false);
        SlicePanel.SetWeight(root, on ? 4.6 : 1);
        UpdateCounts(p);

        root.MouseEnter += (_, _) => { if (_picked != g.Game.Id) p.Dim.BeginAnimation(OpacityProperty, Motion.To(0.2, 200, Motion.Out)); };
        root.MouseLeave += (_, _) => { if (_picked != g.Game.Id) p.Dim.BeginAnimation(OpacityProperty, Motion.To(0.45, 200, Motion.Out)); };
        root.MouseLeftButtonUp += (_, e) => { if (_picked != g.Game.Id) { Pick(g.Game.Id); e.Handled = true; } };
        // Keyboard: the panels take focus; Enter or Space opens the one with focus.
        root.Focusable = true;
        root.FocusVisualStyle = null;
        root.KeyDown += (_, e) => { if ((e.Key == Key.Enter || e.Key == Key.Space) && _picked != g.Game.Id) { Pick(g.Game.Id); e.Handled = true; } };
        return root;
    }

    /// <summary>Opens a panel: it grows (about 700 ms), the one that was open shrinks, and the words cross over.</summary>
    void Pick(string id)
    {
        _picked = id;
        foreach (UIElement c in _slices.Children)
        {
            var part = _parts.FirstOrDefault(x => ReferenceEquals(x.Mini.Parent, c));
            bool on = part != null && part.Game.Game.Id == id;
            double w = part == null ? 0.6 : on ? 4.6 : 1;
            if (Motion.Enabled && !MainWindow.Resting) c.BeginAnimation(SlicePanel.WeightProperty, Motion.To(w, 700, new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
            else { c.BeginAnimation(SlicePanel.WeightProperty, null); SlicePanel.SetWeight(c, w); }
            if (part != null) SetOpen(part, on, true);
        }
    }

    static void SetOpen(SliceParts p, bool on, bool animate)
    {
        void To(UIElement e, double v, int ms, int delay = 0)
        {
            if (e == null) return;
            if (animate && Motion.Enabled) e.BeginAnimation(OpacityProperty, Motion.To(v, ms, Motion.Out, delay));
            else { e.BeginAnimation(OpacityProperty, null); e.Opacity = v; }
        }
        To(p.Dim, on ? 0 : 0.45, 600);
        To(p.Mini, on ? 0 : 1, 300);
        To(p.Big, on ? 1 : 0, on ? 500 : 250, on ? 250 : 0);
        To(p.Poster, on ? 1 : 0, 500, on ? 250 : 0);
        // A tall cover fills the panel only while it's narrow.
        if (p.Poster != null) To(p.Fill, on ? 0.35 : 1, 600);
        p.Big.IsHitTestVisible = on;
        p.Mini.Visibility = Visibility.Visible;
        if (p.Big is Panel big) foreach (UIElement c in big.Children) c.IsEnabled = on;
    }

    /// <summary>The open panel's words: how far the checklist is, the name huge, its first checks, Finish setup and Play.</summary>
    FrameworkElement BigContent(SliceParts p, bool first)
    {
        var g = p.Game;
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Tag = first, MaxWidth = Math.Min(WinW * 0.62, 1180) };
        _bigs.Add(sp);
        var lead = new TextBlock { FontSize = 20, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 4) };
        sp.Children.Add(lead);
        var title = new TextBlock { Text = g.Name, FontFamily = Res<FontFamily>("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, FontSize = TitleSize, Margin = new Thickness(-4, 0, 0, 0) };
        _titles.Add(title);
        sp.Children.Add(new Viewbox { Child = title, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform });

        // The first six checks, three across. Ticking one here is the same as in the game's checklist.
        var checks = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        foreach (var step in p.Steps.Take(6))
            checks.Children.Add(Check(step, () =>
            {
                LatencyPlan.SaveTicks(p.Game.Game.Id, p.Steps);
                if (_refresh.TryGetValue(p, out var r)) r();
                if (p.Steps.All(x => x.Done)) MainWindow.Instance.Toast(Loc.F("Checklist done for {0}. Check the delay again to see the difference.", p.Game.Name));
            }));
        sp.Children.Add(checks);
        if (p.Steps.Count > 6)
            sp.Children.Add(new TextBlock { Text = Loc.F("{0} more in the checklist", p.Steps.Count - 6), FontSize = 14, Foreground = B("TextDimBrush"), Margin = new Thickness(6, 4, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 28, 0, 0) };
        sp.Children.Add(buttons);
        p.Big = sp;
        void Refresh()
        {
            int done = p.Steps.Count(s => s.Done), total = p.Steps.Count;
            lead.Text = g.Running ? Loc.T("Running now") + (total > 0 ? " · " + Loc.F("{0} of {1} steps done", done, total) : "")
                : g.Game.Id == "other" ? Loc.T("General steps that work in most games")
                : total == 0 ? g.StatusText
                : done >= total ? Loc.T("Fully tuned for this PC") : Loc.F("{0} of {1} steps done for this PC", done, total);
            buttons.Children.Clear();
            int? steam = null;
            try { steam = GameArt.SteamAppId(g.Name); } catch { }
            bool complete = total > 0 && done >= total;
            var main = new Button { Style = Res<Style>("CtaButton"), Content = complete && steam != null && !g.Running ? Loc.T("Play") : complete ? Loc.T("Open checklist") : Loc.T("Finish setup") };
            main.Click += (_, _) => { if (complete && steam != null && !g.Running) Play(steam.Value); else OpenDetail(g); };
            buttons.Children.Add(main);
            if (!complete && steam != null && !g.Running)
            {
                var play = new Button { Style = Res<Style>("CtaGlassButton"), Content = Loc.T("Play"), Margin = new Thickness(12, 0, 0, 0) };
                play.Click += (_, _) => Play(steam.Value);
                buttons.Children.Add(play);
            }
            else if (complete && steam != null && !g.Running)
            {
                var open = new Button { Style = Res<Style>("CtaGlassButton"), Content = Loc.T("Open checklist"), Margin = new Thickness(12, 0, 0, 0) };
                open.Click += (_, _) => OpenDetail(g);
                buttons.Children.Add(open);
            }
            if (GamePages.TryGetValue(g.Game.Id, out var page))
            {
                var open = new Button { Style = Res<Style>("CtaGlassButton"), Content = Loc.F("{0} page", g.Name), Margin = new Thickness(12, 0, 0, 0) };
                open.Click += (_, _) => MainWindow.Instance.Navigate(page);
                buttons.Children.Add(open);
            }
            UpdateCounts(p);
        }
        _refresh[p] = Refresh;
        Refresh();
        return sp;
    }
    readonly Dictionary<SliceParts, Action> _refresh = new();

    void UpdateCounts(SliceParts p)
    {
        int done = p.Steps.Count(s => s.Done), total = p.Steps.Count;
        p.MiniCount.Text = p.Game.Running ? Loc.T("Running now") : total == 0 ? p.Game.StatusText : Loc.F("{0} of {1} ready", done, total);
        p.Game.Done = done; p.Game.Total = total;
    }

    /// <summary>One check: a filled circle with a tick when done, an empty one when not. Click to tick (steps Vanta confirmed itself can't be unticked).</summary>
    FrameworkElement Check(PlanStep step, Action toggled)
    {
        var b = new Button { Style = Res<Style>("BareButton"), Width = 372, Margin = new Thickness(0, 0, 16, 10), VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Left,
            ToolTip = string.IsNullOrWhiteSpace(step.Detail) ? step.Title : step.Title + "\n" + step.Detail };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var mark = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 0) };
        var circle = new Ellipse { StrokeThickness = 2 };
        var tick = new Path { Data = Geometry.Parse("M7 12.5 L10.5 16 L17 8.5"), Stroke = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x12)), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        mark.Children.Add(circle);
        mark.Children.Add(tick);
        row.Children.Add(mark);
        row.Children.Add(new TextBlock { Text = step.Title, FontSize = 16, Foreground = Brushes.White, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = 44, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 });
        b.Content = row;
        System.Windows.Automation.AutomationProperties.SetName(b, step.Title);
        void Show()
        {
            circle.Fill = step.Done ? Brushes.White : Brushes.Transparent;
            circle.Stroke = new SolidColorBrush(step.Done ? Colors.White : Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
            tick.Visibility = step.Done ? Visibility.Visible : Visibility.Collapsed;
        }
        Show();
        if (!step.CanTick) { b.Cursor = Cursors.Arrow; b.ToolTip = Loc.T("Vanta checked this on your PC.") + "\n" + b.ToolTip; }
        b.Click += (_, _) =>
        {
            if (!step.CanTick) return;
            step.Done = !step.Done;
            Show();
            toggled();
        };
        // The same step can be ticked in the list further down: follow it.
        step.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PlanStep.Done)) Show(); };
        return b;
    }

    /// <summary>The narrow last panel: everything else on the Games tab (all games, add a game, more games, suggestions).</summary>
    FrameworkElement AllGamesSlice(int more)
    {
        var root = new Grid { Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0F, 0x15)), Focusable = true, FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(root, Loc.T("All games"));
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 12, 34), IsHitTestVisible = false };
        sp.Children.Add(new Path { Data = Geometry.Parse("M12 5 V19 M5 12 H19"), Stroke = Brushes.White, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 24, Height = 24, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) });
        sp.Children.Add(new TextBlock { Text = Loc.T("All games"), FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = Loc.T("Add a game, more games and ideas"), FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        root.Children.Add(sp);
        var hover = new Border { Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)), Opacity = 0, IsHitTestVisible = false };
        root.Children.Insert(0, hover);
        root.MouseEnter += (_, _) => hover.BeginAnimation(OpacityProperty, Motion.To(1, 150, Motion.Out));
        root.MouseLeave += (_, _) => hover.BeginAnimation(OpacityProperty, Motion.To(0, 150, Motion.Out));
        root.MouseLeftButtonUp += (_, _) => ShowLibrary(YourGamesAnchor);
        root.KeyDown += (_, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { ShowLibrary(YourGamesAnchor); e.Handled = true; } };
        root.ToolTip = Loc.F("{0} more games with checklists, adding your own, and Find something new", more);
        SlicePanel.SetWeight(root, 0.6);
        return root;
    }

    static void Play(int steamId)
    {
        try { Process.Start(new ProcessStartInfo($"steam://rungameid/{steamId}") { UseShellExecute = true }); }
        catch { MainWindow.Instance.Toast(Loc.T("Steam didn't open."), ToastKind.Warning); }
    }

    // ───────── Views ─────────

    /// <summary>All games and tools, scrolled to the part asked for.</summary>
    void ShowLibrary(FrameworkElement at)
    {
        _slicesView.Visibility = Visibility.Collapsed;
        DetailView.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        ShowSession();
        Anim.Play(LibraryView);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { LibraryView.ScrollToVerticalOffset(Math.Max(0, at.TransformToAncestor(LibraryPanel).Transform(new Point(0, 0)).Y - 8)); } catch { }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ShowPanels()
    {
        LibraryView.Visibility = Visibility.Collapsed;
        DetailView.Visibility = Visibility.Collapsed;
        _slicesView.Visibility = Visibility.Visible;
        ShowSlices();
    }

    void LibraryBack_Click(object sender, RoutedEventArgs e) => ShowPanels();

    void OpenDetail(GameItem g)
    {
        _detailFromLibrary = LibraryView.Visibility == Visibility.Visible;
        Open(g);
    }

    // ───────── The single game page: the panel, opened to the whole window ─────────

    Grid _detailHero;
    TextBlock _detailLead;

    /// <summary>
    /// The top of the single game page: the game's art over the whole window, how far its checklist is, its name huge,
    /// when you last played and how it ran, every check of its checklist (tick them right there), and its buttons.
    /// The steps in detail (with their how-to and fix buttons), the pro settings and the delay check follow below.
    /// </summary>
    void BuildDetailHero(GameItem g, IList<Core.Reports.PlaySession> sessions, string kicker, List<(string Text, Action Click)> extra)
    {
        _detailHero = DetailHero;
        DetailHero.Children.Clear();
        _titles.RemoveAll(t => t.Tag as string == "detail");
        ImageSource wide = null, cover = null;
        try { wide = GameArt.Hero(g.Game) ?? GameArt.HeroByName(g.Name); } catch { }
        try { cover = GameArt.Bundled(g.Name, 640) ?? g.CoverImage; } catch { }
        if (wide != null) DetailHero.Children.Add(new Border { Background = new ImageBrush(wide) { Stretch = Stretch.UniformToFill }, IsHitTestVisible = false });
        else if (cover != null) DetailHero.Children.Add(new Border { Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill }, Opacity = 0.3, IsHitTestVisible = false });
        var bg = (Color)FindResource("BgColor");
        DetailHero.Children.Add(new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xFF, bg.R, bg.G, bg.B), 0), new(Color.FromArgb(0x9A, bg.R, bg.G, bg.B), 0.5), new(Color.FromArgb(0x20, bg.R, bg.G, bg.B), 1) }, 270),
        });
        if (wide == null && cover != null)
            DetailHero.Children.Add(new Border { Width = 240, Height = 360, CornerRadius = new CornerRadius(16), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 96, MainWindow.PadRight, 0), Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill },
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), IsHitTestVisible = false });

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = Math.Min(WinW * 0.62, 1180), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(MainWindow.PadLeft, 0, 24, 40), Tag = true };
        _detailWords = words;
        _detailLead = new TextBlock { FontSize = 20, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap };
        words.Children.Add(_detailLead);
        var title = new TextBlock { Text = g.Name, FontFamily = Res<FontFamily>("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, FontSize = TitleSize, Margin = new Thickness(-4, 0, 0, 0), Tag = "detail" };
        _titles.Add(title);
        words.Children.Add(new Viewbox { Child = title, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });

        // When you played and how it ran, in one plain line (no boxes).
        var last = sessions.FirstOrDefault();
        var week = sessions.Where(x => x.Start >= DateTime.Now.AddDays(-7)).Sum(x => x.Minutes);
        var meta = new List<string> { kicker };
        meta.Add(last == null ? Loc.T("Play it with Vanta running and how it ran shows up here: frame rate, 1% lows and hitches.")
            : Loc.F("Last played {0}, for {1}", GameBanner.Ago(last.End), GameBanner.Duration(last.Minutes)) + (week >= 30 ? " · " + Loc.F("{0} this week", GameBanner.Duration(week)) : ""));
        words.Children.Add(new TextBlock { Text = string.Join(" · ", meta.Where(x => !string.IsNullOrEmpty(x))), FontSize = 15, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (last is { HasFps: true })
        {
            var stats = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            void Stat(string value, string label)
            {
                var t = new TextBlock { FontSize = 15, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Inlines.Add(new System.Windows.Documents.Run(value) { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
                t.Inlines.Add(new System.Windows.Documents.Run(" " + label));
                stats.Children.Add(t);
            }
            Stat($"{last.AvgFps:0}", Loc.T("average FPS"));
            Stat($"{last.Low1:0}", Loc.T("1% low"));
            var (word, brush) = GameBanner.Feel(last);
            var feel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("how it felt") };
            feel.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = B(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 0) });
            feel.Children.Add(new TextBlock { Text = Loc.T(word), FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            stats.Children.Add(feel);
            // Average FPS over your last games with this one, as a small line.
            var trend = sessions.Where(x => x.HasFps).Take(10).Reverse().Select(x => x.AvgFps).ToList();
            if (trend.Count >= 3)
            {
                double lo = trend.Min(), hi = Math.Max(trend.Max(), lo + 1);
                var line = new Polyline { Stroke = B("AccentBrush"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Width = 96, Height = 24, Stretch = Stretch.Fill, VerticalAlignment = VerticalAlignment.Center };
                for (int i = 0; i < trend.Count; i++) line.Points.Add(new Point(i, 1 - (trend[i] - lo) / (hi - lo)));
                var t = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(line);
                t.Children.Add(new TextBlock { Text = Loc.F("your last {0} games", trend.Count), FontSize = 15, Foreground = B("TextDimBrush"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                stats.Children.Add(t);
            }
            words.Children.Add(stats);
        }

        // Every check, three across. Ticking here is ticking the step in the list below.
        var checks = new WrapPanel { Margin = new Thickness(0, 22, 0, 0) };
        foreach (var step in _steps) checks.Children.Add(Check(step, () => Step_Click(null, null)));
        words.Children.Add(checks);

        var buttons = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        int? steam = null;
        try { steam = GameArt.SteamAppId(g.Name); } catch { }
        bool first = true;
        void Add(string text, Action click)
        {
            var b = new Button { Style = Res<Style>(first ? "CtaButton" : "CtaGlassButton"), Content = text, Margin = new Thickness(0, 0, 12, 8) };
            b.Click += (_, _) => click();
            buttons.Children.Add(b);
            first = false;
        }
        if (steam != null && !g.Running) { var id = steam.Value; Add(Loc.T("Play"), () => Play(id)); }
        foreach (var (text, click) in extra) Add(text, click);
        Add(Loc.T("How to do each step"), () => DetailScroll.ScrollToVerticalOffset(DetailHero.ActualHeight - 16));
        words.Children.Add(buttons);
        DetailHero.Children.Add(words);
        Fit();
        UpdateDetailLead();
    }
    FrameworkElement _detailWords;

    void UpdateDetailLead()
    {
        if (_detailLead == null || _current == null) return;
        int done = _steps.Count(s => s.Done), total = _steps.Count;
        _detailLead.Text = _current.Running ? Loc.T("Running now")
            : _current.Game.Id == "other" ? Loc.T("General steps that work in most games")
            : total == 0 ? _current.StatusText
            : done >= total ? Loc.T("Fully tuned for this PC") : Loc.F("{0} of {1} steps done for this PC", done, total);
    }
}

/// <summary>Children side by side, each as wide as its share of the weights (animatable), with a small gap.</summary>
public sealed class SlicePanel : Panel
{
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached("Weight", typeof(double), typeof(SlicePanel),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsParentArrange | FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static double GetWeight(UIElement e) => (double)e.GetValue(WeightProperty);
    // SetCurrentValue, not SetValue: same for a panel's weight, and keeps the registry safety test's pattern for real registry writes.
    public static void SetWeight(UIElement e, double v) => e.SetCurrentValue(WeightProperty, v);
    public double Gap { get; set; } = 3;

    IEnumerable<(UIElement el, double w)> Widths(double total)
    {
        var kids = InternalChildren.Cast<UIElement>().ToList();
        double sum = kids.Sum(GetWeight), room = Math.Max(0, total - Gap * Math.Max(0, kids.Count - 1));
        foreach (var k in kids) yield return (k, sum <= 0 ? 0 : room * GetWeight(k) / sum);
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 1600 : available.Width, h = double.IsInfinity(available.Height) ? 900 : available.Height;
        foreach (var (el, cw) in Widths(w)) el.Measure(new Size(cw, h));
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        foreach (var (el, cw) in Widths(final.Width)) { el.Arrange(new Rect(x, 0, cw, final.Height)); x += cw + Gap; }
        return final;
    }
}
