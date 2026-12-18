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
            Width = 244, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 11),
            Background = Poe2Look.PanelFill, BorderBrush = Poe2Look.PanelEdge, BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black },
            Child = _body, Margin = new Thickness(10), Opacity = 0.9,
        };
        // Quieter while you're playing; full strength when the mouse is over it.
        card.MouseEnter += (_, _) => card.Opacity = 1;
        card.MouseLeave += (_, _) => card.Opacity = 0.9;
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

    static UIElement Label(string text) => T(text, 10.5, Faint, null, new Thickness(0, 9, 0, 4));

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

        // Top line: the stage you're in (or the build when folded), your level, fold. Drag the window by it.
        var head = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = stage != null && !S.Collapsed ? stage.Title : (string.IsNullOrEmpty(build.MainSkill) ? build.Title : build.MainSkill);
        var name = T(title, 12.5, Ink, FontWeights.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.ToolTip = string.IsNullOrEmpty(build.MainSkill) ? build.Title : build.Title + " · " + build.MainSkill;
        head.Children.Add(name);
        if (level > 0)
        {
            var lv = T(Loc.F("Lv {0}", level), 11, Dim, FontWeights.SemiBold, new Thickness(8, 0, 0, 0));
            lv.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lv, 1); head.Children.Add(lv);
        }
        var fold = new TextBlock { Text = S.Collapsed ? "\uE70D" : "\uE70E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = Dim,
            Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = Loc.T(S.Collapsed ? "Show the guide" : "Fold the guide") };
        fold.MouseLeftButtonUp += (_, e) => { e.Handled = true; S.Collapsed = !S.Collapsed; TweakEngine.Save(); Fill(build); };
        Grid.SetColumn(fold, 2); head.Children.Add(fold);
        head.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource != fold) try { _w.DragMove(); TweakEngine.Save(); } catch { } };
        _body.Children.Add(head);
        if (S.Collapsed || stage == null) return;

        // How far into the stage you are.
        double span = Math.Max(1, Math.Min(stage.To, 100) - stage.From + 1);
        double fill = level <= 0 ? 0 : Math.Clamp((level - stage.From + 1) / span, 0, 1);
        var bar = new Grid { Height = 2, Margin = new Thickness(0, 6, 0, 0), ToolTip = stage.To >= 100 ? Loc.F("Level {0}+", stage.From) : Loc.F("Levels {0}–{1}", stage.From, stage.To) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(fill, 0.0001), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - fill, 0.0001), GridUnitType.Star) });
        var done = new Border { CornerRadius = new CornerRadius(1), Background = Accent };
        var rest = new Border { CornerRadius = new CornerRadius(1), Background = Line };
        Grid.SetColumn(rest, 1);
        bar.Children.Add(done); bar.Children.Add(rest);
        _body.Children.Add(bar);

        // Skills: one line each, the supports after the name (all of them on hover).
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).Take(4).ToList() ?? new();
        if (skills.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Skills")));
            foreach (var sk in skills)
            {
                var sup = sk.Supports.Where(g => g.Support).Select(g => g.Name.Replace(" Support", "")).ToList();
                var line = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 3),
                    ToolTip = sup.Count > 0 ? sk.Main.Name + "\n" + string.Join("\n", sup) : null };
                line.Inlines.Add(new Run(sk.Main.Name) { Foreground = Ink, FontWeight = FontWeights.SemiBold });
                if (sup.Count > 0) line.Inlines.Add(new Run("  " + string.Join(", ", sup)) { Foreground = Dim });
                _body.Children.Add(line);
            }
        }

        // Gear to look for: uniques first, then the bases of the rest. Click one to see how to get it.
        var gear = stage.Gear?.Slots.Select(x => build.Items.GetValueOrDefault(x.ItemId)).Where(i => i != null).ToList() ?? new();
        var look = gear.Where(i => i.Unique).Concat(gear.Where(i => !i.Unique && i.Base.Length > 0)).GroupBy(i => i.Unique ? i.Name : i.Base).Select(g => g.First()).Take(4).ToList();
        if (look.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Look for (click for how to get it)")));
            var wrap = new WrapPanel();
            if (OpenFirstForShots && _open == null) _open = look[0].Unique ? look[0].Name : look[0].Base;
            PobItem opened = null;
            foreach (var it in look)
            {
                var key = it.Unique ? it.Name : it.Base;
                bool on = key == _open;
                if (on) opened = it;
                var chip = new Border { CornerRadius = new CornerRadius(4), Background = on ? Poe2Look.Row : Chip, BorderBrush = on ? Accent : Poe2Look.ChipLine, BorderThickness = new Thickness(1),
                    Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand, Child = T(key, 11, Poe2ItemCard.Ink(it)) };
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _open = on ? null : key; Fill(build); };
                wrap.Children.Add(chip);
            }
            _body.Children.Add(wrap);
            if (opened != null) _body.Children.Add(Poe2ItemCard.Build(opened, true));
        }

        // What's next, and a warning when the area is far above you.
        if (level > 0 && Poe2Service.AreaLevel > level + 5)
            _body.Children.Add(T(Loc.F("Area level {0}: well above you", Poe2Service.AreaLevel), 11, Warn, null, new Thickness(0, 7, 0, 0))
                .Also(t => t.ToolTip = Loc.T("Careful, and you'll get less experience until you catch up")));
        if (si >= 0 && si + 1 < stages.Count)
            _body.Children.Add(T(Loc.F("Next: {0} at level {1}", stages[si + 1].Title, stages[si + 1].From), 11, Faint, null, new Thickness(0, 7, 0, 0)));
    }
}
