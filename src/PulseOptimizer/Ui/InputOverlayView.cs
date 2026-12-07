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
        if (kind != "kbm") return new Size(330, 240);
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

    // Each controller drawn after its real shape (no logos), in the style of gamepadviewer: an Xbox One-style pad and
    // a DualShock-style pad.
    static readonly Geometry XboxBody = Shape("M165 54 C120 54 92 44 66 52 C44 59 38 82 34 110 C29 146 14 184 16 210 C18 232 36 240 54 232 C70 225 78 206 98 192 C116 180 140 182 165 182 C190 182 214 180 232 192 C252 206 260 225 276 232 C294 240 312 232 314 210 C316 184 301 146 296 110 C292 82 286 59 264 52 C238 44 210 54 165 54 Z"), XboxBand = Shape("M120 52 L210 52 L222 88 C222 92 218 94 214 94 L116 94 C112 94 108 92 108 88 Z");
    static readonly Geometry[] XboxShoulders = { Shape("M58 56 C64 48 80 44 104 44 L124 44 L120 54 C96 54 78 56 62 62 Z"), Shape("M272 56 C266 48 250 44 226 44 L206 44 L210 54 C234 54 252 56 268 62 Z"), Shape("M80 48 C78 26 82 8 94 3 C104 -1 112 3 113 10 L114 48 Z"), Shape("M250 48 C252 26 248 8 236 3 C226 -1 218 3 217 10 L216 48 Z") };
    static readonly Geometry PsBody = Shape("M165 46 C120 46 76 42 52 48 C30 54 22 74 20 98 C18 130 4 170 6 204 C8 228 26 240 46 236 C62 232 72 220 82 204 C96 182 126 174 165 174 C204 174 234 182 248 204 C258 220 268 232 284 236 C304 240 322 228 324 204 C326 170 312 130 310 98 C308 74 300 54 278 48 C254 42 210 46 165 46 Z"), PsTouchpad = Shape("M112 48 L218 48 L218 104 C218 110 214 113 208 113 L122 113 C116 113 112 110 112 104 Z");
    static readonly Geometry[] PsShoulders = { Shape("M40 50 C42 44 48 40 56 40 L92 40 C96 40 98 44 98 48 L98 52 L40 54 Z"), Shape("M290 50 C288 44 282 40 274 40 L238 40 C234 40 232 44 232 48 L232 52 L290 54 Z"), Shape("M46 42 L46 16 C46 5 56 0 66 0 C76 0 86 5 86 16 L86 42 Z"), Shape("M284 42 L284 16 C284 5 274 0 264 0 C254 0 244 5 244 16 L244 42 Z") };
    static readonly Brush Well = B(0xFF0E1016);

    /// <summary>The colours a controller is drawn in. The Dark look uses the real controllers' colours; other looks use theirs.</summary>
    sealed record PadPaint(Brush Body, Brush Accent, Brush Ring, Brush Well, Brush Key, Brush Button, Pen Edge, Brush Lit, Pen LitEdge, Brush LitText,
        Brush Cap, bool Real = false);

    /// <summary>Top-to-bottom shading, for moulded plastic.</summary>
    static Brush V(uint top, uint bottom) => Frozen(new LinearGradientBrush(C(top), C(bottom), 90));
    /// <summary>Round shading lit from the top left, for buttons, caps and wells.</summary>
    static Brush R(uint inner, uint outer)
    {
        var b = new RadialGradientBrush(C(inner), C(outer)) { GradientOrigin = new Point(0.38, 0.3), Center = new Point(0.45, 0.4), RadiusX = 0.65, RadiusY = 0.65 };
        return Frozen(b);
    }

    static readonly PadPaint RealPs = new(V(0xFFFBFBFC, 0xFFD6D7DB), V(0xFFE8434F, 0xFFAE2532), V(0xFFE6E7EA, 0xFFBCBEC3), R(0xFF2C2D33, 0xFF0B0C0E),
        V(0xFFE8434F, 0xFFAE2532), R(0xFF3A3B42, 0xFF15161A), null, B(0xFF5B8CFF), P(0xFF9DB8FF, 1.2), B(0xFFFFFFFF), R(0xFFF25563, 0xFFA92331), true);
    static readonly PadPaint RealXbox = new(V(0xFF26272B, 0xFF0C0D0F), V(0xFF323338, 0xFF17181B), R(0xFF404147, 0xFF1A1B1F), R(0xFF17181B, 0xFF040405),
        V(0xFF3C3D43, 0xFF1E1F23), R(0xFF2E2F35, 0xFF08080A), P(0x2EFFFFFF, 0.8), B(0xFFF2F4F8), P(0xFFFFFFFF), B(0xFF0B0C10), R(0xFF4C4D53, 0xFF222327), true);

    PadPaint Paint(bool ps)
    {
        if (_theme.Id == "dark") return ps ? RealPs : RealXbox;
        return new PadPaint(KeyFill, KeyFill, KeyFill, _theme.Plate == Brushes.Transparent && _theme.KeyFill == Brushes.Transparent ? Brushes.Transparent : Well,
            KeyFill, _theme.KeyFill == Brushes.Transparent ? Brushes.Transparent : Well, KeyEdge, Lit, LitEdge, LitText, KeyFill);
    }

    static readonly Brush Shadow = B(0x47000000);
    static readonly Pen Sheen = P(0x40FFFFFF, 1.2), Knurl = P(0x38FFFFFF, 0.7), GripDark = P(0x30000000, 0.7), IconPen = P(0xB3FFFFFF, 1);
    static readonly Brush TriggerLabel = B(0x8CFFFFFF), SmallLabel = B(0xFF2A2B30), HomeGlow = Frozen(new RadialGradientBrush(C(0x99FFFFFF), C(0x00FFFFFF)));

    void Label(DrawingContext dc, string text, Point center, double size, Brush ink, double dip)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, ink, dip);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    /// <summary>A soft shadow under the controller and a light catching its top edge, so it sits on the game instead of looking cut out.</summary>
    static void Depth(DrawingContext dc, Geometry body, bool under)
    {
        if (under)
        {
            dc.PushTransform(new TranslateTransform(0, 3.5));
            dc.DrawGeometry(Shadow, null, body);
            dc.Pop();
            return;
        }
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, 330, 78)));
        dc.DrawGeometry(null, Sheen, body);
        dc.Pop();
    }

    void DrawController(DrawingContext dc, bool ps)
    {
        var p = (PadButton)(_frame?.Pad ?? 0);
        var st = _frame?.Sticks ?? new int[4];
        var tr = _frame?.Triggers ?? new int[2];
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool On(PadButton b) => (p & b) != 0;
        var c = Paint(ps);
        Brush Fill(PadButton b, Brush rest) => On(b) ? c.Lit : rest;
        Pen Edge(PadButton b) => On(b) ? c.LitEdge : c.Edge;

        void Trig(Geometry g, int percent, Brush rest)
        {
            dc.DrawGeometry(rest, c.Edge, g);
            if (percent <= 3) return;
            var r = g.Bounds;
            double h = r.Height * Math.Min(100, percent) / 100.0;
            dc.PushClip(g);
            dc.DrawRectangle(c.Lit, null, new Rect(r.X - 1, r.Bottom - h, r.Width + 2, h + 1));
            dc.Pop();
        }

        if (ps)
        {
            var sh = PsShoulders;
            Trig(sh[2], tr[0], c.Accent);
            Trig(sh[3], tr[1], c.Accent);
            if (c.Real)
            {
                Label(dc, "L2", new Point(66, 18), 9, tr[0] > 50 ? c.LitText : TriggerLabel, dip);
                Label(dc, "R2", new Point(264, 18), 9, tr[1] > 50 ? c.LitText : TriggerLabel, dip);
                Depth(dc, PsBody, true);
            }
            dc.DrawGeometry(Fill(PadButton.LeftBumper, c.Ring), Edge(PadButton.LeftBumper), sh[0]);
            dc.DrawGeometry(Fill(PadButton.RightBumper, c.Ring), Edge(PadButton.RightBumper), sh[1]);
            dc.DrawGeometry(c.Body, c.Edge, PsBody);
            // Coloured grip ends.
            dc.PushClip(PsBody);
            dc.DrawRectangle(c.Accent, null, new Rect(0, 200, 330, 40));
            dc.Pop();
            if (c.Edge != null) dc.DrawGeometry(null, c.Edge, PsBody);
            if (c.Real) Depth(dc, PsBody, false);
            dc.DrawGeometry(Fill(PadButton.Touchpad, c.Accent), Edge(PadButton.Touchpad), PsTouchpad);
            dc.DrawEllipse(c.Well, c.Edge, new Point(62, 98), 40, 40);
            dc.DrawEllipse(c.Well, c.Edge, new Point(268, 98), 40, 40);
            if (c.Real)
            {
                Label(dc, "SHARE", new Point(98.5, 50), 5.5, SmallLabel, dip);
                Label(dc, "OPTIONS", new Point(231.5, 50), 5.5, SmallLabel, dip);
            }
            dc.DrawRoundedRectangle(Fill(PadButton.Back, c.Accent), Edge(PadButton.Back), new Rect(94, 56, 9, 17), 4.5, 4.5);
            dc.DrawRoundedRectangle(Fill(PadButton.Start, c.Accent), Edge(PadButton.Start), new Rect(227, 56, 9, 17), 4.5, 4.5);
            // Speaker grille.
            for (int row = 0; row < 3; row++)
                for (int i = -(3 - row); i <= 3 - row; i++) dc.DrawEllipse(c.Well, null, new Point(165 + i * 5, 120 + row * 4.5), 1.5, 1.5);
            dc.DrawEllipse(Fill(PadButton.Home, c.Well), Edge(PadButton.Home), new Point(165, 148), 9, 9);
            dc.DrawRoundedRectangle(c.Well, null, new Rect(152, 164, 26, 4), 2, 2);
            PadStick(dc, c, new Point(113, 146), st[0], st[1], On(PadButton.LeftStick), 31, 23, 19, true);
            PadStick(dc, c, new Point(217, 146), st[2], st[3], On(PadButton.RightStick), 31, 23, 19, true);
            if (c.Real) Arrows(dc, c, new Point(62, 98), p); else Cross(dc, c, new Point(62, 98), p, 16, 3);
        }
        else
        {
            var sh = XboxShoulders;
            Trig(sh[2], tr[0], c.Key);
            Trig(sh[3], tr[1], c.Key);
            if (c.Real) Depth(dc, XboxBody, true);
            dc.DrawGeometry(c.Body, c.Edge, XboxBody);
            if (c.Real) Depth(dc, XboxBody, false);
            dc.DrawGeometry(Fill(PadButton.LeftBumper, c.Key), Edge(PadButton.LeftBumper), sh[0]);
            dc.DrawGeometry(Fill(PadButton.RightBumper, c.Key), Edge(PadButton.RightBumper), sh[1]);
            dc.DrawGeometry(c.Accent, c.Edge, XboxBand);
            if (c.Real)
            {
                // The home button glows, brighter while it's held.
                dc.DrawEllipse(HomeGlow, null, new Point(164, 72), On(PadButton.Home) ? 22 : 18, On(PadButton.Home) ? 22 : 18);
                dc.DrawEllipse(On(PadButton.Home) ? c.Lit : V(0xFFF4F5F7, 0xFFC9CBD0), null, new Point(164, 72), 12.5, 12.5);
            }
            else dc.DrawEllipse(Fill(PadButton.Home, c.Key), Edge(PadButton.Home), new Point(164, 72), 13, 13);
            dc.DrawEllipse(Fill(PadButton.Back, c.Key), Edge(PadButton.Back), new Point(144, 110), 7, 7);
            dc.DrawEllipse(Fill(PadButton.Start, c.Key), Edge(PadButton.Start), new Point(185, 110), 7, 7);
            if (c.Real)
            {
                // View (two windows) and menu (three lines) marks.
                var view = On(PadButton.Back) ? P(0xFF0B0C10, 1) : IconPen;
                dc.DrawRectangle(null, view, new Rect(140.5, 106.5, 4.5, 4));
                dc.DrawRectangle(null, view, new Rect(142.5, 108.5, 4.5, 4));
                var menu = On(PadButton.Start) ? P(0xFF0B0C10, 1) : IconPen;
                for (int i = -1; i <= 1; i++) dc.DrawLine(menu, new Point(182, 110 + i * 2.2), new Point(188, 110 + i * 2.2));
            }
            dc.DrawRoundedRectangle(c.Key, c.Edge, new Rect(160, 106, 9, 9), 2, 2);
            PadStick(dc, c, new Point(90, 108), st[0], st[1], On(PadButton.LeftStick), 27, 19, 14, false);
            PadStick(dc, c, new Point(202, 152), st[2], st[3], On(PadButton.RightStick), 27, 19, 14, false);
            Cross(dc, c, new Point(126, 156), p, 14.5, 2);
        }

        // Face buttons: Xbox letters in their colours, PlayStation shapes.
        var face = ps ? new Point(268, 98) : new Point(238, 106);
        (PadButton B, double Dx, double Dy, string Xbox, Color C)[] faces =
        {
            (PadButton.South, 0, 20, "A", Color.FromRgb(0x6C, 0xC0, 0x4A)),
            (PadButton.East, 20, 0, "B", Color.FromRgb(0xE2, 0x4B, 0x4B)),
            (PadButton.West, -20, 0, "X", Color.FromRgb(0x3B, 0x82, 0xF6)),
            (PadButton.North, 0, -20, "Y", Color.FromRgb(0xF5, 0xC2, 0x3C)),
        };
        foreach (var (b, dx, dy, letter, col) in faces)
        {
            var center = new Point(face.X + dx, face.Y + dy);
            bool on = On(b);
            dc.DrawEllipse(on ? c.Lit : c.Button, on ? c.LitEdge : c.Edge, center, ps ? 12 : 11, ps ? 12 : 11);
            var ink = on ? c.LitText : new SolidColorBrush(ps ? PsColor(b) : col);
            if (ps) PsShape(dc, b, center, new Pen(ink, 2));
            else
            {
                var ft = new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, ink, dip);
                dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
            }
        }
    }

    /// <summary>A thumbstick: the ring it sits in (outside the well on PlayStation, inside on Xbox), the well, and the cap moved by the stick (lit when moved or clicked).</summary>
    static void PadStick(DrawingContext dc, PadPaint c, Point at, int x, int y, bool clicked, double ring, double well, double cap, bool ps)
    {
        dc.DrawEllipse(ps ? c.Ring : c.Well, c.Edge, at, ring, ring);
        dc.DrawEllipse(ps ? c.Well : c.Ring, c.Edge, at, well, well);
        double travel = ring - cap - 2;
        var knob = new Point(at.X + x / 100.0 * travel, at.Y - y / 100.0 * travel);
        bool moved = Math.Abs(x) > 15 || Math.Abs(y) > 15;
        bool lit = clicked || moved;
        dc.DrawEllipse(lit ? c.Lit : c.Cap, clicked ? c.LitEdge : c.Edge, knob, cap, cap);
        if (!c.Real) return;
        if (ps)
        {
            // The dished middle of the cap.
            dc.DrawEllipse(null, lit ? P(0x40000000, 1) : P(0x4D000000, 1), knob, cap * 0.62, cap * 0.62);
            return;
        }
        // Grippy rim on the cap.
        var pen = lit ? GripDark : Knurl;
        for (int i = 0; i < 40; i++)
        {
            double a = i * Math.PI * 2 / 40, cos = Math.Cos(a), sin = Math.Sin(a);
            dc.DrawLine(pen, new Point(knob.X + cos * (cap - 3.5), knob.Y + sin * (cap - 3.5)), new Point(knob.X + cos * (cap - 0.8), knob.Y + sin * (cap - 0.8)));
        }
    }

    static readonly Geometry ArrowHint = Shape("M0 -37 L3.5 -32.5 L-3.5 -32.5 Z");
    static readonly Brush Hint = B(0x40FFFFFF);
    static readonly Geometry ArrowUp = Shape("M-7.5 -25 C-7.5 -27 -6 -28 -4 -28 L4 -28 C6 -28 7.5 -27 7.5 -25 L7.5 -11 L0 -4 L-7.5 -11 Z");

    /// <summary>The PlayStation d-pad: four separate arrow buttons pointing at the middle.</summary>
    static void Arrows(DrawingContext dc, PadPaint c, Point at, PadButton p)
    {
        foreach (var (b, angle) in new[] { (PadButton.Up, 0.0), (PadButton.Right, 90.0), (PadButton.Down, 180.0), (PadButton.Left, 270.0) })
        {
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.PushTransform(new RotateTransform(angle));
            bool on = (p & b) != 0;
            dc.DrawGeometry(on ? c.Lit : c.Key, on ? c.LitEdge : null, ArrowUp);
            dc.DrawGeometry(Hint, null, ArrowHint);
            dc.Pop();
            dc.Pop();
        }
    }

    /// <summary>A plus-shaped d-pad: the whole cross, then any held direction lit on top.</summary>
    static void Cross(DrawingContext dc, PadPaint c, Point at, PadButton p, double arm, double radius)
    {
        double h = arm / 2;
        var cross = new GeometryGroup { FillRule = FillRule.Nonzero };
        cross.Children.Add(new RectangleGeometry(new Rect(at.X - h, at.Y - arm * 1.5, arm, arm * 3), radius, radius));
        cross.Children.Add(new RectangleGeometry(new Rect(at.X - arm * 1.5, at.Y - h, arm * 3, arm), radius, radius));
        dc.DrawGeometry(c.Key, c.Edge ?? P(0x40000000), cross);
        void Arm(PadButton b, Rect r) { if ((p & b) != 0) dc.DrawRoundedRectangle(c.Lit, c.LitEdge, r, radius, radius); }
        Arm(PadButton.Up, new Rect(at.X - h, at.Y - arm * 1.5, arm, arm * 1.1));
        Arm(PadButton.Down, new Rect(at.X - h, at.Y + arm * 0.4, arm, arm * 1.1));
        Arm(PadButton.Left, new Rect(at.X - arm * 1.5, at.Y - h, arm * 1.1, arm));
        Arm(PadButton.Right, new Rect(at.X + arm * 0.4, at.Y - h, arm * 1.1, arm));
    }

    static Color PsColor(PadButton b) => b switch
    {
        PadButton.South => Color.FromRgb(0x7D, 0xA6, 0xF0),
        PadButton.East => Color.FromRgb(0xF0, 0x6A, 0x7A),
        PadButton.West => Color.FromRgb(0xE3, 0x8F, 0xD3),
        _ => Color.FromRgb(0x5E, 0xD1, 0xB2),
    };

    static void PsShape(DrawingContext dc, PadButton b, Point c, Pen pen)
    {
        const double r = 5.5;
        switch (b)
        {
            case PadButton.South:
                dc.DrawLine(pen, new Point(c.X - r, c.Y - r), new Point(c.X + r, c.Y + r));
                dc.DrawLine(pen, new Point(c.X - r, c.Y + r), new Point(c.X + r, c.Y - r));
                break;
            case PadButton.East: dc.DrawEllipse(null, pen, c, r, r); break;
            case PadButton.West: dc.DrawRectangle(null, pen, new Rect(c.X - r, c.Y - r, 2 * r, 2 * r)); break;
            default:
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(c.X, c.Y - r - 1), false, true);
                    ctx.LineTo(new Point(c.X + r + 1, c.Y + r - 1), true, false);
                    ctx.LineTo(new Point(c.X - r - 1, c.Y + r - 1), true, false);
                }
                dc.DrawGeometry(null, pen, g);
                break;
        }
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
