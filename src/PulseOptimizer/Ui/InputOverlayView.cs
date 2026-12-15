using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// Draws the input overlay: the left of a keyboard plus a mouse, or an Xbox or PlayStation controller, with what's
/// held lit up. The same drawing is shown over the clip player and burned into exported copies.
/// </summary>
public sealed class InputOverlayView : FrameworkElement
{
    InputFrame _frame;
    string _kind = "kbm";

    public InputFrame Frame { get => _frame; set { if (ReferenceEquals(_frame, value)) return; _frame = value; InvalidateVisual(); } }
    /// <summary>"kbm", "xbox" or "ps".</summary>
    public string Kind { get => _kind; set { _kind = value ?? "kbm"; InvalidateMeasure(); InvalidateVisual(); } }

    /// <summary>How tall the overlay is, as a share of the picture's height (on screen and in exported copies), at the chosen size.</summary>
    public static double Share => 0.17 * SizeScale;

    /// <summary>"S", "M" or "L" (Clips settings): 75%, 100% or 130% of the normal size.</summary>
    public static string OverlaySize { get; set; } = "M";
    static double SizeScale => OverlaySize switch { "S" => 0.75, "L" => 1.3, _ => 1.0 };

    /// <summary>
    /// Which keys the keyboard part shows (Clips settings): "compact" (Q W E R, Shift A S D F, Ctrl C Space: the keys
    /// shooters use), "full" (the left of the keyboard, Esc to B) or "minimal" (W A S D and Space). Every layout records
    /// the same keys, so a clip can be shown in any of them.
    /// </summary>
    public static string Layout { get; set; } = "compact";

    public static Size BaseSize(string kind)
    {
        if (kind != "kbm") return new Size(330, 286);
        var (w, h) = KeyboardSize(RowsFor(Layout));
        return new Size(Pad + w + Gap + MouseW + Pad, Pad + Math.Max(h, MouseH) + Pad);
    }

    protected override Size MeasureOverride(Size available) => BaseSize(_kind);

    // ───────── palette ─────────

    /// <summary>
    /// One look for the overlay: the panel behind it, keys at rest, and keys being pressed. A pressed key always differs
    /// in brightness, not just colour, so it reads at a glance over any game. <paramref name="Glow"/>: a soft light
    /// around pressed keys (null = none).
    /// </summary>
    public sealed record OverlayTheme(string Id, string Name, Brush Plate, Pen PlateEdge, Brush KeyFill, Pen KeyEdge, Brush KeyText, Brush Lit, Pen LitEdge, Brush LitText, Color? Glow = null);

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    static Brush B(uint argb) => Frozen(new SolidColorBrush(C(argb)));
    static Pen P(uint argb, double w = 1) => FrozenPen(new SolidColorBrush(C(argb)), w);

    /// <summary>The overlay looks people can pick (Clips settings). Modelled on current stream and esports input overlays.</summary>
    public static readonly OverlayTheme[] Themes =
    {
        // Frosted dark keys, white when pressed: the default, reads over anything.
        new("glass", "Glass", Brushes.Transparent, null, B(0x8C121216), P(0x24FFFFFF), B(0xE6E6E6EA), B(0xEBFFFFFF), P(0xFFFFFFFF), B(0xFF0B0B0F)),
        // A soft dark panel behind everything.
        new("dark", "Dark", B(0x99090A0E), P(0x1FFFFFFF), B(0x662A2D36), P(0x2EFFFFFF), B(0xD9FFFFFF), B(0xFFF2F4F8), P(0xFFFFFFFF), B(0xFF0B0C10)),
        // Cyan keys that glow when pressed.
        new("neon", "Neon", Brushes.Transparent, null, B(0x990A0A0E), P(0x5900E5FF), B(0xFF9AA3AD), B(0xFF00E5FF), P(0xFF8CF4FF, 1.2), B(0xFF001014), C(0xFF00E5FF)),
        // Vanta's own violet.
        new("vanta", "Vanta", Brushes.Transparent, null, B(0xB3151821), P(0x33FFFFFF), B(0xFFC9CBD6), Frozen(new LinearGradientBrush(C(0xFF8B6CFF), C(0xFF5B3CF0), 90)), P(0xFFB8A6FF, 1.2), B(0xFFFFFFFF), C(0xFF7C5CFF)),
        // Black and yellow, for the best readability.
        new("contrast", "High contrast", Brushes.Transparent, null, B(0xD9000000), P(0xFFFFFFFF, 1.6), B(0xFFFFFFFF), B(0xFFFFD400), P(0xFFFFFFFF, 1.6), B(0xFF000000)),
        // Light keys, for bright games.
        new("light", "Light", B(0xB3F4F5F8), P(0x33000000), B(0xE6FFFFFF), P(0x26000000), B(0xFF20232B), B(0xFF5B8CFF), P(0xFF3B6CEF), B(0xFFFFFFFF)),
        // Outlines only: pressed keys fill in.
        new("outline", "Outline", Brushes.Transparent, null, Brushes.Transparent, P(0xB3FFFFFF, 1.4), B(0xE6FFFFFF), B(0xFFFFFFFF), P(0xFFFFFFFF, 1.4), B(0xFF0B0C10)),
    };

