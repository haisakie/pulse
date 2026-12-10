using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pulse.Core.Pads;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The Buttons card: a drawing of the controller. Each button shows the Xbox button games get from it; clicking one
/// opens the picker beside it.
/// </summary>
public sealed partial class ControllerPage
{
    const double CW = 600, CH = 348;
    /// <summary>The button being changed (its name from <see cref="PadMapper.Buttons"/>), or null.</summary>
    string _pick;

    /// <summary>Where each button sits on the drawing: centre, size, round or not.</summary>
    static readonly Dictionary<string, (double X, double Y, double W, double H, bool Round)> Spots = new()
    {
        ["L1"] = (134, 44, 0, 0, false), ["R1"] = (466, 44, 0, 0, false),
        ["Share"] = (200, 86, 9, 24, false), ["Options"] = (400, 86, 9, 24, false),
        ["Touchpad"] = (300, 101, 0, 0, false),
        ["Up"] = (134, 114, 0, 0, false), ["Right"] = (156, 136, 0, 0, false), ["Down"] = (134, 158, 0, 0, false), ["Left"] = (112, 136, 0, 0, false),
        ["Triangle"] = (466, 106, 30, 30, true), ["Cross"] = (466, 166, 30, 30, true),
        ["Square"] = (436, 136, 30, 30, true), ["Circle"] = (496, 136, 30, 30, true),
        ["L3"] = (230, 196, 46, 46, true), ["R3"] = (370, 196, 46, 46, true),
        ["PS"] = (300, 204, 20, 20, true), ["Mute"] = (300, 224, 20, 6, false),
    };

    // The art: a DualSense from the front. Shell, black centre plate, touchpad, shoulders, d-pad arrow.
    const string ShellPath = "M 150 74 C 180 58 228 56 262 60 L 338 60 C 372 56 420 58 450 74 C 498 84 530 108 549 156 C 571 214 590 284 566 318 C 548 343 506 340 488 314 C 468 286 452 256 428 243 C 396 230 204 230 172 243 C 148 256 132 286 112 314 C 94 340 52 343 34 318 C 10 284 29 214 51 156 C 70 108 102 84 150 74 Z";
    const string PlatePath = "M 214 64 L 386 64 C 404 104 430 150 444 196 C 450 222 438 238 414 238 L 186 238 C 162 238 150 222 156 196 C 170 150 196 104 214 64 Z";
    const string TouchPath = "M 222 58 L 378 58 C 386 58 390 63 388 71 L 376 132 C 374 140 368 144 360 144 L 240 144 C 232 144 226 140 224 132 L 212 71 C 210 63 214 58 222 58 Z";
    const string L1Path = "M 92 46 C 110 34 150 30 176 36 C 182 38 182 48 176 50 C 150 46 116 50 96 60 C 88 62 84 50 92 46 Z";
    const string R1Path = "M 508 46 C 490 34 450 30 424 36 C 418 38 418 48 424 50 C 450 46 484 50 504 60 C 512 62 516 50 508 46 Z";
    const string ArrowPath = "M 125 104 L 143 104 C 146 104 147 106 147 108 L 147 116 L 134 128 L 121 116 L 121 108 C 121 106 122 104 125 104 Z";

