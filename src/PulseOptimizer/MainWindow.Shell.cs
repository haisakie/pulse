using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulse.Ui;

namespace Pulse;

/// <summary>
/// The window's navigation: a floating dock with the six sections (Home, Games, Clips, Performance, Gear, Safety) and
/// search; a light pill slides to the open section. Sections with several pages show them on a row under the dock,
/// with a red underline under the open page. Ctrl+K searches every page.
/// The page list is the NavPanel in MainWindow.xaml; each section header there starts a section.
/// </summary>
public partial class MainWindow
{
    sealed record Section(string Name, List<RadioButton> Pages);

    readonly List<Section> _sections = new();
    readonly Dictionary<RadioButton, Section> _sectionOf = new();
    readonly Dictionary<Section, RadioButton> _sectionTab = new();
    readonly Dictionary<Section, string> _lastInSection = new();
    Section _shownSection;

    static string SectionName(string header) => header.Trim().ToUpperInvariant() switch
    {
        "HOME" => "Home",
        "GAMES" => "Games",
        "CLIPS" => "Clips",
        "PLAY" => "Play",
        "PERFORMANCE" => "Performance",
        "GEAR" => "Gear",
        "SAFETY" => "Safety",
        _ => header,
    };

    /// <summary>Builds the section tabs from the page list (called once, after InitializeComponent).</summary>
    void BuildSections()
    {
        Section cur = null;
        foreach (var child in NavPanel.Children.OfType<FrameworkElement>())
        {
            if (child is TextBlock header)
            {
                header.Visibility = Visibility.Collapsed;
                cur = new Section(SectionName(header.Text), new());
                _sections.Add(cur);
            }
            else if (child is RadioButton rb && cur != null)
            {
                cur.Pages.Add(rb);
                _sectionOf[rb] = cur;
            }
        }
        foreach (var sec in _sections)
        {
            var tab = new RadioButton { Style = (Style)FindResource("DockTab"), Content = Loc.T(sec.Name), GroupName = "Sections" };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            var s = sec;
            tab.Checked += (_, _) =>
            {
                if (_suppressNav) return;
                // Back to the page you last had open in that section (its first page the first time).
                var key = _lastInSection.TryGetValue(s, out var k) ? k : (string)s.Pages[0].Tag;
                Navigate(key);
            };
            tab.MouseEnter += (_, _) => { HoverDock(tab); if (s.Pages.Count > 1) OpenFlyoutSoon(s, tab); else CloseFlyoutSoon(0); };
            tab.MouseLeave += (_, _) => CloseFlyoutSoon(160);
            tab.PreviewMouseLeftButtonDown += (_, _) => CloseFlyoutSoon(0);
            _sectionTab[sec] = tab;
            SectionTabs.Children.Add(tab);
        }
        ShowSection(_sections.FirstOrDefault());
        PreviewKeyDown += OnShellKey;
        SectionTabs.MouseLeave += (_, _) => DockHover.BeginAnimation(OpacityProperty, Motion.To(0, 220, Motion.Out));
        // The back button on a mouse goes to the page before.
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; GoBack(); } };
    }

    void ShowSection(Section sec)
    {
        if (sec == null || sec == _shownSection) return;
        _shownSection = sec;
        foreach (var (rb, s) in _sectionOf) rb.Visibility = s == sec ? Visibility.Visible : Visibility.Collapsed;
        if (_sectionTab.TryGetValue(sec, out var tab) && tab.IsChecked != true) { _suppressNav = true; tab.IsChecked = true; _suppressNav = false; }
        // One-page sections (Home, Clips) have no row of pages: the content moves up.
        bool many = sec.Pages.Count > 1;
        // The row keeps its height even when a section has one page, so pages never jump up or down by its height
        // when you switch sections (that jump made switching look choppy).
        SubNavRow.Visibility = many ? Visibility.Visible : Visibility.Hidden;
        SubNavHeight.Height = new GridLength(50);
        NavScroll.ScrollToHorizontalOffset(0);
        MoveDockHighlight(tab);
        if (many)
        {
            int i = 0;
            foreach (var rb in sec.Pages)
            {
                var t = new TranslateTransform();
                rb.RenderTransform = t;
                rb.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 300, Motion.Out, i * 28));
                t.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(-8, 0, 520, Motion.Glide, i * 28));
                i++;
            }
        }
    }

    /// <summary>Opens the open page's section and slides the red underline under it.</summary>
    void MarkPage(RadioButton rb)
    {
        if (rb == null) return;
        if (_sectionOf.TryGetValue(rb, out var sec))
        {
            ShowSection(sec);
            _lastInSection[sec] = (string)rb.Tag;
        }
        NavPanel.UpdateLayout();
        var x = rb.TranslatePoint(new Point(0, 0), NavPanel).X;
        double w = Math.Max(16, rb.ActualWidth - 24);
        if (rb.Visibility != Visibility.Visible || SubNavRow.Visibility != Visibility.Visible) return;
        NavHighlightT.BeginAnimation(TranslateTransform.XProperty, Motion.To(x + 12, 560, Motion.Snap));
        NavHighlight.BeginAnimation(WidthProperty, Motion.To(w, 560, Motion.Snap));
        rb.BringIntoView();
    }

    /// <summary>Slides the light pill in the dock behind the open section.</summary>
    void MoveDockHighlight(RadioButton tab)
    {
        if (tab == null) return;
        Dock.UpdateLayout();
        // Before the window is laid out the tab has no size yet: try again once it has.
        if (tab.ActualWidth == 0) { Dispatcher.BeginInvoke(() => MoveDockHighlight(tab), System.Windows.Threading.DispatcherPriority.Loaded); return; }
        var x = tab.TranslatePoint(new Point(0, 0), SectionTabs).X;
        DockHighlight.Height = tab.ActualHeight;
        if (DockHighlight.Width == 0 || double.IsNaN(DockHighlight.Width))
        {
            DockHighlight.Width = tab.ActualWidth;
            DockHighlightT.X = x;
            return;
        }
        DockHighlightT.BeginAnimation(TranslateTransform.XProperty, Motion.To(x, 600, Motion.Snap));
        DockHighlight.BeginAnimation(WidthProperty, Motion.To(tab.ActualWidth, 600, Motion.Snap));
    }

    /// <summary>A faint pill that follows the mouse along the dock.</summary>
    void HoverDock(RadioButton tab)
    {
        var x = tab.TranslatePoint(new Point(0, 0), SectionTabs).X;
        DockHover.Height = tab.ActualHeight;
        bool shown = DockHover.Opacity > 0.05;
        if (!shown) { DockHoverT.BeginAnimation(TranslateTransform.XProperty, null); DockHoverT.X = x; DockHover.BeginAnimation(WidthProperty, null); DockHover.Width = tab.ActualWidth; }
        else
        {
            DockHoverT.BeginAnimation(TranslateTransform.XProperty, Motion.To(x, 480, Motion.Snap));
            DockHover.BeginAnimation(WidthProperty, Motion.To(tab.ActualWidth, 480, Motion.Snap));
        }
        DockHover.BeginAnimation(OpacityProperty, Motion.To(tab.IsChecked == true ? 0 : 1, 180, Motion.Out));
    }

    // ───────── Flyouts: every page of a section, one hover away ─────────

    static readonly Dictionary<string, string> PageBlurb = new()
    {
        ["games"] = "Your library and per-game boosts",
        ["crosshair"] = "An overlay crosshair for any game",
        ["valorant"] = "Matches, stats and settings",
        ["brawlhalla"] = "Mods, stats and lobby tools",
        ["roblox"] = "FPS unlock and graphics fixes",
        ["deadlock"] = "Smoother frames, mods and combos",
        ["diagnose"] = "Find what's holding your PC back",
        ["tweaks"] = "Documented, undoable Windows settings",
        ["measure"] = "Test whether a change really helps",
        ["speed"] = "Ping, jitter and download speed",
        ["report"] = "How your games ran this week",
        ["gpu"] = "Graphics card settings that matter",
        ["cleanup"] = "Remove apps and clutter you don't use",
        ["startup"] = "What opens when Windows starts",
        ["fresh"] = "Keep the PC as fast as after setup",
        ["macros"] = "Keys and buttons that do more",
        ["reaction"] = "Train your reaction and peeks",
        ["aim"] = "Track your KovaaK's and Aim Lab progress",
        ["mouse"] = "DPI, polling rate and feel",
        ["guide"] = "What your hardware can run",
        ["security"] = "Malware scan and startup check",
        ["safety"] = "Every change Vanta made, undoable",
        ["settings"] = "Language, updates and how Vanta opens",
    };

    System.Windows.Controls.Primitives.Popup _fly;
    Section _flySection;
    System.Windows.Threading.DispatcherTimer _flyOpen, _flyClose;

    void OpenFlyoutSoon(Section sec, RadioButton tab)
    {
        _flyClose?.Stop();
        if (_fly is { IsOpen: true } && _flySection == sec) return;
        _flyOpen?.Stop();
        // Straight away if another flyout is already open (sliding along the dock), after a beat otherwise.
        _flyOpen = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_fly is { IsOpen: true } ? 0 : 220) };
        _flyOpen.Tick += (_, _) => { _flyOpen.Stop(); if (tab.IsMouseOver) OpenFlyout(sec, tab); };
        _flyOpen.Start();
    }

    void CloseFlyoutSoon(int ms)
    {
        _flyOpen?.Stop();
        _flyClose?.Stop();
        if (_fly is not { IsOpen: true }) return;
        _flyClose = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        _flyClose.Tick += (_, _) =>
        {
            _flyClose.Stop();
            if (ms > 0 && (_fly.Child?.IsMouseOver == true || _sectionTab.Values.Any(t => t.IsMouseOver && _flySection != null && _sectionTab[_flySection] == t))) return;
            var card = (FrameworkElement)_fly.Child;
            var fade = Motion.To(0, 140, Motion.Out);
            var popup = _fly;
            fade.Completed += (_, _) => { if (card.Opacity < 0.05) popup.IsOpen = false; };
            card.BeginAnimation(OpacityProperty, fade);
            _flySection = null;
        };
        _flyClose.Start();
    }

    void OpenFlyout(Section sec, RadioButton tab)
    {
        _fly ??= new System.Windows.Controls.Primitives.Popup
        {
            AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = true,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.None,
        };
        bool moving = _fly.IsOpen && _flySection != null;
        _flySection = sec;

        var list = new StackPanel();
        int i = 0;
        foreach (var rb in sec.Pages)
        {
            var row = FlyoutRow(rb);
            list.Children.Add(row);
            var t = new TranslateTransform();
            row.RenderTransform = t;
            row.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 260, Motion.Out, 40 + i * 22));
            t.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(-6, 0, 480, Motion.Glide, 40 + i * 22));
            i++;
        }
        var card = new Border
        {
            Width = 320, Padding = new Thickness(8), Margin = new Thickness(28, 6, 28, 36), CornerRadius = new CornerRadius(18),
            Background = (Brush)FindResource("FlyoutFill"), BorderBrush = (Brush)FindResource("EdgeBrush"), BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)FindResource("FloatShadow"), Child = list,
            RenderTransformOrigin = new Point(0.5, 0),
        };
        card.MouseLeave += (_, _) => CloseFlyoutSoon(160);
        card.MouseEnter += (_, _) => _flyClose?.Stop();
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        card.RenderTransform = new TransformGroup { Children = { scale, move } };

        _fly.Child = card;
        _fly.PlacementTarget = tab;
        _fly.HorizontalOffset = (tab.ActualWidth - 320) / 2 - 28;
        _fly.VerticalOffset = 6;
        _fly.IsOpen = true;

        card.BeginAnimation(OpacityProperty, Motion.FromTo(moving ? 0.6 : 0, 1, 200, Motion.Out));
        if (!moving)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.FromTo(0.94, 1, 520, Motion.Snap));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.FromTo(0.9, 1, 520, Motion.Snap));
            move.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(-10, 0, 520, Motion.Glide));
        }
    }

    FrameworkElement FlyoutRow(RadioButton rb)
    {
        var key = (string)rb.Tag;
        var icon = new System.Windows.Shapes.Path
        {
            Data = Pulse.Ui.Icon.GetPath(rb) ?? Geometry.Parse("M12 5 A7 7 0 1 1 11.99 5"), Stroke = (Brush)FindResource("TextBrush"), StrokeThickness = 1.9,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        };
        var iconBox = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = (Brush)FindResource("IconTileFill"),
            BorderBrush = (Brush)FindResource("EdgeBrush"), BorderThickness = new Thickness(1),
            Child = new Viewbox { Width = 18, Height = 18, Child = new Canvas { Width = 24, Height = 24, Children = { icon } } },
        };
        bool here = rb.IsChecked == true;
        var title = new TextBlock { Text = rb.Content as string, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush") };
        var blurb = new TextBlock
        {
            Text = PageBlurb.TryGetValue(key, out var b) ? Loc.T(b) : "", FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush"),
            Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { title, blurb } };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(text, 1);
        grid.Children.Add(iconBox);
        grid.Children.Add(text);
        if (here) { icon.Stroke = (Brush)FindResource("AccentBrush"); iconBox.Background = (Brush)FindResource("AccentSoftBrush"); }

        var hover = new Border { CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)), Opacity = 0 };
        var row = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent, Children = { hover, new Border { Padding = new Thickness(10, 9, 10, 9), Child = grid } } };
        var shift = new TranslateTransform();
        text.RenderTransform = shift;
        row.MouseEnter += (_, _) => { hover.BeginAnimation(OpacityProperty, Motion.To(1, 160, Motion.Out)); shift.BeginAnimation(TranslateTransform.XProperty, Motion.To(3, 380, Motion.Snap)); };
        row.MouseLeave += (_, _) => { hover.BeginAnimation(OpacityProperty, Motion.To(0, 220, Motion.Out)); shift.BeginAnimation(TranslateTransform.XProperty, Motion.To(0, 380, Motion.Snap)); };
        row.MouseLeftButtonUp += (_, _) => { CloseFlyoutSoon(0); Navigate(key); };
        return row;
    }

    // ───────── Search (Ctrl+K) ─────────

    Grid _search;

    void OnShellKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; OpenSearch(); }
        // Ctrl+1 … Ctrl+6 open the sections, Alt+Left goes back.
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D9 && _search == null)
        {
            int n = e.Key - Key.D1;
            if (n < _sections.Count) { e.Handled = true; _sectionTab[_sections[n]].IsChecked = true; }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey == Key.Left) { e.Handled = true; GoBack(); }
        else if (e.Key == Key.Escape && _search != null) { e.Handled = true; CloseSearch(); }
    }

    void SearchButton_Click(object sender, RoutedEventArgs e) => OpenSearch();

    /// <summary>Every page, with words people might search for that aren't in the page's name.</summary>
    static readonly Dictionary<string, string> SearchWords = new()
    {
        ["home"] = "start dashboard overview",
        ["games"] = "library fps overlay checklist optimize game mode",
        ["clips"] = "record replay video highlights medal",
        ["crosshair"] = "overlay aim reticle",
        ["valorant"] = "tracker rank stats store lineups val",
        ["diagnose"] = "checkup problems health scan fix",
        ["tweaks"] = "optimize settings registry boost",
        ["measure"] = "fps benchmark before after test",
        ["speed"] = "internet ping wifi network lag",
        ["report"] = "weekly summary history",
        ["gpu"] = "overclock undervolt graphics card nvidia amd",
        ["cleanup"] = "bloat apps uninstall space storage disk",
        ["startup"] = "boot sign in programs",
        ["fresh"] = "tune up maintenance clean",
        ["macros"] = "keys automation hotkeys",
        ["reaction"] = "trainer aim reflex",
        ["aim"] = "kovaaks aimlab aim lab voltaic benchmark playlist routine",
        ["mouse"] = "dpi sensitivity converter buttons polling",
        ["guide"] = "hardware upgrade build parts",
        ["security"] = "antivirus defender scan",
        ["safety"] = "undo restore backup revert admin",
        ["settings"] = "language startup windows options",
    };

    void OpenSearch()
    {
        if (_search != null) return;
        var items = NavPanel.Children.OfType<RadioButton>()
            .Select(rb => (Key: (string)rb.Tag, Name: rb.Content as string ?? "", Section: _sectionOf.TryGetValue(rb, out var s) ? Loc.T(s.Name) : ""))
            .ToList();
        _search = new Grid { Background = new SolidColorBrush(Color.FromArgb(0xA0, 0x05, 0x05, 0x07)) };
        Grid.SetRowSpan(_search, 3);
        _search.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _search) CloseSearch(); };
        var card = new Border
        {
            Width = 560, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 90, 0, 0), CornerRadius = new CornerRadius(14),
            Background = (Brush)FindResource("SurfaceBrush"), BorderBrush = (Brush)FindResource("BorderStrongBrush"), BorderThickness = new Thickness(1), Padding = new Thickness(10),
        };
        var sp = new StackPanel();
        var box = new TextBox { Style = (Style)FindResource("SearchBox"), Tag = Loc.T("Search pages and features…"), FontSize = 15 };
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        int sel = 0;
        List<(string Key, string Name, string Section)> shown = new();
        void Fill()
        {
            var q = box.Text.Trim();
            shown = items.Where(i => q.Length == 0 || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || i.Section.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                    || (SearchWords.TryGetValue(i.Key, out var w) && w.Contains(q, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(i => q.Length > 0 && i.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).Take(9).ToList();
            sel = Math.Clamp(sel, 0, Math.Max(0, shown.Count - 1));
            list.Children.Clear();
            if (shown.Count == 0)
                list.Children.Add(new TextBlock { Text = Loc.T("Nothing matches. Try another word."), Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(12, 10, 12, 10) });
            for (int i = 0; i < shown.Count; i++)
            {
                var it = shown[i];
                var row = new Grid();
                row.Children.Add(new TextBlock { Text = it.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = it.Section, FontSize = 12, Foreground = (Brush)FindResource("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
                var b = new Border
                {
                    Child = row, Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand,
                    Background = i == sel ? (Brush)FindResource("AccentSoftBrush") : Brushes.Transparent,
                    BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = i == sel ? (Brush)FindResource("AccentBrush") : Brushes.Transparent,
                };
                var key = it.Key;
                b.MouseLeftButtonUp += (_, _) => { CloseSearch(); Navigate(key); };
                list.Children.Add(b);
            }
        }
        box.TextChanged += (_, _) => { sel = 0; Fill(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down) { sel = Math.Min(sel + 1, shown.Count - 1); Fill(); e.Handled = true; }
            else if (e.Key == Key.Up) { sel = Math.Max(sel - 1, 0); Fill(); e.Handled = true; }
            else if (e.Key == Key.Enter && shown.Count > 0) { var k = shown[sel].Key; CloseSearch(); Navigate(k); e.Handled = true; }
            else if (e.Key == Key.Escape) { CloseSearch(); e.Handled = true; }
        };
        sp.Children.Add(box);
        sp.Children.Add(list);
        sp.Children.Add(new TextBlock { Text = Loc.T("↑ ↓ to move · Enter to open · Esc to close"), FontSize = 11, Foreground = (Brush)FindResource("TextFaintBrush"), Margin = new Thickness(12, 8, 0, 2) });
        card.Child = sp;
        _search.Children.Add(card);
        Root.Children.Insert(Root.Children.IndexOf(Overlay), _search);
        Fill();
        Dispatcher.BeginInvoke(() => box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    void CloseSearch()
    {
        if (_search == null) return;
        Root.Children.Remove(_search);
        _search = null;
    }
}
