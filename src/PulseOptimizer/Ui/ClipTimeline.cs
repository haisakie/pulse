using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Pulse.Ui;

/// <summary>
/// The trimmer's timeline: a time ruler, a filmstrip of frames from the clip, the kept part between two handles
/// (the rest dimmed), and a playhead. Drag a handle to trim, drag anywhere else to scrub.
/// </summary>
public class ClipTimeline : FrameworkElement
{
    const double Pad = 14, RulerH = 22, StripTop = 30, StripH = 58, HandleW = 16;

    public static readonly DependencyProperty DurationProperty = Reg(nameof(Duration), 1.0);
    public static readonly DependencyProperty StartProperty = Reg(nameof(Start), 0.0);
    public static readonly DependencyProperty EndProperty = Reg(nameof(End), 1.0);
    public static readonly DependencyProperty PositionProperty = Reg(nameof(Position), 0.0);
    public static readonly DependencyProperty StripProperty = DependencyProperty.Register(nameof(Strip), typeof(ImageSource), typeof(ClipTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static DependencyProperty Reg(string name, double def) => DependencyProperty.Register(name, typeof(double), typeof(ClipTimeline),
        new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Duration { get => (double)GetValue(DurationProperty); set => SetValue(DurationProperty, Math.Max(value, 0.1)); }
    public double Start { get => (double)GetValue(StartProperty); set => SetValue(StartProperty, value); }
    public double End { get => (double)GetValue(EndProperty); set => SetValue(EndProperty, value); }
    public double Position { get => (double)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public ImageSource Strip { get => (ImageSource)GetValue(StripProperty); set => SetValue(StripProperty, value); }

    List<double> _markers = new();
    /// <summary>Bookmarked moments (seconds), drawn as small markers on the ruler. Click near one to jump there.</summary>
    public List<double> Markers { get => _markers; set { _markers = value ?? new(); InvalidateVisual(); } }

    List<(double T, string Kind)> _moments = new();
    const double LaneTop = StripTop + StripH + 7, LaneH = 22;

    /// <summary>Kills and deaths in the clip (seconds, "kill"/"death"), drawn in a lane under the filmstrip.</summary>
    public List<(double T, string Kind)> Moments
    {
        get => _moments;
        set
        {
            _moments = value ?? new();
            Height = _moments.Count > 0 ? LaneTop + LaneH + 4 : StripTop + StripH + 4;
            InvalidateVisual();
        }
    }

    // Kill colours climb with the streak: a first kill is green, then cyan, violet, amber, and an ace burns pink-red.
    static readonly Color[] StreakColors =
    {
        Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0x22, 0xD3, 0xEE), Color.FromRgb(0xA7, 0x8B, 0xFA),
        Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xFB, 0x71, 0x85),
    };
    static readonly Color DeathColor = Color.FromRgb(0xF4, 0x3F, 0x5E);
    static readonly Brush ChipBack = Freeze(new SolidColorBrush(Color.FromRgb(0x12, 0x13, 0x19)));
    static readonly Brush ChipShadow = Freeze(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)));
    static Brush Freeze(Brush b) { b.Freeze(); return b; }
    static Pen FreezePen(Pen p) { p.Freeze(); return p; }

    /// <summary>The user scrubbed to a time (seconds).</summary>
    public event Action<double> Seek;
    /// <summary>The user moved a trim handle.</summary>
    public event Action SelectionChanged;

    /// <summary>The shortest part that can be kept, in seconds.</summary>
    public double MinLength { get; set; } = 0.5;

    enum Drag { None, Start, End, Playhead }
    Drag _drag;

    public ClipTimeline()
    {
        Height = StripTop + StripH + 4;
        Cursor = Cursors.Hand;
        ClipToBounds = false;
    }

    double Width0 => Math.Max(ActualWidth - 2 * Pad, 1);
    double X(double t) => Pad + Math.Clamp(t / Duration, 0, 1) * Width0;
    double T(double x) => Math.Clamp((x - Pad) / Width0, 0, 1) * Duration;

