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
    /// <summary>The drawing being shown: "ps5", "ps4" or "xbox" (null: the connected controller's, else PS5).</summary>
    string _layout;

    /// <summary>
    /// One drawing: the shell, its colours, and where each button sits. On the Xbox drawing each PlayStation button
    /// sits where its Xbox twin is (Cross on A's spot, Share on View, the touchpad press on the Share button).
    /// </summary>
    sealed record Layout(string Key, string Name, string Shell, uint[] Tone, string Touch, Point TouchLabel, Point Dpad, Point Face, double FaceGap,
        Point L3, Point R3, Point Ps, double PsSize, Point Share, Point Options, Point? Mute, bool Edge, bool Xbox, Point ShareButton);

    static readonly Layout[] Layouts =
    {
        new("ps5", "PS5",
            "M 150 74 C 180 58 228 56 262 60 L 338 60 C 372 56 420 58 450 74 C 498 84 530 108 549 156 C 571 214 590 284 566 318 C 548 343 506 340 488 314 C 468 286 452 256 428 243 C 396 230 204 230 172 243 C 148 256 132 286 112 314 C 94 340 52 343 34 318 C 10 284 29 214 51 156 C 70 108 102 84 150 74 Z",
            new uint[] { 0x3b3850, 0x262335, 0x16141f },
            "M 222 58 L 378 58 C 386 58 390 63 388 71 L 376 132 C 374 140 368 144 360 144 L 240 144 C 232 144 226 140 224 132 L 212 71 C 210 63 214 58 222 58 Z", new(300, 101),
            new(134, 136), new(466, 136), 30, new(230, 196), new(370, 196), new(300, 204), 20, new(200, 86), new(400, 86), new Point(300, 224), true, false, default),
        new("ps4", "PS4",
            "M 140 70 C 170 60 220 58 250 60 L 350 60 C 380 58 430 60 460 70 C 505 80 532 104 548 150 C 566 204 584 270 570 308 C 558 336 520 340 500 318 C 480 296 462 266 440 250 C 410 234 190 234 160 250 C 138 266 120 296 100 318 C 80 340 42 336 30 308 C 16 270 34 204 52 150 C 68 104 95 80 140 70 Z",
            new uint[] { 0x2e2c3a, 0x1c1a26, 0x0f0e15 },
            "M 226 64 L 374 64 C 378 64 380 66 380 70 L 372 132 C 371 138 367 140 362 140 L 238 140 C 233 140 229 138 228 132 L 220 70 C 220 66 222 64 226 64 Z", new(300, 102),
            new(134, 136), new(466, 136), 30, new(226, 190), new(374, 190), new(300, 170), 22, new(208, 80), new(392, 80), null, false, false, default),
        new("xbox", "Xbox",
            "M 160 70 C 200 58 250 62 270 70 L 330 70 C 350 62 400 58 440 70 C 500 82 530 110 548 160 C 566 212 584 276 562 312 C 544 340 504 336 484 310 C 466 288 450 262 428 250 C 400 238 200 238 172 250 C 150 262 134 288 116 310 C 96 336 56 340 38 312 C 16 276 34 212 52 160 C 70 110 100 82 160 70 Z",
            new uint[] { 0x3a3a40, 0x24242a, 0x141418 },
            null, default,
            new(226, 196), new(452, 132), 28, new(148, 132), new(374, 196), new(300, 98), 26, new(258, 130), new(342, 130), null, false, true, new(300, 152)),
    };

    /// <summary>What to call a button on the Xbox drawing.</summary>
    static readonly Dictionary<string, string> XboxNames = new()
    {
        ["Cross"] = "A button", ["Circle"] = "B button", ["Square"] = "X button", ["Triangle"] = "Y button", ["L1"] = "LB", ["R1"] = "RB",
        ["L3"] = "Left stick press", ["R3"] = "Right stick press", ["Share"] = "View", ["Options"] = "Menu", ["PS"] = "Xbox button", ["Touchpad"] = "Share button",
        ["Up"] = "D-pad up", ["Down"] = "D-pad down", ["Left"] = "D-pad left", ["Right"] = "D-pad right",
    };

    Layout Current()
    {
        if (_layout == null)
        {
            // Start on the controller that's plugged in.
            var pad = PadService.Snapshot().FirstOrDefault();
            _layout = pad?.Info.Kind == PadKind.DualShock4 ? "ps4" : "ps5";
        }
        return Layouts.FirstOrDefault(l => l.Key == _layout) ?? Layouts[0];
    }

    /// <summary>Where one button is drawn, and how.</summary>
    sealed record SpotSpec(string Kind, Point C, double R = 0, double W = 0, double H = 0, double Rot = 0, Point At = default, bool Stick = false, bool Guide = false, bool Small = false);

    static IEnumerable<(string Name, SpotSpec S)> SpotsOf(Layout l)
    {
        double g = l.FaceGap;
        yield return ("L1", new("l1", new(134, 44)));
        yield return ("R1", new("r1", new(466, 44)));
        yield return ("Triangle", new("circle", new(l.Face.X, l.Face.Y - g), 15));
        yield return ("Cross", new("circle", new(l.Face.X, l.Face.Y + g), 15));
        yield return ("Square", new("circle", new(l.Face.X - g, l.Face.Y), 15));
        yield return ("Circle", new("circle", new(l.Face.X + g, l.Face.Y), 15));
        foreach (var (n, rot, ox, oy) in new[] { ("Up", 0.0, 0.0, -22.0), ("Right", 90, 22, 0), ("Down", 180, 0, 22), ("Left", 270, -22, 0) })
            yield return (n, new("arrow", new(l.Dpad.X + ox, l.Dpad.Y + oy), Rot: rot, At: l.Dpad));
        yield return ("L3", new("circle", l.L3, 23, Stick: true));
        yield return ("R3", new("circle", l.R3, 23, Stick: true));
        yield return ("PS", new("circle", l.Ps, l.PsSize / 2, Guide: l.Xbox));
        yield return ("Share", l.Xbox ? new("circle", l.Share, 7, Small: true) : new("pill", l.Share, W: 9, H: 24));
        yield return ("Options", l.Xbox ? new("circle", l.Options, 7, Small: true) : new("pill", l.Options, W: 9, H: 24));
        yield return ("Touchpad", l.Touch != null ? new("touch", l.TouchLabel) : new("pill", l.ShareButton, W: 16, H: 8, Small: true));
        if (l.Mute is { } m) yield return ("Mute", new("pill", m, W: 20, H: 6));
    }

    // Shared art: the shoulders and one d-pad arrow (drawn round the d-pad's middle, pointing up).
    const string L1Path = "M 92 46 C 110 34 150 30 176 36 C 182 38 182 48 176 50 C 150 46 116 50 96 60 C 88 62 84 50 92 46 Z";
    const string R1Path = "M 508 46 C 490 34 450 30 424 36 C 418 38 418 48 424 50 C 450 46 484 50 504 60 C 512 62 516 50 508 46 Z";
    const string ArrowPath = "M -9 -32 L 9 -32 C 12 -32 13 -30 13 -28 L 13 -20 L 0 -8 L -13 -20 L -13 -28 C -13 -30 -12 -32 -9 -32 Z";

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
        var l = Current();
        if (_pick == "Mute" && l.Mute == null || EdgeOnly.Contains(_pick) && !l.Edge) _pick = null;
        var left = new StackPanel();
        // Which controller to draw: PS5, PS4 or Xbox (the same buttons, drawn where they are on each).
        var switcher = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var each in Layouts)
        {
            var chip = new RadioButton { Style = Res<Style>("Chip"), Content = each.Name, GroupName = "pad-layout", IsChecked = each == l, Margin = new Thickness(0, 0, 6, 0) };
            var key = each.Key;
            chip.Checked += (_, _) => { if (_layout == key) return; _layout = key; Dispatcher.BeginInvoke(() => BuildButtons(p)); };
            switcher.Children.Add(chip);
        }
        left.Children.Add(switcher);
        left.Children.Add(Drawing(p, l));
        if (l.Edge) left.Children.Add(BackButtons(p));
        row.Children.Add(left);
        var picker = Picker(p);
        Grid.SetColumn(picker, 2);
        row.Children.Add(picker);
        _buttons.Children.Add(row);
    }

    static System.Windows.Shapes.Path Shape(string data, Brush fill, Brush stroke = null, double thick = 1) =>
        new() { Data = Geometry.Parse(data), Fill = fill, Stroke = stroke, StrokeThickness = thick };

    FrameworkElement Drawing(PadProfile p, Layout l)
    {
        var c = new Canvas { Width = CW, Height = CH, Margin = new Thickness(0, -6, 0, 0) };
        // Triggers behind the shoulders: they stay triggers (their pull goes through as it is), so not clickable.
        foreach (var (x, label) in new[] { (132.0, l.Xbox ? "LT" : "L2 → LT"), (468.0, l.Xbox ? "RT" : "R2 → RT") })
        {
            var t = Shape(FormattableString.Invariant($"M {x - 44} 40 C {x - 40} 18 {x + 40} 12 {x + 44} 30 L {x + 40} 42 L {x - 40} 46 Z"), ShoulderFill, Edge);
            t.Opacity = 0.85;
            t.ToolTip = Loc.T("Triggers stay triggers");
            c.Children.Add(t);
            c.Children.Add(Label(label, x, 28, 9.5, new SolidColorBrush(Hex(0x8d87ab))));
        }
        // The shell, with its shadow, a light from above, and an edge.
        var shell = Shape(l.Shell, Linear((0, Hex(l.Tone[0])), (0.55, Hex(l.Tone[1])), (1, Hex(l.Tone[2]))));
        shell.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 10, Direction = 270, Opacity = 0.55, Color = Colors.Black };
        c.Children.Add(shell);
        var rim = Shape(l.Shell, RimFill, new SolidColorBrush(Hex(0xffffff, 56)), 1.2);
        rim.Opacity = 0.5;
        c.Children.Add(rim);

        // Each controller's own details.
        var light = PadProfile.Color(p.Light) is { } lc && (lc.R | lc.G | lc.B) != 0 ? Color.FromRgb(lc.R, lc.G, lc.B) : Hex(0x8b6cff);
        if (l.Key == "ps5")
        {
            c.Children.Add(Shape("M 214 64 L 386 64 C 404 104 430 150 444 196 C 450 222 438 238 414 238 L 186 238 C 162 238 150 222 156 196 C 170 150 196 104 214 64 Z", PlateFill, new SolidColorBrush(Hex(0x000000, 150))));
            Glow(c, light, (210, 72, 222, 138), (390, 72, 378, 138));      // light strips beside the touchpad
            for (int i = 0; i < 9; i++) Put(c, new Ellipse { Width = 1.8, Height = 1.8, Fill = new SolidColorBrush(Hex(0x2c2a3a)) }, 284 + i * 4, 158);
        }
        else if (l.Key == "ps4")
        {
            Glow(c, light, (240, 57, 360, 57));                            // the lightbar along the top
            Put(c, new Ellipse { Width = 80, Height = 80, Fill = WellFill, Opacity = 0.8 }, l.Dpad.X, l.Dpad.Y);
            Put(c, new Ellipse { Width = 88, Height = 88, Fill = WellFill, Opacity = 0.8 }, l.Face.X, l.Face.Y);
            for (int i = 0; i < 7; i++)
            {
                var slot = new Rectangle { Width = 1.6, Height = 10, RadiusX = 0.8, RadiusY = 0.8, Fill = new SolidColorBrush(Hex(0x2a2836)) };
                Canvas.SetLeft(slot, 285 + i * 5); Canvas.SetTop(slot, 210);
                c.Children.Add(slot);
            }
        }
        else
        {
            Put(c, new Ellipse { Width = 40, Height = 40, Fill = WellFill }, l.Ps.X, l.Ps.Y);
            Put(c, new Ellipse { Width = 72, Height = 72, Fill = WellFill, Opacity = 0.8 }, l.Dpad.X, l.Dpad.Y);
        }
        foreach (var at in new[] { l.L3, l.R3 }) Put(c, new Ellipse { Width = 66, Height = 66, Fill = WellFill, Stroke = new SolidColorBrush(Hex(0xffffff, 15)) }, at.X, at.Y);
        foreach (var (name, spot) in SpotsOf(l)) Spot(c, p, l, name, spot);
        return c;
    }

    /// <summary>A glowing light strip (each as x1, y1, x2, y2), in the lightbar's colour.</summary>
    static void Glow(Canvas c, Color light, params (double X1, double Y1, double X2, double Y2)[] strips)
    {
        var core = Color.FromRgb((byte)((light.R + 255) / 2), (byte)((light.G + 255) / 2), (byte)((light.B + 255) / 2));
        foreach (var (x1, y1, x2, y2) in strips)
        {
            c.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = new SolidColorBrush(light), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 7 }, Opacity = 0.9 });
            c.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = new SolidColorBrush(core), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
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
    void Spot(Canvas c, PadProfile p, Layout l, string name, SpotSpec s)
    {
        string target = PadMapper.TargetOf(p, name, Usual(name));
        bool changed = p.Remap.ContainsKey(name), picked = _pick == name;
        Shape shape;
        Brush fill = CapFill, hover = CapHover;
        double tx = s.C.X, ty = s.C.Y, size = 12.5;
        switch (s.Kind)
        {
            case "l1" or "r1":
                shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(s.Kind == "l1" ? L1Path : R1Path) };
                (fill, hover) = (ShoulderFill, ShoulderHover);
                break;
            case "touch":
                shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(l.Touch) };
                (fill, hover) = (TouchFill, TouchHover);
                break;
            case "arrow":
                var tg = new TransformGroup();
                tg.Children.Add(new RotateTransform(s.Rot));
                tg.Children.Add(new TranslateTransform(s.At.X, s.At.Y));
                shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(ArrowPath), RenderTransform = tg };
                break;
            case "pill":
                shape = new Rectangle { Width = s.W, Height = s.H, RadiusX = Math.Min(s.W, s.H) / 2, RadiusY = Math.Min(s.W, s.H) / 2 };
                Canvas.SetLeft(shape, s.C.X - s.W / 2); Canvas.SetTop(shape, s.C.Y - s.H / 2);
                break;
            default:
                shape = new Ellipse { Width = s.R * 2, Height = s.R * 2 };
                Canvas.SetLeft(shape, s.C.X - s.R); Canvas.SetTop(shape, s.C.Y - s.R);
                if (s.Stick) { (fill, hover) = (StickFill, StickHover); size = 13; }
                break;
        }
        shape.Fill = fill;
        shape.Stroke = picked ? PickedEdge : changed ? ChangedEdge : Edge;
        shape.StrokeThickness = picked ? 2.6 : changed ? 1.8 : 1;
        shape.Cursor = Cursors.Hand;
        string shown = l.Xbox && XboxNames.TryGetValue(name, out var xn) ? xn : name;
        shape.ToolTip = Loc.F("{0}: games get {1}", Loc.T(shown), Loc.T(target));
        shape.Effect = picked
            ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 16, Color = Hex(0x8b6cff), Opacity = 1 }
            : new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1.6, Direction = 270, BlurRadius = 4, Color = Colors.Black, Opacity = 0.7 };
        shape.MouseEnter += (_, _) => shape.Fill = hover;
        shape.MouseLeave += (_, _) => shape.Fill = fill;
        shape.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
        c.Children.Add(shape);
        if (s.Stick) Put(c, new Ellipse { Width = s.R * 2 - 12, Height = s.R * 2 - 12, Stroke = new SolidColorBrush(Hex(0xffffff, 18)), StrokeThickness = 2, IsHitTestVisible = false }, s.C.X, s.C.Y);
        if (s.Guide) Put(c, new Ellipse { Width = s.R * 2 + 6, Height = s.R * 2 + 6, Stroke = new SolidColorBrush(Hex(0xffffff, 90)), StrokeThickness = 1.2, IsHitTestVisible = false }, s.C.X, s.C.Y);

        // What games get: on the button, or beside it for the thin and tiny ones. Mute says nothing while it does nothing.
        if (name == "Mute" && target == "None") return;
        bool outside = false;
        if (s.Kind == "pill" && !s.Small && name != "Mute") { outside = true; ty = s.C.Y - s.H / 2 - 10; size = 10.5; }
        if (s.Small) { outside = true; size = 10.5; ty = s.C.Y + (name == "Touchpad" ? 14 : -17); }
        if (name == "Mute") { outside = true; tx = s.C.X + 22; size = 10.5; }
        if (s.Kind is "l1" or "r1") ty = 44;
        string text = s.Kind == "touch" ? Loc.T("Touchpad") + "  →  " + ShortTarget(target) : ShortTarget(target);
        var color = XboxColor(target) is { } col ? new SolidColorBrush(col) : B(target == "None" ? "TextFaintBrush" : "TextBrush");
        c.Children.Add(Label(text, tx, ty, size, color));
        if (outside)
        {
            // The label is clickable too (the button itself is small).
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
        if (Current().Xbox && XboxNames.TryGetValue(name, out var xboxName))
        {
            sp.Children.Add(new TextBlock { Text = Loc.T(xboxName), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.F("{0} on a PlayStation controller", Loc.T(name)), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
        }
        else
        {
            head.Children.Add(new TextBlock { Text = Glyph(name), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            if (Glyph(name) != name) head.Children.Add(new TextBlock { Text = "  " + Loc.T(name), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(head);
        }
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