    public static OverlayTheme ThemeFor(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];

    OverlayTheme _theme = Themes[0];
    /// <summary>The look's id ("glass", "dark", "neon", "vanta", "contrast", "light", "outline").</summary>
    public string Theme { get => _theme.Id; set { _theme = ThemeFor(value); InvalidateVisual(); } }

    Brush Plate => _theme.Plate; Pen PlateEdge => _theme.PlateEdge;
    Brush KeyFill => _theme.KeyFill; Pen KeyEdge => _theme.KeyEdge; Brush KeyText => _theme.KeyText;
    Brush Lit => _theme.Lit; Pen LitEdge => _theme.LitEdge; Brush LitText => _theme.LitText;
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    static Pen FrozenPen(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        if (_kind == "kbm") DrawKeyboardAndMouse(dc); else DrawController(dc, _kind == "ps");
    }

    // ───────── keyboard + mouse ─────────

    const double U = 30, G = 4, Pad = 10, Gap = 12, MouseW = 64, MouseH = 104, Split = 42, Radius = 7;
    // Each row: (label, virtual key, width in key units); vk -1 = an empty space. Labels in capitals, 5 letters at most.
    static readonly (string L, int Vk, double W)[][] Full =
    {
        new[] { ("ESC", 0x1B, 1.3), ("1", 0x31, 1), ("2", 0x32, 1), ("3", 0x33, 1), ("4", 0x34, 1), ("5", 0x35, 1) },
        new[] { ("TAB", 0x09, 1.3), ("Q", 0x51, 1), ("W", 0x57, 1), ("E", 0x45, 1), ("R", 0x52, 1), ("T", 0x54, 1) },
        new[] { ("SHIFT", 0x10, 1.6), ("A", 0x41, 1), ("S", 0x53, 1), ("D", 0x44, 1), ("F", 0x46, 1), ("G", 0x47, 1) },
        new[] { ("CTRL", 0x11, 1.3), ("Z", 0x5A, 1), ("X", 0x58, 1), ("C", 0x43, 1), ("V", 0x56, 1), ("B", 0x42, 1) },
        new[] { ("ALT", 0x12, 1.3), ("SPACE", 0x20, 4.7) },
    };
    static readonly (string L, int Vk, double W)[][] Compact =
    {
        new[] { ("", -1, 1.6), ("Q", 0x51, 1), ("W", 0x57, 1), ("E", 0x45, 1), ("R", 0x52, 1) },
        new[] { ("SHIFT", 0x10, 1.6), ("A", 0x41, 1), ("S", 0x53, 1), ("D", 0x44, 1), ("F", 0x46, 1) },
        new[] { ("CTRL", 0x11, 1.6), ("C", 0x43, 1), ("SPACE", 0x20, 3.2) },
    };
    static readonly (string L, int Vk, double W)[][] Minimal =
    {
        new[] { ("", -1, 1.0), ("W", 0x57, 1.0) },
        new[] { ("A", 0x41, 1.0), ("S", 0x53, 1.0), ("D", 0x44, 1.0) },
        new[] { ("SPACE", 0x20, 3.27) },
    };

    internal static (string L, int Vk, double W)[][] RowsFor(string layout) => layout switch { "full" => Full, "minimal" => Minimal, _ => Compact };

    static (double W, double H) KeyboardSize((string L, int Vk, double W)[][] rows) =>
        (rows.Max(r => r.Sum(k => k.W * U) + (r.Length - 1) * G), rows.Length * U + (rows.Length - 1) * G);

