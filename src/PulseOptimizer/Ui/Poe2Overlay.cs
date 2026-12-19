using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Pages;

namespace Pulse.Ui;

/// <summary>
/// The build guide over Path of Exile 2: your build's stage for your level, its skills and supports, the gear to
/// look for, the area you're in, and when the next stage starts. Drag it by its top line; click the arrow to fold it
/// down to one line. It never takes focus from the game (keys stay with the game) and only shows information.
/// Games in exclusive fullscreen draw over it; windowed fullscreen shows it.
/// </summary>
public static class Poe2Overlay
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();
    static Window _w;
    static StackPanel _body;

    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    // The look: Vanta's theme (see Poe2Look); item names in the game's rarity colours.
    static readonly Brush Ink = Poe2Look.Ink, Dim = Poe2Look.Dim, Faint = Poe2Look.Faint, Chip = Poe2Look.Chip, Line = Poe2Look.Line;
    static readonly Brush UniqueInk = Poe2Look.Unique, Warn = Poe2Look.Warn, Accent = Poe2Look.Gold;

    public static void Hide() { _w?.Hide(); }

    /// <summary>The guide's panel (for the screenshots).</summary>
    internal static FrameworkElement Panel => _w?.Content as FrameworkElement;

    /// <summary>Shows or refreshes the guide (while the game runs, a build is imported and the guide is on).</summary>
    public static void Update()
    {
        var app = Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.BeginInvoke(Update); return; }
        var build = Poe2Service.Build;
        if (!S.ShowGuide || build == null || !Poe2Service.Running) { Hide(); return; }
        if (_w == null) Create();
        Fill(build);
        if (!_w.IsVisible) _w.Show();
    }

    static void Create()
    {
        _body = new StackPanel();
        var card = new Border
        {
            Width = 292, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 12),
            Background = Poe2Look.PanelFill, BorderBrush = Poe2Look.PanelEdge, BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black },
            Child = _body, Margin = new Thickness(12), Opacity = 0.92,
        };
        // Quieter while you're playing; full strength when the mouse is over it.
        card.MouseEnter += (_, _) => card.Opacity = 1;
        card.MouseLeave += (_, _) => card.Opacity = 0.92;
        _w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, Content = card, Title = "Vanta build guide",
        };
        TextOptions.SetTextFormattingMode(_w, TextFormattingMode.Display);
        var area = SystemParameters.WorkArea;
        _w.Left = S.OverlayLeft >= 0 ? S.OverlayLeft : area.Left + 24;
        _w.Top = S.OverlayTop >= 0 ? S.OverlayTop : area.Top + area.Height * 0.28;
        _w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(_w).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        };
        _w.LocationChanged += (_, _) => { S.OverlayLeft = _w.Left; S.OverlayTop = _w.Top; };
    }

    static TextBlock T(string text, double size, Brush fg, FontWeight? w = null, Thickness? m = null) => new()
    {
        Text = text, FontSize = size, Foreground = fg, FontWeight = w ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = m ?? new Thickness(0),
    };

    /// <summary>A section's name: small capitals, spaced out, over a hairline.</summary>
    static UIElement Label(string text)
    {
        var g = new Grid { Margin = new Thickness(0, 12, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var t = T(text.ToUpperInvariant(), 9.5, Faint, FontWeights.SemiBold);
        t.VerticalAlignment = VerticalAlignment.Center;
        TextBlockLetterSpacing(t);
        g.Children.Add(t);
        var line = new Border { Height = 1, Background = Line, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
        Grid.SetColumn(line, 1); g.Children.Add(line);
        return g;
    }

    // WPF has no letter spacing: a slightly wider font stretch reads the same at this size.
    static void TextBlockLetterSpacing(TextBlock t) => t.FontStretch = FontStretches.SemiExpanded;

    /// <summary>The item opened under "Look for" (its name), or null.</summary>
    static string _open;
    /// <summary>For the screenshots: open the first item under "Look for".</summary>
    internal static bool OpenFirstForShots;

    static void Fill(PobBuild build)
    {
        _body.Children.Clear();
        var stages = Poe2Service.Stages;
        int level = Poe2Service.Level;
        var stage = Poe2Service.CurrentStage;
        int si = stage == null ? -1 : stages.IndexOf(stage);
        string buildName = string.IsNullOrEmpty(build.MainSkill) ? build.Title : build.Title + " · " + build.MainSkill;

        // Top: the stage you're in, your level and the fold arrow; the build under it. Drag the guide by it.
        var head = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(T(stage != null && !S.Collapsed ? stage.Title : buildName, 14, Ink, FontWeights.SemiBold));
        if (!S.Collapsed && stage != null) words.Children.Add(T(buildName, 10.5, Faint, null, new Thickness(0, 1, 0, 0)));
        words.ToolTip = buildName;
        head.Children.Add(words);
        if (level > 0)
        {
            var lv = new Border { CornerRadius = new CornerRadius(9), Height = 18, Padding = new Thickness(7, 0, 7, 0), Background = Chip, BorderBrush = Poe2Look.ChipLine, BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 1, 0, 0), Child = T(Loc.F("Lv {0}", level), 10.5, Ink, FontWeights.SemiBold).Also(t => t.VerticalAlignment = VerticalAlignment.Center) };
            Grid.SetColumn(lv, 1); head.Children.Add(lv);
        }
        var fold = new TextBlock { Text = S.Collapsed ? "\uE70D" : "\uE70E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = Dim,
            Margin = new Thickness(6, 2, -2, 0), Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = Loc.T(S.Collapsed ? "Show the guide" : "Fold the guide") };
        fold.MouseLeftButtonUp += (_, e) => { e.Handled = true; S.Collapsed = !S.Collapsed; TweakEngine.Save(); Fill(build); };
        Grid.SetColumn(fold, 2); head.Children.Add(fold);
        head.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource != fold) try { _w.DragMove(); TweakEngine.Save(); } catch { } };
        _body.Children.Add(head);
        if (S.Collapsed || stage == null) return;

        // How far into the stage you are, with its levels.
        double span = Math.Max(1, Math.Min(stage.To, 100) - stage.From + 1);
        double fill = level <= 0 ? 0 : Math.Clamp((level - stage.From + 1) / span, 0, 1);
        var bar = new Grid { Height = 3, Margin = new Thickness(0, 9, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(fill, 0.0001), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - fill, 0.0001), GridUnitType.Star) });
        var done = new Border { CornerRadius = new CornerRadius(1.5), Background = Accent };
        var rest = new Border { CornerRadius = new CornerRadius(1.5), Background = Line };
        Grid.SetColumn(rest, 1);
        bar.Children.Add(done); bar.Children.Add(rest);
        _body.Children.Add(bar);
        var range = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        range.Children.Add(T(stage.To >= 100 ? Loc.F("Level {0}+", stage.From) : Loc.F("Levels {0}–{1}", stage.From, stage.To), 10, Faint));
        if (si >= 0 && si + 1 < stages.Count && level > 0)
        {
            int left = stages[si + 1].From - level;
            if (left > 0) range.Children.Add(T(left == 1 ? Loc.T("next stage in 1 level") : Loc.F("next stage in {0} levels", left), 10, Faint).Also(t => t.HorizontalAlignment = HorizontalAlignment.Right));
        }
        _body.Children.Add(range);

        // Skills: the skill, then its supports on a line under it.
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).ToList() ?? new();
        if (skills.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Skills")));
            foreach (var sk in skills.Take(5))
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(T(sk.Main.Name, 12, Ink, FontWeights.SemiBold));
                var sup = sk.Supports.Where(g => g.Support).Select(g => g.Name.Replace(" Support", "")).ToList();
                if (sup.Count > 0)
                    row.Children.Add(new TextBlock { Text = string.Join(" · ", sup), FontSize = 10.5, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                _body.Children.Add(row);
            }
            if (skills.Count > 5) _body.Children.Add(T(Loc.F("+{0} more on the page", skills.Count - 5), 10.5, Faint));
        }

        // Passives new in this stage, by name.
        if (si >= 0)
        {
            var fresh = BuildGuide.NewIn(stages, si).Where(p => p.Notable || p.Keystone).Select(p => p.Name).ToList();
            if (si > 0 && fresh.Count > 0)
            {
                _body.Children.Add(Label(Loc.T("Passives to take")));
                _body.Children.Add(new TextBlock { Text = string.Join(" · ", fresh.Take(6)) + (fresh.Count > 6 ? "  " + Loc.F("+{0} more", fresh.Count - 6) : ""), FontSize = 11, Foreground = Ink, TextWrapping = TextWrapping.Wrap });
            }
        }

        // Gear: a row per slot, the item in its rarity colour. Click one to see how to get it.
        var order = new[] { "Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" };
        var gear = (stage.Gear?.Slots ?? new()).Where(x => build.Items.ContainsKey(x.ItemId) && Array.IndexOf(order, x.Slot) >= 0)
            .OrderBy(x => Array.IndexOf(order, x.Slot)).Select(x => (x.Slot, Item: build.Items[x.ItemId])).ToList();
        if (gear.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Gear · click for how to get it")));
            if (OpenFirstForShots && _open == null) _open = gear[0].Slot;
            foreach (var (slot, it) in gear)
            {
                bool on = slot == _open;
                var row = new Grid { Background = on ? Poe2Look.Row : Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(-6, 0, -6, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(T(Loc.T(slot), 10.5, Faint, null, new Thickness(6, 3, 0, 3)));
                var nm = T(it.Unique ? it.Name : it.Base.Length > 0 ? it.Base : it.Name, 11.5, Poe2ItemCard.Ink(it), on ? FontWeights.SemiBold : FontWeights.Normal, new Thickness(0, 3, 6, 3));
                Grid.SetColumn(nm, 1); row.Children.Add(nm);
                var r = new Border { CornerRadius = new CornerRadius(5), Child = row, Margin = new Thickness(-6, 0, -6, 1) };
                row.Margin = new Thickness(0);
                r.Background = on ? Poe2Look.Row : Brushes.Transparent; row.Background = Brushes.Transparent;
                r.MouseEnter += (_, _) => { if (!on) r.Background = Chip; };
                r.MouseLeave += (_, _) => { if (!on) r.Background = Brushes.Transparent; };
                r.MouseLeftButtonUp += (_, e) => { e.Handled = true; _open = on ? null : slot; Fill(build); };
                _body.Children.Add(r);
                if (on) _body.Children.Add(Poe2ItemCard.Compact(it).Also(c => c.Margin = new Thickness(0, 2, 0, 6)));
            }
        }

        // A warning when the area is far above you, and what's next.
        if (level > 0 && Poe2Service.AreaLevel > level + 5)
            _body.Children.Add(T(Loc.F("Area level {0}: well above you", Poe2Service.AreaLevel), 11, Warn, null, new Thickness(0, 10, 0, 0))
                .Also(t => t.ToolTip = Loc.T("Careful, and you'll get less experience until you catch up")));
        if (si >= 0 && si + 1 < stages.Count)
        {
            _body.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 10, 0, 7), Opacity = 0.7 });
            var next = new TextBlock { FontSize = 10.5, Foreground = Faint, TextTrimming = TextTrimming.CharacterEllipsis };
            next.Inlines.Add(new Run(Loc.T("Next  ")));
            next.Inlines.Add(new Run(stages[si + 1].Title) { Foreground = Dim, FontWeight = FontWeights.SemiBold });
            next.Inlines.Add(new Run("  " + Loc.F("at level {0}", stages[si + 1].From)));
            _body.Children.Add(next);
        }
    }
}
