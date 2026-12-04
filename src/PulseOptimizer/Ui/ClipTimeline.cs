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
    const double Pad = 14, RulerH = 22, StripTop = 30, StripH = 58, HandleW = 12;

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
    const double LaneTop = StripTop + StripH + 6, LaneH = 18;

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

    static readonly Brush KillFill = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81)));
    static readonly Brush DeathFill = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
    static readonly Brush BadgeShadow = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)));
    static readonly Pen BadgeRing = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1));
    static readonly Pen KillLine = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0xE6, 0x34, 0xD3, 0x99)), 2));
    static readonly Pen DeathLine = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0xE6, 0xF8, 0x71, 0x71)), 2));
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
        var round = new RectangleGeometry(strip, 6, 6);
        dc.PushClip(round);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x10)), null, strip);
        if (Strip != null) dc.DrawImage(Strip, strip);
        // Dim what's cut off.
        var shade = new SolidColorBrush(Color.FromArgb(0xB8, 0x05, 0x06, 0x0A));
        double xs = X(Start), xe = X(End);
        if (xs > strip.Left) dc.DrawRectangle(shade, null, new Rect(strip.Left, strip.Top, xs - strip.Left, StripH));
        if (xe < strip.Right) dc.DrawRectangle(shade, null, new Rect(xe, strip.Top, strip.Right - xe, StripH));
        dc.Pop();

        // Kept part: a frame in Pulse's accent gradient with a handle at each end.
        var frame = new Pen(accent, 2.5);
        dc.DrawRoundedRectangle(null, frame, new Rect(xs, StripTop + 1, Math.Max(xe - xs, 1), StripH - 2), 6, 6);
        DrawHandle(dc, xs - HandleW / 2, accent);
        DrawHandle(dc, xe - HandleW / 2, accent);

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

        // Kills and deaths: a thin coloured line through the filmstrip at the exact moment, and a small badge under it
        // (crosshair for a kill, cross for a death; a quick multi-kill is one badge with its count), like Medal's.
        if (_moments.Count > 0)
        {
            var glyph = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; glyph.Freeze();
            var groups = new List<(double X, string Kind, int Count)>();
            foreach (var (t, kind) in _moments.Where(x => x.T >= 0 && x.T <= Duration).OrderBy(x => x.T))
            {
                double x0 = X(t);
                if (groups.Count > 0 && groups[^1].Kind == kind && x0 - groups[^1].X < 16) groups[^1] = (groups[^1].X, kind, groups[^1].Count + 1);
                else groups.Add((x0, kind, 1));
            }
            var countFace = new Typeface((FontFamily)TryFindResource("UiFont") ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var (xm, kind, count) in groups)
            {
                bool kill = kind == "kill";
                var fill = kill ? KillFill : DeathFill;
                dc.DrawLine(kill ? KillLine : DeathLine, new Point(xm, StripTop + 3), new Point(xm, StripTop + StripH - 3));
                FormattedText num = count > 1 ? new FormattedText(count.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, countFace, 10.5, Brushes.White, dpi) : null;
                double w = num == null ? 18 : 18 + num.Width + 4, h = 18, top = LaneTop;
                var badge = new Rect(xm - w / 2, top, w, h);
                dc.DrawRoundedRectangle(BadgeShadow, null, new Rect(badge.X, badge.Y + 1.5, badge.Width, badge.Height), h / 2, h / 2);
                dc.DrawRoundedRectangle(fill, BadgeRing, badge, h / 2, h / 2);
                double gx = badge.Left + 9, cy = top + h / 2;
                if (kill)
                {
                    dc.DrawEllipse(null, glyph, new Point(gx, cy), 3.2, 3.2);
                    dc.DrawLine(glyph, new Point(gx - 5.5, cy), new Point(gx - 3.2, cy));
                    dc.DrawLine(glyph, new Point(gx + 3.2, cy), new Point(gx + 5.5, cy));
                    dc.DrawLine(glyph, new Point(gx, cy - 5.5), new Point(gx, cy - 3.2));
                    dc.DrawLine(glyph, new Point(gx, cy + 3.2), new Point(gx, cy + 5.5));
                }
                else
                {
                    dc.DrawLine(glyph, new Point(gx - 3.2, cy - 3.2), new Point(gx + 3.2, cy + 3.2));
                    dc.DrawLine(glyph, new Point(gx + 3.2, cy - 3.2), new Point(gx - 3.2, cy + 3.2));
                }
                if (num != null) dc.DrawText(num, new Point(gx + 7, cy - num.Height / 2));
            }
        }

        // Playhead: white, so it stands out against the gradient frame.
        double xp = X(Position);
        var head = new Pen(Brushes.White, 2); head.Freeze();
        dc.DrawLine(head, new Point(xp, RulerH - 2), new Point(xp, StripTop + StripH + 2));
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(xp - 6, RulerH - 8, 12, 10), 3, 3);
    }

    static void DrawHandle(DrawingContext dc, double x, Brush b)
    {
        dc.DrawRoundedRectangle(b, null, new Rect(x, StripTop - 1, HandleW, StripH + 2), 5, 5);
        var grip = new Pen(Brushes.White, 2); grip.Freeze();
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
            if (Math.Abs(X(near.T) - p.X) <= 10) { _drag = Drag.Playhead; Apply(X(Math.Max(0, near.T - 1.5))); _drag = Drag.None; e.Handled = true; return; }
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
        bool onHandle = p.Y >= StripTop - 4 && (Math.Abs(p.X - X(Start)) <= HandleW || Math.Abs(p.X - X(End)) <= HandleW);
        Cursor = onHandle ? Cursors.SizeWE : Cursors.Hand;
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
