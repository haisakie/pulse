using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulse.Ui;

namespace Pulse;

/// <summary>
/// The window's navigation: five sections across the top (Home, Games, Clips, PC, Gear) as plain text with a short
/// violet line under the open one, and a second row with every page of the open section (Debloat, Macros…), so nothing
/// is hidden. Settings sits behind the gear icon. Ctrl+K searches every page; Ctrl+1…5 jumps between sections.
/// The page list is the (hidden) NavPanel in MainWindow.xaml; each section header there starts a section.
/// </summary>
public partial class MainWindow
{
    sealed record Section(string Name, List<RadioButton> Pages);

    readonly List<Section> _sections = new();
    readonly Dictionary<RadioButton, Section> _sectionOf = new();
    readonly Dictionary<Section, RadioButton> _sectionTab = new();
    readonly Dictionary<Section, string> _lastInSection = new();
    readonly Dictionary<string, RadioButton> _subTab = new();
    Section _shownSection;

    static string SectionName(string header) => header.Trim().ToUpperInvariant() switch
    {
        "HOME" => "Home",
        "GAMES" => "Games",
        "CLIPS" => "Clips",
        "PC" => "PC",
        "GEAR" => "Gear",
        "SETTINGS" => "Settings",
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
                cur = new Section(SectionName(header.Text), new());
                header.Text = Loc.T(cur.Name).ToUpper(System.Globalization.CultureInfo.CurrentCulture);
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
            if (sec.Name == "Settings") continue;   // the gear icon opens it
            var tab = new RadioButton { Style = (Style)FindResource("SideTab"), Content = Loc.T(sec.Name), GroupName = "Sections" };
            // Each section shows the icon of its first page (Home, Games, Clips, Diagnose, Macros).
            if (sec.Pages.Count > 0) Ui.Icon.SetPath(tab, Ui.Icon.GetPath(sec.Pages[0]));
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            var s = sec;
            tab.Checked += (_, _) =>
            {
                if (_suppressNav) return;
                // Back to the page you last had open in that section (its first page the first time).
                var key = _lastInSection.TryGetValue(s, out var k) ? k : (string)s.Pages[0].Tag;
                Navigate(key);
            };
            _sectionTab[sec] = tab;
            SectionTabs.Children.Add(tab);
        }
        ShowSection(_sections.FirstOrDefault());
        PreviewKeyDown += OnShellKey;
        // The back button on a mouse goes to the page before.
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; GoBack(); } };
    }

    void Settings_Click(object sender, RoutedEventArgs e) => Navigate("settings");

    /// <summary>Shows the section's pages on the second row (hidden for one-page sections like Home and Clips).</summary>
    void ShowSection(Section sec)
    {
        if (sec == null || sec == _shownSection) return;
        int dir = _shownSection == null ? 0 : Math.Sign(_sections.IndexOf(sec) - _sections.IndexOf(_shownSection));
        // The old row of links slides away as a picture while the new one comes in from the same side as the page.
        var leaving = _shownSection is { Pages.Count: > 1 } ? Motion.Snapshot(SubNavRow, FxSub) : null;
        Motion.Leave(leaving, -dir * 18, 0);
        _shownSection = sec;
        foreach (var t in _sectionTab.Values) { _suppressNav = true; t.IsChecked = false; _suppressNav = false; }
        if (_sectionTab.TryGetValue(sec, out var tab)) { _suppressNav = true; tab.IsChecked = true; _suppressNav = false; Slide(TabLine, TabLineT, tab, SectionTabs); }
        else TabLine.BeginAnimation(OpacityProperty, Motion.To(0, 160, Motion.Out));

        SubTabs.Children.Clear();
        _subTab.Clear();
        SubLine.BeginAnimation(WidthProperty, null);
        SubLine.Width = 0;
        bool rows = sec.Pages.Count > 1;
        // One-page sections (Home, Clips) have no second row at all, so there's no empty band above the page.
        SubNavHeight.Height = rows ? GridLength.Auto : new GridLength(0);
        // The row keeps its height either way (Home and Clips just show it empty), so switching sections never
        // shifts the page up or down mid-transition.
        SubLine.BeginAnimation(OpacityProperty, rows ? Motion.FromTo(0, 1, 220, Motion.Out, 80) : null);
        SubLine.Opacity = rows ? 1 : 0;
        if (!rows) return;
        int i = 0;
        string lastGroup = null;
        foreach (var page in sec.Pages)
        {
            var key = (string)page.Tag;
            // PC's pages in five groups, each with a small label, so the row reads as Overview / Tune / Clean / Measure / Safety.
            if (PcGroups.TryGetValue(key, out var group) && group != lastGroup)
            {
                SubTabs.Children.Add(new TextBlock
                {
                    Text = Loc.T(group).ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(lastGroup == null ? 4 : 16, 0, 6, 6),
                });
                lastGroup = group;
            }
            var sub = new RadioButton { Style = (Style)FindResource("SubTab"), Content = page.Content, GroupName = "SubPages", Tag = key };
            sub.Checked += (_, _) => { if (!_suppressNav) Navigate(key); };
            _subTab[key] = sub;
            SubTabs.Children.Add(sub);
            // The row comes in quickly, left to right (opacity and a few pixels only: cheap for the graphics card).
            var shift = new TranslateTransform(dir == 0 ? 0 : dir * 18, dir == 0 ? 4 : 0);
            sub.RenderTransform = shift;
            sub.Opacity = 0;
            sub.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 220, Motion.Out, 60 + i * 10));
            var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            shift.BeginAnimation(dir == 0 ? TranslateTransform.YProperty : TranslateTransform.XProperty, Motion.To(0, 420, ease, i * 10));
            i++;
        }
    }

    static readonly Dictionary<string, string> PcGroups = new()
    {
        ["monitor"] = "Overview", ["diagnose"] = "Overview",
        ["tweaks"] = "Tune", ["lag"] = "Tune", ["gpu"] = "Tune", ["startup"] = "Tune",
        ["cleanup"] = "Clean", ["slate"] = "Clean", ["fresh"] = "Clean",
        ["measure"] = "Measure", ["speed"] = "Measure", ["report"] = "Measure",
        ["security"] = "Safety", ["safety"] = "Safety",
    };

    /// <summary>Marks the open page: its section's tab, and its link on the second row.</summary>
    void MarkPage(RadioButton rb)
    {
        if (rb == null) return;
        if (!_sectionOf.TryGetValue(rb, out var sec)) return;
        ShowSection(sec);
        var key = (string)rb.Tag;
        _lastInSection[sec] = key;
        var page = rb.Content as string ?? "";
        PageTitle.Text = string.Equals(Loc.T(sec.Name), page, StringComparison.CurrentCultureIgnoreCase) ? page : Loc.T(sec.Name) + "   ›   " + page;
        if (_subTab.TryGetValue(key, out var sub))
        {
            _suppressNav = true; sub.IsChecked = true; _suppressNav = false;
            Slide(SubLine, SubLineT, sub, SubTabs);
            sub.BringIntoView();
        }
    }

    /// <summary>
    /// Moves a marker line under an item: it slides and resizes with a short spring, so switching feels quick and
    /// connected. Only a transform and a width change: no layout of the page underneath.
    /// </summary>
    void Slide(Border line, TranslateTransform t, FrameworkElement target, FrameworkElement within)
    {
        if (target.ActualWidth == 0) { Dispatcher.BeginInvoke(() => { if (target.ActualWidth > 0) Slide(line, t, target, within); }, System.Windows.Threading.DispatcherPriority.Loaded); return; }
        var label = target is ContentControl cc && cc.Template?.FindName("Label", cc) is FrameworkElement l ? l : target;
        var x = label.TranslatePoint(new Point(0, 0), within).X;
        var w = label.ActualWidth;
        line.BeginAnimation(OpacityProperty, Motion.To(1, 160, Motion.Out));
        if (line.Width == 0 || double.IsNaN(line.Width))
        {
            t.BeginAnimation(TranslateTransform.XProperty, null);
            line.BeginAnimation(WidthProperty, null);
            t.X = x; line.Width = w;
            return;
        }
        t.BeginAnimation(TranslateTransform.XProperty, Motion.To(x, 420, Motion.Snap));
        line.BeginAnimation(WidthProperty, Motion.To(w, 420, Motion.Snap));
    }

    static readonly Dictionary<string, string> PageBlurb = new()
    {
        ["games"] = "Your library and per-game boosts",
        ["crosshair"] = "An overlay crosshair for any game",
        ["roblox"] = "FPS unlock and graphics fixes",
        ["valorant"] = "Tracker and store",
        ["diagnose"] = "Find what's holding your PC back",
        ["tweaks"] = "Documented, undoable Windows settings",
        ["measure"] = "Test whether a change really helps",
        ["speed"] = "Ping, jitter and download speed",
        ["report"] = "How your games ran this week",
        ["gpu"] = "Graphics card settings that matter",
        ["cleanup"] = "Remove apps and clutter you don't use",
        ["startup"] = "What opens when Windows starts",
        ["slate"] = "Keep only the apps you choose, remove the rest",
        ["lag"] = "Find and fix what adds input delay",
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
        ["valorant"] = "tracker rank stats store shop skins val",
        ["crosshair"] = "overlay aim reticle",
        ["diagnose"] = "checkup problems health scan fix",
        ["tweaks"] = "optimize settings registry boost",
        ["measure"] = "fps benchmark before after test",
        ["speed"] = "internet ping wifi network lag",
        ["report"] = "weekly summary history",
        ["gpu"] = "overclock undervolt graphics card nvidia amd",
        ["cleanup"] = "bloat apps uninstall space storage disk",
        ["startup"] = "boot sign in programs",
        ["slate"] = "reset fresh start keep only remove everything bloatware malware uninstall",
        ["lag"] = "input delay latency stutter refresh rate hz mouse acceleration overlay",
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
        Grid.SetColumnSpan(_search, 2);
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