    void DrawKeyboardAndMouse(DrawingContext dc)
    {
        var size = BaseSize("kbm");
        var rows = RowsFor(Layout);
        var (kbW, kbH) = KeyboardSize(rows);
        if (Plate != Brushes.Transparent) dc.DrawRoundedRectangle(Plate, PlateEdge, new Rect(0, 0, size.Width, size.Height), 14, 14);
        var held = new HashSet<int>(_frame?.Keys ?? Array.Empty<int>());
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double top = Pad + (size.Height - 2 * Pad - kbH) / 2;
        for (int r = 0; r < rows.Length; r++)
        {
            double x = Pad, y = top + r * (U + G);
            foreach (var (label, vk, w) in rows[r])
            {
                var rect = new Rect(x, y, w * U, U);
                x += w * U + G;
                if (vk < 0) continue;
                Key(dc, rect, label, held.Contains(vk), dip);
            }
        }
        DrawMouse(dc, Pad + kbW + Gap, (size.Height - MouseH) / 2, (MouseButton)(_frame?.Mouse ?? 0));
    }

    /// <summary>
    /// One key. At rest: the theme's keycap with a thin dark rim underneath, so it stays readable over bright maps.
    /// Pressed: lit, sunk 1.5 px with its label, and a soft glow on themes that have one.
    /// </summary>
    void Key(DrawingContext dc, Rect rect, string label, bool on, double dip)
    {
        if (on && _theme.Glow is Color glow)
            for (int i = 3; i >= 1; i--)
            {
                var halo = new SolidColorBrush(Color.FromArgb((byte)(26 * (4 - i)), glow.R, glow.G, glow.B));
                double g = i * 2.5;
                dc.DrawRoundedRectangle(halo, null, new Rect(rect.X - g, rect.Y - g + 1.5, rect.Width + 2 * g, rect.Height + 2 * g), Radius + g, Radius + g);
            }
        if (!on && KeyFill != Brushes.Transparent) dc.DrawRoundedRectangle(Rim, null, new Rect(rect.X, rect.Y + 1.5, rect.Width, rect.Height), Radius, Radius);
        var cap = on ? new Rect(rect.X, rect.Y + 1.5, rect.Width, rect.Height) : rect;
        dc.DrawRoundedRectangle(on ? Lit : KeyFill, on ? LitEdge : KeyEdge, cap, Radius, Radius);
        if (label.Length == 0) return;
        var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, label.Length > 1 ? 9 : 13, on ? LitText : KeyText, dip);
        dc.DrawText(ft, new Point(cap.X + (cap.Width - ft.Width) / 2, cap.Y + (cap.Height - ft.Height) / 2));
    }

    static readonly Brush Rim = B(0x66000000);
    static readonly Pen Seam = P(0x8C000000, 1.6);
    static Geometry Shape(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
    // A modern gaming mouse seen from above, 64 × 104: two buttons split down the middle, a curved seam where they meet the palm.
    static readonly Geometry MouseBody = Shape("M32 0 C51 0 64 13 64 38 L64 68 C64 92 50 104 32 104 C14 104 0 92 0 68 L0 38 C0 13 13 0 32 0 Z");
    static readonly Geometry LeftButton = Shape("M-2 -2 H31 V40 C20 42 8 44 -2 46 Z");
    static readonly Geometry RightButton = Shape("M33 -2 H66 V46 C56 44 44 42 33 40 Z");
    static readonly Geometry ButtonSeam = Shape("M0 46 C12 43 22 40 32 40 C42 40 52 43 64 46");
    static readonly Geometry ChevronUp = Shape("M28.5 7 L32 3.5 L35.5 7"), ChevronDown = Shape("M28.5 33 L32 36.5 L35.5 33");

    void DrawMouse(DrawingContext dc, double x, double y, MouseButton m)
    {
        bool On(MouseButton b) => m.HasFlag(b);
        var seam = Plate == Brushes.Transparent ? KeyEdge : Seam;
        dc.PushTransform(new TranslateTransform(x, y));
        if (KeyFill != Brushes.Transparent) { dc.PushTransform(new TranslateTransform(0, 1.5)); dc.DrawGeometry(Rim, null, MouseBody); dc.Pop(); }
        dc.DrawGeometry(KeyFill, KeyEdge, MouseBody);
        dc.PushClip(MouseBody);
        if (On(MouseButton.Left)) dc.DrawGeometry(Lit, null, LeftButton);
        if (On(MouseButton.Right)) dc.DrawGeometry(Lit, null, RightButton);
        dc.Pop();
        dc.DrawLine(seam, new Point(MouseW / 2, 1), new Point(MouseW / 2, Split - 2));
        dc.DrawGeometry(null, seam, ButtonSeam);
        // Wheel: lit when clicked or scrolled, with an arrow showing which way it turned.
        bool up = On(MouseButton.WheelUp), down = On(MouseButton.WheelDown), wheel = On(MouseButton.Middle) || up || down;
        dc.DrawRoundedRectangle(wheel ? Lit : WheelWell, wheel ? LitEdge : KeyEdge, new Rect(27.5, 10, 9, 20), 4.5, 4.5);
        if (!wheel) for (int i = 0; i < 4; i++) dc.DrawLine(Grip, new Point(30, 14 + i * 4), new Point(34, 14 + i * 4));
        if (up) dc.DrawGeometry(null, Arrow(), ChevronUp);
        if (down) dc.DrawGeometry(null, Arrow(), ChevronDown);
        // Side buttons on the left edge.
        dc.DrawRoundedRectangle(On(MouseButton.Forward) ? Lit : KeyFill, On(MouseButton.Forward) ? LitEdge : KeyEdge, new Rect(-2.5, Split + 8, 5, 15), 2.5, 2.5);
        dc.DrawRoundedRectangle(On(MouseButton.Back) ? Lit : KeyFill, On(MouseButton.Back) ? LitEdge : KeyEdge, new Rect(-2.5, Split + 26, 5, 15), 2.5, 2.5);
        dc.Pop();
    }

    Pen Arrow() => FrozenPen(Lit, 2);

    static readonly Brush WheelWell = B(0xD90B0D12);
    static readonly Pen Grip = P(0x40FFFFFF);

    // ───────── controller ─────────

    // The controllers are the Controller page's own drawings (PadArt): a DualSense and an Xbox controller, no logos.
    // Pressed buttons light up in the overlay look's colour; the sticks move; the triggers fill as they're pulled.

    /// <summary>The clips' button bits → the drawing's button names.</summary>
    static readonly (PadButton Bit, string Spot)[] SpotOf =
    {
        (PadButton.South, "Cross"), (PadButton.East, "Circle"), (PadButton.West, "Square"), (PadButton.North, "Triangle"),
        (PadButton.LeftBumper, "L1"), (PadButton.RightBumper, "R1"), (PadButton.Back, "Share"), (PadButton.Start, "Options"),
        (PadButton.Home, "PS"), (PadButton.Touchpad, "Touchpad"), (PadButton.Up, "Up"), (PadButton.Down, "Down"),
        (PadButton.Left, "Left"), (PadButton.Right, "Right"),
    };

    static readonly Brush Shadow = B(0x52000000);

    /// <summary>
    /// A thumbstick pushed to (x, y) (each −100…100): the ring under the cap shifts a little and the cap a lot, so it
    /// reads as a tilt; a lit arc on the rim points the way it's pushed and grows with how far; the cap lights only when
    /// the stick is clicked.
    /// </summary>
    static void Stick(DrawingContext dc, PadArtModel.Spot spot, int x, int y, bool clicked, Brush lit, Pen litEdge)
    {
        var mid = spot.Middle;
        double rim = spot.Geo.Bounds.Width / 2;
        double dx = Math.Clamp(x / 100.0, -1, 1), dy = Math.Clamp(-y / 100.0, -1, 1);
        double mag = Math.Min(1, Math.Sqrt(dx * dx + dy * dy));
        dc.DrawGeometry(spot.Fill, spot.Stroke, spot.Geo);
        var pieces = spot.Extra.Where(a => !a.Glow).ToList();
        // The dish under the cap, then the cap: they travel 35% and 100% of the way.
        const double travel = 13;
        for (int i = 0; i < pieces.Count; i++)
        {
            var a = pieces[i];
            bool cap = i == pieces.Count - 1;
            double k = cap ? 1 : 0.35;
            dc.PushTransform(new TranslateTransform(dx * travel * k, dy * travel * k));
            if (cap)
            {
                dc.DrawGeometry(clicked ? lit : a.Fill, clicked ? litEdge : a.Stroke, a.Geo);
                if (!clicked && mag > 0.15)
                {
                    // The cap's edge catches the light on the side it leans to.
                    var edge = new Pen(lit, 2.2) { DashCap = PenLineCap.Round };
                    dc.PushOpacity(0.35 + 0.65 * mag);
                    dc.DrawGeometry(null, edge, Arc(mid, a.Geo.Bounds.Width / 2 - 1, Math.Atan2(dy, dx), 0.9 + 0.6 * mag));
                    dc.Pop();
                }
            }
            else dc.DrawGeometry(a.Fill, a.Stroke, a.Geo);
            dc.Pop();
        }
        if (mag > 0.15)
        {
            // Where it's pushed: an arc on the rim, longer the further it goes.
            var pen = new Pen(lit, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.PushOpacity(0.45 + 0.55 * mag);
            dc.DrawGeometry(null, pen, Arc(mid, rim - 3, Math.Atan2(dy, dx), 0.5 + 1.1 * mag));
            dc.Pop();
        }
    }

    /// <summary>An arc round <paramref name="c"/>, centred on <paramref name="angle"/> (radians), <paramref name="sweep"/> wide.</summary>
    static Geometry Arc(Point c, double r, double angle, double sweep)
    {
        Point At(double a) => new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        var fig = new PathFigure { StartPoint = At(angle - sweep / 2), IsClosed = false };
        fig.Segments.Add(new ArcSegment(At(angle + sweep / 2), new Size(r, r), 0, sweep > Math.PI, SweepDirection.Clockwise, true));
        var g = new PathGeometry(new[] { fig });
        g.Freeze();
        return g;
    }

    void DrawController(DrawingContext dc, bool ps)
    {
        var art = PadArtModel.Get(ps ? "ps5" : "xbox");
        var p = (PadButton)(_frame?.Pad ?? 0);
        var st = _frame?.Sticks ?? new int[4];
        var tr = _frame?.Triggers ?? new int[2];
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var size = BaseSize(_kind);
        double k = size.Width / art.Width;
        if (Plate != Brushes.Transparent) dc.DrawRoundedRectangle(Plate, PlateEdge, new Rect(0, 0, size.Width, size.Height), 14, 14);
        dc.PushTransform(new ScaleTransform(k, k));

        // Lit buttons: the look's pressed colour (on the Dark look, a clean white).
        Brush lit = Lit; Pen litEdge = LitEdge; Brush litInk = LitText;

        void Piece(PadArtModel.Item a, bool on = false)
        {
            if (a.Glow) return;   // soft glows don't survive being shrunk onto a game; the bright line itself stays
            if (a.Text != null)
            {
                var ft = new FormattedText(a.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, a.Size, on ? litInk : a.Ink, dip);
                dc.DrawText(ft, new Point(a.At.X - ft.Width / 2, a.At.Y - ft.Height / 2));
                return;
            }
            if (a.Opacity < 1) dc.PushOpacity(a.Opacity);
            var stroke = on && a.Icon && a.Stroke != null ? FrozenPen(litInk, a.Stroke.Thickness) : a.Stroke;
            var fill = on && a.Icon && a.Fill != null ? litInk : a.Fill;
            dc.DrawGeometry(fill, stroke, a.Geo);
            if (a.Opacity < 1) dc.Pop();
        }

        // A soft shadow under it, so it sits on the game.
        dc.PushTransform(new TranslateTransform(0, 6));
        foreach (var a in art.Art.Take(3)) if (a.Fill != null && a.Trig == null) dc.DrawGeometry(Shadow, null, a.Geo);
        dc.Pop();

        foreach (var a in art.Art)
        {
            Piece(a);
            // Triggers fill from the bottom as they're pulled.
            if (a.Trig != null)
            {
                int pct = a.Trig == "L" ? tr[0] : tr[1];
                if (pct > 3)
                {
                    var r = a.Geo.Bounds;
                    double h = r.Height * Math.Min(100, pct) / 100.0;
                    dc.PushClip(a.Geo);
                    dc.DrawRectangle(lit, null, new Rect(r.X - 1, r.Bottom - h, r.Width + 2, h + 1));
                    dc.Pop();
                }
            }
        }

        foreach (var (name, spot) in art.Spots)
        {
            if (name is "L3" or "R3")
            {
                bool left = name == "L3";
                int x = left ? st[0] : st[2], y = left ? st[1] : st[3];
                bool clicked = (p & (left ? PadButton.LeftStick : PadButton.RightStick)) != 0;
                Stick(dc, spot, x, y, clicked, lit, litEdge);
                continue;
            }
            var bit = SpotOf.FirstOrDefault(s => s.Spot == name).Bit;
            bool on = bit != PadButton.None && (p & bit) != 0;
            dc.DrawGeometry(on ? lit : spot.Fill, on ? litEdge : spot.Stroke, spot.Geo);
            foreach (var a in spot.Extra) Piece(a, on);
        }
        dc.Pop();
    }

    // ───────── export ─────────

    /// <summary>The overlay for one frame as a picture, for burning into a clip. Call on the UI thread.</summary>
    public static BitmapSource Render(InputFrame frame, string kind, double scale, string theme = "dark")
    {
        var v = new InputOverlayView { Kind = kind, Frame = frame, Theme = theme };
        var size = BaseSize(kind);
        v.Measure(size);
        v.Arrange(new Rect(size));
        int w = (int)Math.Ceiling(size.Width * scale), h = (int)Math.Ceiling(size.Height * scale);
        // Rendering at a higher DPI scales the drawing up sharply (no blurry bitmap stretch).
        var bmp = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }
}