    protected override void OnRender(DrawingContext dc)
    {
        var dim = (Brush)TryFindResource("TextDimBrush") ?? Brushes.Gray;
        var faint = (Brush)TryFindResource("TextFaintBrush") ?? Brushes.DimGray;
        var accent = (Brush)TryFindResource("AccentGradient") ?? Brushes.Cyan;
        var font = new Typeface((FontFamily)TryFindResource("UiFont") ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // whole area takes the mouse

        // Ruler: labels every "step" seconds, small ticks in between.
        double step = new[] { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300 }.First(s => s / Duration * Width0 >= 70 || s >= 300);
        var tickPen = new Pen(faint, 1); tickPen.Freeze();
        // Counted in whole ticks (adding 0.4 over and over drifted, and labels came out as 0:03.9 and 0:19.9).
        for (int i = 0; i * step / 5 <= Duration + 1e-6; i++)
        {
            double t = Math.Round(i * step / 5, 3);
            double x = Math.Round(X(t)) + 0.5;
            bool major = i % 5 == 0;
            dc.DrawLine(tickPen, new Point(x, major ? RulerH - 8 : RulerH - 4), new Point(x, RulerH));
            if (!major) continue;
            var label = new FormattedText(Label(t), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 11, dim, dip);
            double lx = Math.Clamp(x - label.Width / 2, 0, Math.Max(0, ActualWidth - label.Width));
            dc.DrawText(label, new Point(lx, 0));
        }

        // Filmstrip.
        var strip = new Rect(Pad, StripTop, Width0, StripH);
        var round = new RectangleGeometry(strip, 14, 14);
        dc.PushClip(round);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x10)), null, strip);
        if (Strip != null) dc.DrawImage(Strip, strip);
        // Dim what's cut off.
        var shade = new SolidColorBrush(Color.FromArgb(0xB8, 0x05, 0x06, 0x0A));
        double xs = X(Start), xe = X(End);
        if (xs > strip.Left) dc.DrawRectangle(shade, null, new Rect(strip.Left, strip.Top, xs - strip.Left, StripH));
        if (xe < strip.Right) dc.DrawRectangle(shade, null, new Rect(xe, strip.Top, strip.Right - xe, StripH));
        dc.Pop();

        // Kept part: a white frame with a white handle at each end (the target design).
        var frame = new Pen(Brushes.White, 3); frame.Freeze();
        dc.DrawRoundedRectangle(null, frame, new Rect(xs, StripTop - 1.5, Math.Max(xe - xs, 1), StripH + 3), 14, 14);
        DrawHandle(dc, xs - HandleW / 2, Brushes.White);
        DrawHandle(dc, xe - HandleW / 2, Brushes.White);

        // Bookmarks: small amber diamonds on the ruler.
        var amber = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)); amber.Freeze();
        foreach (var m in _markers.Where(m => m >= 0 && m <= Duration))
        {
            double xm = X(m);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(xm, RulerH - 10), true, true);
                c.LineTo(new Point(xm + 5, RulerH - 5), true, false);
                c.LineTo(new Point(xm, RulerH), true, false);
                c.LineTo(new Point(xm - 5, RulerH - 5), true, false);
            }
            g.Freeze();
            dc.DrawGeometry(amber, null, g);
        }

        // Kills and deaths: a glowing line through the filmstrip at the exact moment, and a chip under it: a crosshair
        // for a kill (coloured by how far into a streak it is, "2K", "3K"… "ACE" on the streak's last kill) and a
        // skull for a death. Chips that would overlap are merged.
        _chips.Clear();
        if (_moments.Count > 0)
        {
            foreach (var c in Chips()) _chips.Add(c);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var bold = new Typeface((FontFamily)TryFindResource("UiFont") ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            for (int i = 0; i < _chips.Count; i++)
            {
                var c = _chips[i];
                bool hot = i == _hover;
                var col = c.Color;
                // the line through the picture: strong at the top, fading down, with a small notch on the edge
                var fade = new LinearGradientBrush(Color.FromArgb(0xF0, col.R, col.G, col.B), Color.FromArgb(0x30, col.R, col.G, col.B), 90); fade.Freeze();
                var line = new Pen(fade, hot ? 2.5 : 2); line.Freeze();
                dc.DrawLine(line, new Point(c.X, StripTop + 2), new Point(c.X, StripTop + StripH - 2));
                var notch = new SolidColorBrush(col); notch.Freeze();
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    g.BeginFigure(new Point(c.X - 4, StripTop), true, true);
                    g.LineTo(new Point(c.X + 4, StripTop), true, false);
                    g.LineTo(new Point(c.X, StripTop + 5), true, false);
                }
                tri.Freeze();
                dc.DrawGeometry(notch, null, tri);

                // the chip
                FormattedText label = c.Label == null ? null : new FormattedText(c.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold, 10.5, notch, dpi);
                double h = LaneH - 2, w = label == null ? h + 2 : h + label.Width + 6, scale = hot ? 1.12 : 1;
                var chip = new Rect(c.X - w / 2, LaneTop + 1, w, h);
                dc.PushTransform(new ScaleTransform(scale, scale, c.X, chip.Top + h / 2));
                var glow = new RadialGradientBrush(Color.FromArgb(hot ? (byte)0x90 : (byte)0x55, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B)); glow.Freeze();
                dc.DrawEllipse(glow, null, new Point(c.X, chip.Top + h / 2), w / 2 + 10, h / 2 + 8);
                dc.DrawRoundedRectangle(ChipShadow, null, new Rect(chip.X, chip.Y + 1.5, chip.Width, chip.Height), 7, 7);
                var tint = new SolidColorBrush(Color.FromArgb(0x2E, col.R, col.G, col.B)); tint.Freeze();
                var ring = new Pen(notch, 1.3); ring.Freeze();
                dc.DrawRoundedRectangle(ChipBack, null, chip, 7, 7);
                dc.DrawRoundedRectangle(tint, ring, chip, 7, 7);
                double gx = chip.Left + h / 2 + 1, cy = chip.Top + h / 2;
                if (c.Kill) DrawCrosshair(dc, gx, cy, col); else DrawSkull(dc, gx, cy, col);
                if (label != null) dc.DrawText(label, new Point(gx + 8, cy - label.Height / 2));
                dc.Pop();
            }
        }

        // Playhead: Vanta purple, so it stands out against the white frame.
        double xp = X(Position);
        var purple = (Brush)TryFindResource("AccentBrush") ?? Brushes.MediumPurple;
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), 5); edge.Freeze();
        var head = new Pen(purple, 3);
        dc.DrawLine(edge, new Point(xp, RulerH - 2), new Point(xp, StripTop + StripH + 8));
        dc.DrawLine(head, new Point(xp, RulerH - 2), new Point(xp, StripTop + StripH + 8));
    }

    sealed record Chip(double X, double T, bool Kill, int Count, string Label, Color Color, string Tip);
    readonly List<Chip> _chips = new();
    int _hover = -1;

    /// <summary>
    /// The chips to draw: kills in a streak (each within 6 s of the last, no death between) climb in colour, and the
    /// streak's last kill says "2K", "3K", "4K" or "ACE"; moments closer than a chip's width share one chip.
    /// </summary>
    List<Chip> Chips()
    {
        var list = _moments.Where(m => m.T >= 0 && m.T <= Duration).OrderBy(m => m.T).ToList();
        var streak = new int[list.Count];
        var streakLen = new int[list.Count];
        int run = 0, start = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Kind != "kill") { run = 0; continue; }
            bool goesOn = run > 0 && list[i].T - list[i - 1].T <= 6;
            if (!goesOn) { run = 0; start = i; }
            streak[i] = ++run;
            for (int j = start; j <= i; j++) streakLen[j] = run;
        }
        var chips = new List<Chip>();
        for (int i = 0; i < list.Count; i++)
        {
            var (t, kind) = list[i];
            bool kill = kind == "kill";
            double x = X(t);
            int n = kill ? streak[i] : 1;
            var col = kill ? StreakColors[Math.Min(n, StreakColors.Length) - 1] : DeathColor;
            bool last = kill && n == streakLen[i] && n > 1;
            string label = last ? (n >= 5 ? "ACE" : n + "K") : null;
            string when = Label(t);
            string tip = kill ? (label != null ? $"{label} · {when}" : n > 1 ? $"Kill {n} · {when}" : $"Kill · {when}") : $"Death · {when}";
            // merge with the previous chip when they'd overlap (same kind only)
            if (chips.Count > 0 && chips[^1].Kill == kill && x - chips[^1].X < 22)
            {
                var p = chips[^1];
                chips[^1] = p with { Count = p.Count + 1, Color = col, Label = label ?? (kill ? (p.Count + 1) + "×" : (p.Count + 1) + "×"), Tip = p.Tip + "\n" + tip };
                continue;
            }
            chips.Add(new Chip(x, t, kill, 1, label, col, tip));
        }
        return chips;
    }

    static void DrawCrosshair(DrawingContext dc, double x, double y, Color col)
    {
        var b = new SolidColorBrush(col); b.Freeze();
        var pen = new Pen(b, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; pen.Freeze();
        dc.DrawEllipse(null, pen, new Point(x, y), 3.6, 3.6);
        dc.DrawLine(pen, new Point(x - 6.2, y), new Point(x - 3.8, y));
        dc.DrawLine(pen, new Point(x + 3.8, y), new Point(x + 6.2, y));
        dc.DrawLine(pen, new Point(x, y - 6.2), new Point(x, y - 3.8));
        dc.DrawLine(pen, new Point(x, y + 3.8), new Point(x, y + 6.2));
        dc.DrawEllipse(b, null, new Point(x, y), 1.1, 1.1);
    }

    /// <summary>A small skull: a round head, a jaw with teeth, two eyes and a nose cut out.</summary>
    static void DrawSkull(DrawingContext dc, double x, double y, Color col)
    {
        var b = new SolidColorBrush(col); b.Freeze();
        var head = new CombinedGeometry(GeometryCombineMode.Union,
            new EllipseGeometry(new Point(x, y - 1.2), 5.2, 4.8),
            new RectangleGeometry(new Rect(x - 3.1, y + 1.6, 6.2, 3.6), 1.2, 1.2));
        var eyes = new GeometryGroup();
        eyes.Children.Add(new EllipseGeometry(new Point(x - 2.1, y - 1.0), 1.45, 1.6));
        eyes.Children.Add(new EllipseGeometry(new Point(x + 2.1, y - 1.0), 1.45, 1.6));
        var nose = new StreamGeometry();
        using (var g = nose.Open())
        {
            g.BeginFigure(new Point(x, y + 0.9), true, true);
            g.LineTo(new Point(x - 0.9, y + 2.2), true, false);
            g.LineTo(new Point(x + 0.9, y + 2.2), true, false);
        }
        eyes.Children.Add(nose);
        eyes.Children.Add(new RectangleGeometry(new Rect(x - 0.35, y + 3.4, 0.7, 1.9)));   // a gap between teeth
        var skull = new CombinedGeometry(GeometryCombineMode.Exclude, head, eyes);
        skull.Freeze();
        dc.DrawGeometry(b, null, skull);
    }

    static void DrawHandle(DrawingContext dc, double x, Brush b)
    {
        dc.DrawRoundedRectangle(b, null, new Rect(x, StripTop - 3, HandleW, StripH + 6), 8, 8);
        var grip = new Pen(new SolidColorBrush(Color.FromRgb(0x8B, 0x8B, 0x95)), 2); grip.Freeze();
        dc.DrawLine(grip, new Point(x + HandleW / 2, StripTop + StripH / 2 - 9), new Point(x + HandleW / 2, StripTop + StripH / 2 + 9));
    }

    static string Label(double t) => t >= 3600
        ? TimeSpan.FromSeconds(t).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : Math.Abs(t - Math.Round(t)) < 1e-6 ? TimeSpan.FromSeconds(Math.Round(t)).ToString(@"m\:ss", CultureInfo.InvariantCulture) : TimeSpan.FromSeconds(t).ToString(@"m\:ss\.f", CultureInfo.InvariantCulture);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        // A click on a kill or death jumps to just before it, so you see it happen.
        if (_moments.Count > 0 && p.Y >= LaneTop - 2)
        {
            var near = _moments.OrderBy(m => Math.Abs(X(m.T) - p.X)).First();
            if (Math.Abs(X(near.T) - p.X) <= 12) { _drag = Drag.Playhead; Apply(X(Math.Max(0, near.T - 1.5))); _drag = Drag.None; e.Handled = true; return; }
        }
        bool onStrip = p.Y >= StripTop - 4 && p.Y <= StripTop + StripH + 4;
        if (onStrip && Math.Abs(p.X - X(Start)) <= HandleW) _drag = Drag.Start;
        else if (onStrip && Math.Abs(p.X - X(End)) <= HandleW) _drag = Drag.End;
        else _drag = Drag.Playhead;
        CaptureMouse();
        // A click on the ruler next to a bookmark jumps exactly to it.
        if (!onStrip && _markers.Count > 0)
        {
            var near = _markers.OrderBy(m => Math.Abs(X(m) - p.X)).First();
            if (Math.Abs(X(near) - p.X) <= 8) { Apply(X(near)); e.Handled = true; return; }
        }
        Apply(p.X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag != Drag.None) { Apply(p.X); return; }
        // Over a kill or death chip: it grows and says what it was and when.
        int hover = -1;
        if (_chips.Count > 0 && p.Y >= LaneTop - 2)
        {
            int best = -1; double bd = 14;
            for (int i = 0; i < _chips.Count; i++) { double d = Math.Abs(_chips[i].X - p.X); if (d < bd) { bd = d; best = i; } }
            hover = best;
        }
        if (hover != _hover)
        {
            _hover = hover;
            ToolTip = hover >= 0 ? _chips[hover].Tip : null;
            InvalidateVisual();
        }
        bool onHandle = p.Y >= StripTop - 4 && (Math.Abs(p.X - X(Start)) <= HandleW || Math.Abs(p.X - X(End)) <= HandleW);
        Cursor = onHandle ? Cursors.SizeWE : Cursors.Hand;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover >= 0) { _hover = -1; ToolTip = null; InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _drag = Drag.None;
        ReleaseMouseCapture();
    }

    void Apply(double x)
    {
        double t = T(x);
        switch (_drag)
        {
            case Drag.Start:
                Start = Math.Min(t, End - MinLength);
                if (Start < 0) Start = 0;
                Position = Start;
                Seek?.Invoke(Start);
                SelectionChanged?.Invoke();
                break;
            case Drag.End:
                End = Math.Max(t, Start + MinLength);
                if (End > Duration) End = Duration;
                Position = End;
                Seek?.Invoke(End);
                SelectionChanged?.Invoke();
                break;
            case Drag.Playhead:
                Position = t;
                Seek?.Invoke(t);
                break;
        }
    }
}