    static Color Hex(uint v, byte a = 255) => Color.FromArgb(a, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    static Brush Linear(params (double At, Color C)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, c) in stops) b.GradientStops.Add(new GradientStop(c, at));
        b.Freeze();
        return b;
    }
    static Brush Radial(double cx, double cy, double r, params (double At, Color C)[] stops)
    {
        var b = new RadialGradientBrush { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = r, RadiusY = r };
        foreach (var (at, c) in stops) b.GradientStops.Add(new GradientStop(c, at));
        b.Freeze();
        return b;
    }

    static readonly Brush ShellFill = Linear((0, Hex(0x3b3850)), (0.55, Hex(0x262335)), (1, Hex(0x16141f)));
    static readonly Brush RimFill = Linear((0, Hex(0xffffff, 115)), (0.35, Hex(0xffffff, 20)), (1, Hex(0xffffff, 0)));
    static readonly Brush PlateFill = Linear((0, Hex(0x121019)), (1, Hex(0x08070c)));
    static readonly Brush TouchFill = Linear((0, Hex(0x34314a)), (1, Hex(0x1f1d2c)));
    static readonly Brush TouchHover = Linear((0, Hex(0x48445f)), (1, Hex(0x2c2a3c)));
    static readonly Brush ShoulderFill = Linear((0, Hex(0x4a4662)), (1, Hex(0x24212f)));
    static readonly Brush ShoulderHover = Linear((0, Hex(0x625d80)), (1, Hex(0x34304a)));
    static readonly Brush CapFill = Radial(0.4, 0.32, 0.75, (0, Hex(0x3a3750)), (0.7, Hex(0x17151f)), (1, Hex(0x0c0b11)));
    static readonly Brush CapHover = Radial(0.4, 0.32, 0.75, (0, Hex(0x555172)), (0.7, Hex(0x25222f)), (1, Hex(0x14121b)));
    static readonly Brush StickFill = Radial(0.42, 0.36, 0.7, (0, Hex(0x4a4763)), (0.6, Hex(0x22202e)), (1, Hex(0x121018)));
    static readonly Brush StickHover = Radial(0.42, 0.36, 0.7, (0, Hex(0x625e82)), (0.6, Hex(0x302d40)), (1, Hex(0x1a1822)));
    static readonly Brush WellFill = Radial(0.5, 0.55, 0.55, (0.6, Hex(0x050408)), (1, Hex(0x1d1b28)));
    static readonly Brush Edge = new SolidColorBrush(Hex(0xffffff, 36));
    static readonly Brush ChangedEdge = new SolidColorBrush(Hex(0xa58bff));
    static readonly Brush PickedEdge = new SolidColorBrush(Hex(0xb9a4ff));

    static readonly string[] EdgeOnly = { "Fn left", "Fn right", "Left paddle", "Right paddle" };

    static string Glyph(string name) => name switch
    {
        "Cross" => "✕", "Circle" => "○", "Square" => "□", "Triangle" => "△",
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
        _ => name,
    };

    /// <summary>Xbox's own colours for its face buttons; everything else stays plain.</summary>
    static Color? XboxColor(string target) => target switch
    {
        "A" => Color.FromRgb(0x4C, 0xC2, 0x3F),
        "B" => Color.FromRgb(0xF0, 0x47, 0x4A),
        "X" => Color.FromRgb(0x3A, 0x8D, 0xFF),
        "Y" => Color.FromRgb(0xF5, 0xC5, 0x1C),
        _ => null,
    };

    static string ShortTarget(string t) => t switch
    {
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
        "Back" => "⧉", "Start" => "≡", "Guide" => "⊗", "None" => "–",
        _ => t,
    };

    static XButton Usual(string name) => PadMapper.Buttons.First(b => b.Name == name).Usual;

    void BuildButtons(PadProfile p)
    {
        _buttons.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Buttons") });
        title.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12.5, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Each button shows what games get from it. Click one to change it (in this profile).") });
        head.Children.Add(title);
        if (p.Remap.Count > 0)
        {
            var reset = Ghost("Put every button back", () => { p.Remap.Clear(); Changed(); BuildButtons(p); });
            reset.Margin = new Thickness(12, 0, 0, 0);
            reset.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(reset, 1);
            head.Children.Add(reset);
        }
        _buttons.Children.Add(head);

        var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CW) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
        var left = new StackPanel();
        left.Children.Add(Drawing(p));
        left.Children.Add(BackButtons(p));
        row.Children.Add(left);
        var picker = Picker(p);
        Grid.SetColumn(picker, 2);
        row.Children.Add(picker);
        _buttons.Children.Add(row);
    }

    FrameworkElement Drawing(PadProfile p)
    {
        var c = new Canvas { Width = CW, Height = CH, Margin = new Thickness(0, -6, 0, 0) };
        // Triggers behind the shoulders: they stay triggers (their pull goes through as it is), so not clickable.
        foreach (var (x, label) in new[] { (132.0, "L2 → LT"), (468.0, "R2 → RT") })
        {
            c.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(FormattableString.Invariant($"M {x - 44} 40 C {x - 40} 18 {x + 40} 12 {x + 44} 30 L {x + 40} 42 L {x - 40} 46 Z")),
                Fill = ShoulderFill, Stroke = Edge, StrokeThickness = 1, Opacity = 0.85, ToolTip = Loc.T("Triggers stay triggers"),
            });
            c.Children.Add(Label(label, x, 28, 9.5, new SolidColorBrush(Hex(0x8d87ab))));
        }
        // The shell, with its shadow, a light from above, and an edge.
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(ShellPath), Fill = ShellFill,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 10, Direction = 270, Opacity = 0.55, Color = Colors.Black } });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(ShellPath), Fill = RimFill, Opacity = 0.5, Stroke = new SolidColorBrush(Hex(0xffffff, 56)), StrokeThickness = 1.2 });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(PlatePath), Fill = PlateFill, Stroke = new SolidColorBrush(Hex(0x000000, 150)), StrokeThickness = 1 });
        // The light strips either side of the touchpad, in this profile's lightbar colour.
        var light = PadProfile.Color(p.Light) is { } lc && (lc.R | lc.G | lc.B) != 0 ? Color.FromRgb(lc.R, lc.G, lc.B) : Hex(0x8b6cff);
        foreach (var (x1, x2) in new[] { (210.0, 222.0), (390.0, 378.0) })
        {
            c.Children.Add(new Line { X1 = x1, Y1 = 72, X2 = x2, Y2 = 138, Stroke = new SolidColorBrush(light), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 7 }, Opacity = 0.9 });
            c.Children.Add(new Line { X1 = x1, Y1 = 72, X2 = x2, Y2 = 138, Stroke = new SolidColorBrush(Color.FromArgb(255, (byte)((light.R + 255) / 2), (byte)((light.G + 255) / 2), (byte)((light.B + 255) / 2))), StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        // Speaker holes under the touchpad, and the stick wells.
        for (int i = 0; i < 9; i++) Put(c, new Ellipse { Width = 1.8, Height = 1.8, Fill = new SolidColorBrush(Hex(0x2c2a3a)) }, 284 + i * 4, 158);
        foreach (var x in new[] { 230.0, 370.0 }) Put(c, new Ellipse { Width = 66, Height = 66, Fill = WellFill, Stroke = new SolidColorBrush(Hex(0xffffff, 15)) }, x, 196);
        foreach (var (name, spot) in Spots) Spot(c, p, name, spot);
        return c;
    }

    static void Put(Canvas c, FrameworkElement e, double cx, double cy)
    {
        Canvas.SetLeft(e, cx - e.Width / 2);
        Canvas.SetTop(e, cy - e.Height / 2);
        c.Children.Add(e);
    }

    static TextBlock Label(string text, double cx, double cy, double size, Brush color)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.Bold, Foreground = color, Width = 200, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        Canvas.SetLeft(t, cx - 100);
        Canvas.SetTop(t, cy - size * 0.68);
        return t;
    }

    /// <summary>One clickable button on the drawing, showing what games get from it.</summary>
    void Spot(Canvas c, PadProfile p, string name, (double X, double Y, double W, double H, bool Round) s)
    {
        string target = PadMapper.TargetOf(p, name, Usual(name));
        bool changed = p.Remap.ContainsKey(name), picked = _pick == name;
        Shape shape;
        Brush fill, hover;
        if (name is "L1" or "R1") { shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(name == "L1" ? L1Path : R1Path) }; fill = ShoulderFill; hover = ShoulderHover; }
        else if (name == "Touchpad") { shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(TouchPath) }; fill = TouchFill; hover = TouchHover; }
        else if (name is "Up" or "Down" or "Left" or "Right")
        {
            // The d-pad's four arrow-shaped buttons, pointing out from the middle.
            double rot = name switch { "Right" => 90, "Down" => 180, "Left" => 270, _ => 0 };
            shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(ArrowPath), RenderTransform = new RotateTransform(rot, 134, 136) };
            fill = CapFill; hover = CapHover;
        }
        else if (s.Round)
        {
            shape = new Ellipse { Width = s.W, Height = s.H };
            Canvas.SetLeft(shape, s.X - s.W / 2); Canvas.SetTop(shape, s.Y - s.H / 2);
            (fill, hover) = name is "L3" or "R3" ? (StickFill, StickHover) : (CapFill, CapHover);
        }
        else
        {
            shape = new Rectangle { Width = s.W, Height = s.H, RadiusX = Math.Min(s.W, s.H) / 2, RadiusY = Math.Min(s.W, s.H) / 2 };
            Canvas.SetLeft(shape, s.X - s.W / 2); Canvas.SetTop(shape, s.Y - s.H / 2);
            fill = CapFill; hover = CapHover;
        }
        shape.Fill = fill;
        shape.Stroke = picked ? PickedEdge : changed ? ChangedEdge : Edge;
        shape.StrokeThickness = picked ? 2.6 : changed ? 1.8 : 1;
        shape.Cursor = Cursors.Hand;
        shape.ToolTip = Loc.F("{0}: games get {1}", Loc.T(name), Loc.T(target));
        shape.Effect = picked
            ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 16, Color = Hex(0x8b6cff), Opacity = 1 }
            : new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1.6, Direction = 270, BlurRadius = 4, Color = Colors.Black, Opacity = 0.7 };
        shape.MouseEnter += (_, _) => shape.Fill = hover;
        shape.MouseLeave += (_, _) => shape.Fill = fill;
        shape.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
        c.Children.Add(shape);
        if (name is "L3" or "R3")
            Put(c, new Ellipse { Width = s.W - 12, Height = s.H - 12, Stroke = new SolidColorBrush(Hex(0xffffff, 18)), StrokeThickness = 2, IsHitTestVisible = false }, s.X, s.Y);

        // What games get: on the button, or beside it for the thin ones. Mute says nothing while it does nothing.
        if (name == "Mute" && target == "None") return;
        bool outside = name is "Share" or "Options" or "Mute";
        double tx = name switch { "L1" => 134, "R1" => 466, "Mute" => s.X + 22, _ => s.X };
        double ty = name switch { "Share" or "Options" => s.Y - s.H / 2 - 10, "Touchpad" => 101, "L1" or "R1" => 44, _ => s.Y };
        string text = name == "Touchpad" ? Loc.T("Touchpad") + "  →  " + ShortTarget(target) : ShortTarget(target);
        var color = XboxColor(target) is { } col ? new SolidColorBrush(col) : B(target == "None" ? "TextFaintBrush" : "TextBrush");
        c.Children.Add(Label(text, tx, ty, outside ? 10.5 : name is "L3" or "R3" ? 13 : 12.5, color));
        if (outside)
        {
            // The label is clickable too (the button itself is a sliver).
            var hit = new Rectangle { Width = 36, Height = 16, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
            hit.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
            Put(c, hit, tx, ty);
        }
    }

    /// <summary>The DualSense Edge's Fn buttons and back paddles (on its back, so as a row under the drawing).</summary>
    FrameworkElement BackButtons(PadProfile p)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        sp.Children.Add(new TextBlock { Text = Loc.T("DualSense Edge: Fn buttons and back paddles"), FontSize = 11.5, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 0, 0, 6) });
        var wp = new WrapPanel();
        foreach (var name in EdgeOnly)
        {
            string target = PadMapper.TargetOf(p, name, XButton.None);
            bool picked = _pick == name;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 6), Cursor = Cursors.Hand,
                Background = B(picked ? "AccentSoftBrush" : "SurfaceBrush"), BorderBrush = B(picked ? "AccentBrush" : p.Remap.ContainsKey(name) ? "AccentLineBrush" : "BorderBrush"),
                BorderThickness = new Thickness(picked ? 2 : 1),
            };
            var t = new StackPanel { Orientation = Orientation.Horizontal };
            t.Children.Add(new TextBlock { Text = Loc.T(name), FontSize = 12, Foreground = B("TextDimBrush") });
            t.Children.Add(new TextBlock { Text = "  →  " + ShortTarget(target), FontSize = 12, FontWeight = FontWeights.Bold,
                Foreground = XboxColor(target) is { } col ? new SolidColorBrush(col) : B(target == "None" ? "TextFaintBrush" : "TextBrush") });
            chip.Child = t;
            var n = name;
            chip.MouseLeftButtonUp += (_, _) => { _pick = _pick == n ? null : n; BuildButtons(p); };
            wp.Children.Add(chip);
        }
        sp.Children.Add(wp);
        return sp;
    }

    /// <summary>Beside the drawing: what the picked button sends, as Xbox buttons to choose from.</summary>
    FrameworkElement Picker(PadProfile p)
    {
        var box = new Border { Background = B("Surface2Brush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top };
        var sp = new StackPanel();
        box.Child = sp;
        if (_pick == null)
        {
            sp.Children.Add(new TextBlock { Text = Loc.T("Pick a button"), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T("Click any button on the controller to choose what it does in games. Changed buttons get a purple edge."),
                FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            return box;
        }
        string name = _pick;
        var usual = PadMapper.Buttons.First(b => b.Name == name).Usual;
        string def = usual == XButton.None ? "None" : usual.ToString();
        string current = PadMapper.TargetOf(p, name, usual);

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = Glyph(name), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (Glyph(name) != name) head.Children.Add(new TextBlock { Text = "  " + Loc.T(name), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = Loc.T("Games get:"), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 10, 0, 8) });

        // Laid out like an Xbox controller's buttons: face, shoulders and triggers, sticks, menu buttons, d-pad.
        foreach (var group in new[] { new[] { "A", "B", "X", "Y" }, new[] { "LB", "RB", "LT", "RT" }, new[] { "LS", "RS", "Back", "Start", "Guide" }, new[] { "Up", "Down", "Left", "Right", "None" } })
        {
            var wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var t in group) wp.Children.Add(Target(p, name, def, t, current == t));
            sp.Children.Add(wp);
        }
        if (name == "Touchpad" && p.Touchpad != "click")
            sp.Children.Add(new TextBlock { Text = Loc.T("The touchpad is set to move the mouse or be off (under Touchpad above), so its press isn't sent to games."), FontSize = 11.5, Foreground = B("WarnBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foot.Children.Add(new TextBlock { Text = Loc.F("Usually: {0}", Loc.T(def)), FontSize = 11.5, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (current != def)
        {
            var back = Ghost("Put back", () => { p.Remap.Remove(name); Changed(); BuildButtons(p); });
            back.Margin = new Thickness(12, 0, 0, 0);
            foot.Children.Add(back);
        }
        sp.Children.Add(foot);
        return box;
    }

    FrameworkElement Target(PadProfile p, string name, string def, string t, bool on)
    {
        var color = XboxColor(t);
        bool face = color != null;
        var b = new Border
        {
            Width = face ? 38 : double.NaN, Height = face ? 38 : 30, MinWidth = 38,
            CornerRadius = new CornerRadius(face ? 19 : 8), Margin = new Thickness(0, 0, 6, 6), Padding = face ? new Thickness(0) : new Thickness(9, 0, 9, 0), Cursor = Cursors.Hand,
            Background = on ? (color is { } c1 ? new SolidColorBrush(c1) : B("AccentBrush")) : B("SurfaceBrush"),
            BorderBrush = color is { } c2 ? new SolidColorBrush(c2) : B(on ? "AccentBrush" : "BorderBrush"),
            BorderThickness = new Thickness(face ? 2 : 1),
            ToolTip = Loc.T(t),
            Child = new TextBlock
            {
                Text = t is "Back" or "Start" or "Guide" or "None" ? Loc.T(t) : ShortTarget(t), FontSize = face ? 15 : 12.5, FontWeight = FontWeights.Bold,
                Foreground = on ? (face ? Brushes.Black : B("OnAccentBrush")) : color is { } c3 ? new SolidColorBrush(c3) : B("TextBrush"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        b.MouseEnter += (_, _) => { if (!on) b.Background = B("SurfaceHoverBrush"); };
        b.MouseLeave += (_, _) => { if (!on) b.Background = B("SurfaceBrush"); };
        b.MouseLeftButtonUp += (_, _) =>
        {
            if (t == def) p.Remap.Remove(name); else p.Remap[name] = t;
            Changed();
            BuildButtons(p);
        };
        return b;
    }
}
