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
            // The slim sidebar: an icon per section, its name on hover (and for screen readers).
            var tab = new RadioButton { Style = (Style)FindResource("RailTab"), ToolTip = Loc.T(sec.Name), GroupName = "Sections" };
            System.Windows.Automation.AutomationProperties.SetName(tab, Loc.T(sec.Name));
            var icon = sec.Name switch
            {
                "Home" => "M4 11 L12 4 L20 11 V19 A1 1 0 0 1 19 20 H14 V14 H10 V20 H5 A1 1 0 0 1 4 19 Z",
                "Games" => "M7 7 H17 A5 5 0 0 1 21.8 13.2 L21.1 16 A2.6 2.6 0 0 1 16.6 17 L14.8 15 H9.2 L7.4 17 A2.6 2.6 0 0 1 2.9 16 L2.2 13.2 A5 5 0 0 1 7 7 Z M8 9.8 V12.8 M6.5 11.3 H9.5 M16 11.3 h0.01",
                "Clips" => "M6 5 H18 A3 3 0 0 1 21 8 V16 A3 3 0 0 1 18 19 H6 A3 3 0 0 1 3 16 V8 A3 3 0 0 1 6 5 Z M10 9.2 L15 12 L10 14.8 Z",
                "PC" => "M5.5 4 H18.5 A2.5 2.5 0 0 1 21 6.5 V13.5 A2.5 2.5 0 0 1 18.5 16 H5.5 A2.5 2.5 0 0 1 3 13.5 V6.5 A2.5 2.5 0 0 1 5.5 4 Z M8.5 20 H15.5 M12 16 V20",
                "Gear" => "M12 3 A5 5 0 0 1 17 8 V16 A5 5 0 0 1 7 16 V8 A5 5 0 0 1 12 3 Z M12 7 V10",
                _ => null,
            };
            Ui.Icon.SetPath(tab, icon != null ? Geometry.Parse(icon) : sec.Pages.Count > 0 ? Ui.Icon.GetPath(sec.Pages[0]) : null);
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

    /// <summary>
    /// PC and Gear have many pages, so they're grouped (the redesign): the groups are the main tabs, and the pages of
    /// the open group sit on a smaller row under them. Every page keeps its key, so links, search and shortcuts work as
    /// before. A group with one page shows no second row.
    /// </summary>
    static readonly Dictionary<string, (string Group, string[] Keys)[]> Groups = new()
    {
        ["PC"] = new[]
        {
            ("Overview", new[] { "pc", "diagnose", "monitor", "report" }),
            ("Boost", new[] { "tweaks", "lag", "gpu" }),
            ("Test", new[] { "measure", "speed" }),
            ("Clean up", new[] { "cleanup", "slate", "startup", "fresh" }),
            ("Protect", new[] { "security", "safety" }),
            ("Guides", new[] { "guide" }),
        },
        ["Gear"] = new[]
        {
            ("Devices", new[] { "gear", "mouse", "keyboard", "controller" }),
            ("Aim", new[] { "crosshair", "reaction" }),
            ("Macros", new[] { "macros" }),
        },
    };

    /// <summary>The last page opened in each group, so a group tab takes you back to it.</summary>
    readonly Dictionary<string, string> _lastInGroup = new();
    string _shownGroup;
    bool _rowsHidden;

    static string GroupOf(string section, string key) =>
        Groups.TryGetValue(section, out var gs) ? gs.FirstOrDefault(g => g.Keys.Contains(key)).Group : null;

    /// <summary>Shows the section's tabs: its groups (PC, Gear) or its pages (Games) as main tabs; none for one-page sections.</summary>
    void ShowSection(Section sec, string key = null)
    {
        if (sec == null) return;
        bool grouped = Groups.ContainsKey(sec.Name);
        string group = grouped && key != null ? GroupOf(sec.Name, key) : null;
        // Games' own screen is the game panels, full window: no tabs over it. Its game pages (VALORANT, Roblox,
        // Path of Exile 2) keep the tabs, and are also in the panels and All games.
        bool hideRows = (sec.Name == "Games" && (key ?? "games") == "games") || (sec.Name == "PC" && (key ?? "pc") == "pc") || (sec.Name == "Gear" && (key ?? "gear") == "gear");
        if (sec == _shownSection && hideRows == _rowsHidden && (!grouped || group == null || group == _shownGroup)) return;
        _rowsHidden = hideRows;
        int dir = _shownSection == null ? 0 : Math.Sign(_sections.IndexOf(sec) - _sections.IndexOf(_shownSection));
        bool newSection = sec != _shownSection;
        if (newSection)
        {
            var leaving = _shownSection is { Pages.Count: > 1 } ? Motion.Snapshot(SubNavRow, FxSub) : null;
            Motion.Leave(leaving, -dir * 16, 0);
            _shownSection = sec;
            foreach (var t in _sectionTab.Values) { _suppressNav = true; t.IsChecked = false; _suppressNav = false; }
            if (_sectionTab.TryGetValue(sec, out var tab)) { _suppressNav = true; tab.IsChecked = true; _suppressNav = false; }
        }
        TabLine.Visibility = Visibility.Collapsed;
        SubLine.Visibility = Visibility.Collapsed;
        _subTab.Clear();
        SubTabs.Children.Clear();
        GroupTabs.Children.Clear();
        bool rows = sec.Pages.Count > 1 && !hideRows;
        SubNavHeight.Height = rows ? GridLength.Auto : new GridLength(0);
        GroupTabs.Visibility = grouped ? Visibility.Visible : Visibility.Collapsed;
        if (!rows) { _shownGroup = null; return; }

        IEnumerable<RadioButton> pages = sec.Pages;
        if (grouped)
        {
            group ??= Groups[sec.Name][0].Group;
            int gdir = _shownGroup == null || newSection ? 0 : Math.Sign(Array.FindIndex(Groups[sec.Name], g => g.Group == group) - Array.FindIndex(Groups[sec.Name], g => g.Group == _shownGroup));
            _shownGroup = group;
            foreach (var (name, keys) in Groups[sec.Name])
            {
                var g = name;
                var gt = new RadioButton { Style = (Style)FindResource("TopTab"), Content = Loc.T(name), GroupName = "Groups", IsChecked = name == group };
                System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(gt, true);
                gt.Checked += (_, _) =>
                {
                    if (_suppressNav) return;
                    var go = _lastInGroup.TryGetValue(g, out var k) ? k : keys[0];
                    Navigate(go);
                };
                GroupTabs.Children.Add(gt);
            }
            var inGroup = Groups[sec.Name].First(x => x.Group == group).Keys;
            pages = inGroup.Select(k => sec.Pages.FirstOrDefault(p => (string)p.Tag == k)).Where(p => p != null).ToList();
            if (inGroup.Length < 2) { SubTabs.Visibility = Visibility.Collapsed; return; }
            dir = gdir;
        }
        SubTabs.Visibility = Visibility.Visible;
        // Grouped sections: the pages are the smaller second row. Other sections (Games): the pages are the main tabs.
        var style = (Style)FindResource(grouped ? "SubTab" : "TopTab");
        int i = 0;
        foreach (var page in pages)
        {
            var k = (string)page.Tag;
            var sub = new RadioButton { Style = style, Content = page.Content, GroupName = "SubPages", Tag = k };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(sub, true);
            sub.Checked += (_, _) => { if (!_suppressNav) Navigate(k); };
            _subTab[k] = sub;
            SubTabs.Children.Add(sub);
            if (Motion.Enabled)
            {
                var shift = new TranslateTransform(dir * 12, dir == 0 ? 4 : 0);
                sub.RenderTransform = shift;
                sub.Opacity = 0;
                sub.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 180, Motion.Out, 40 + i * 10));
                shift.BeginAnimation(dir == 0 ? TranslateTransform.YProperty : TranslateTransform.XProperty, Motion.To(0, 300, Motion.Out, i * 10));
            }
            i++;
        }
    }

    /// <summary>Marks the open page: its section's tab, its group, and its tab on the row under them.</summary>
    void MarkPage(RadioButton rb)
    {
        if (rb == null) return;
        if (!_sectionOf.TryGetValue(rb, out var sec)) return;
        var key = (string)rb.Tag;
        ShowSection(sec, key);
        _lastInSection[sec] = key;
        if (GroupOf(sec.Name, key) is string g) _lastInGroup[g] = key;
        var page = rb.Content as string ?? "";
        PageTitle.Text = string.Equals(Loc.T(sec.Name), page, StringComparison.CurrentCultureIgnoreCase) ? page : Loc.T(sec.Name) + "   ›   " + page;
        if (_subTab.TryGetValue(key, out var sub)) { _suppressNav = true; sub.IsChecked = true; _suppressNav = false; }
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
        ["poe2"] = "Build guide and in-game planner",
        ["valorant"] = "Tracker and store",
        ["pc"] = "Your hardware, live, and what to fix",
        ["gear"] = "Test your mouse, keyboard and crosshair live",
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
        ["keyboard"] = "Faster key repeat (FilterKeys)",
        ["controller"] = "PlayStation controllers as Xbox controllers",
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
        ["poe2"] = "path of exile poe poe2 build guide pob path of building planner passive tree leveling death",
        ["crosshair"] = "overlay aim reticle",
        ["gear"] = "gear test mouse polling rate hz reports keyboard key test repeat delay crosshair preview",
        ["pc"] = "pc computer hardware processor cpu graphics gpu memory ram drive specs overview",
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
        ["keyboard"] = "filterkeys filter keys key repeat rate delay typematic keyboard",
        ["controller"] = "ds4windows ds4 dualshock dualsense ps4 ps5 playstation gamepad xbox xinput deadzone rumble lightbar touchpad",
        ["guide"] = "hardware upgrade build parts",
        ["security"] = "antivirus defender scan",
        ["safety"] = "undo restore backup revert admin",
        ["settings"] = "language startup windows options",
    };

    void OpenSearch()
    {
        if (_search != null) return;
        var items = NavPanel.Children.OfType<RadioButton>()
            .Select(rb => (Key: (string)rb.Tag, Name: rb.Content as string ?? "",
                Section: _sectionOf.TryGetValue(rb, out var s) ? Loc.T(s.Name) + (GroupOf(s.Name, (string)rb.Tag) is string g ? " · " + Loc.T(g) : "") : ""))
            .ToList();
        _search = new Grid { Background = new SolidColorBrush(Color.FromArgb(0xA0, 0x05, 0x05, 0x07)) };
        Grid.SetRowSpan(_search, 3);
        Grid.SetColumnSpan(_search, 4);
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
