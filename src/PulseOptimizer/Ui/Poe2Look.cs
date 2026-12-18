using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Pulse.Ui;

/// <summary>
/// The look of the Path of Exile 2 page and its in-game guide: dark bronze panels, parchment text, gold trim and a
/// serif for titles, all drawn by Vanta (no game art or logos).
/// </summary>
public static class Poe2Look
{
    static SolidColorBrush S(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }

    public static readonly Brush Ink = S(0xFFEDE3CF), Dim = S(0xFFB3A58A), Faint = S(0xFF7F735F);
    public static readonly Brush Gold = S(0xFFC9A46A), GoldBright = S(0xFFEACB8E), GoldSoft = S(0x40C9A46A), GoldLine = S(0x66C9A46A);
    public static readonly Brush Unique = S(0xFFDB8B42), Rare = S(0xFFE9D47F), Magic = S(0xFF9CA8FF), Good = S(0xFF8FC27A), Warn = S(0xFFE6A456);
    public static readonly Brush Chip = S(0x1FC9A46A), ChipLine = S(0x33C9A46A), Row = S(0x0DFFF4DC);
    public static readonly FontFamily Serif = new("Palatino Linotype, Book Antiqua, Georgia, Cambria, serif");

    public static Brush PanelFill
    {
        get
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0x1F, 0x19, 0x13), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0x12, 0x0F, 0x0C), 1));
            g.Freeze();
            return g;
        }
    }

    public static Brush PanelEdge
    {
        get
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0xAA, 0x8C, 0x6E, 0x45), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0x5A, 0x46, 0x2E), 0.5));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0x88, 0x6E, 0x55, 0x36), 1));
            g.Freeze();
            return g;
        }
    }

    /// <summary>A bronze panel with a thin gold rim and an inner highlight along the top.</summary>
    public static Border Panel(UIElement child, Thickness? padding = null, Thickness? margin = null)
    {
        var inner = new Grid();
        inner.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 0, 18, 0), Background = Fade(Color.FromArgb(0x55, 0xEA, 0xCB, 0x8E)) });
        inner.Children.Add(new Border { Padding = padding ?? new Thickness(22, 18, 22, 20), Child = child });
        return new Border
        {
            CornerRadius = new CornerRadius(6), Background = PanelFill, BorderBrush = PanelEdge, BorderThickness = new Thickness(1),
            Margin = margin ?? new Thickness(0, 0, 0, 16), Child = inner, SnapsToDevicePixels = true,
        };
    }

    /// <summary>A line that fades out at both ends.</summary>
    public static Brush Fade(Color c)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0));
        g.GradientStops.Add(new GradientStop(c, 0.5));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
        g.Freeze();
        return g;
    }

    public static Shape Diamond(double size, Brush fill, Brush stroke = null) => new Path
    {
        Data = Geometry.Parse("M5 0 L10 5 L5 10 L0 5 Z"), Width = size, Height = size, Stretch = Stretch.Fill, Fill = fill,
        Stroke = stroke, StrokeThickness = stroke == null ? 0 : 1, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A section title between two gold rules with diamonds: ◆── Title ──◆, or left-aligned with a rule after.</summary>
    public static UIElement Heading(string text, string sub = null, bool centered = false)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = centered ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var title = new TextBlock { FontFamily = Serif, FontSize = 19, Foreground = GoldBright, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(centered ? 12 : 0, 0, 12, 0) };
        Typography.SetCapitals(title, FontCapitals.SmallCaps);
        title.Inlines.Add(new System.Windows.Documents.Run(text));
        if (!string.IsNullOrEmpty(sub)) title.Inlines.Add(new System.Windows.Documents.Run("   " + sub) { FontFamily = new FontFamily("Segoe UI"), FontSize = 12.5, Foreground = Faint });
        if (centered)
        {
            var left = Rule(true); g.Children.Add(left);
        }
        Grid.SetColumn(title, 1);
        g.Children.Add(title);
        var right = Rule(false);
        Grid.SetColumn(right, 2);
        g.Children.Add(right);
        return g;
    }

    static UIElement Rule(bool towardsRight)
    {
        var line = new Grid { VerticalAlignment = VerticalAlignment.Center };
        var c = Color.FromArgb(0x88, 0xC9, 0xA4, 0x6A);
        var g = new LinearGradientBrush { StartPoint = new Point(towardsRight ? 0 : 1, 0), EndPoint = new Point(towardsRight ? 1 : 0, 0) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0));
        g.GradientStops.Add(new GradientStop(c, 1));
        g.Freeze();
        line.Children.Add(new Border { Height = 1, Background = g, Margin = towardsRight ? new Thickness(0, 0, 6, 0) : new Thickness(6, 0, 0, 0) });
        var d = Diamond(6, Gold);
        d.HorizontalAlignment = towardsRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        line.Children.Add(d);
        return line;
    }

    /// <summary>A waystone-like sigil: rings, a turned square and a gem at the middle, in gold.</summary>
    public static FrameworkElement Sigil(double size)
    {
        var c = new Canvas { Width = 200, Height = 200 };
        var gold = Color.FromRgb(0xC9, 0xA4, 0x6A);
        void Ring(double r, double t, byte a)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Stroke = new SolidColorBrush(Color.FromArgb(a, gold.R, gold.G, gold.B)), StrokeThickness = t };
            Canvas.SetLeft(e, 100 - r); Canvas.SetTop(e, 100 - r);
            c.Children.Add(e);
        }
        var glow = new Ellipse { Width = 200, Height = 200, Fill = new RadialGradientBrush(Color.FromArgb(0x50, 0xB8, 0x5A, 0x22), Colors.Transparent) };
        c.Children.Add(glow);
        Ring(92, 1, 0x55); Ring(84, 2.2, 0xB0); Ring(62, 1, 0x70);
        // Ticks around the outer ring.
        for (int i = 0; i < 24; i++)
        {
            double a = i * Math.PI / 12, r1 = 84, r2 = i % 2 == 0 ? 74 : 79;
            c.Children.Add(new Line { X1 = 100 + r1 * Math.Cos(a), Y1 = 100 + r1 * Math.Sin(a), X2 = 100 + r2 * Math.Cos(a), Y2 = 100 + r2 * Math.Sin(a), Stroke = new SolidColorBrush(Color.FromArgb(0x99, gold.R, gold.G, gold.B)), StrokeThickness = 1.2 });
        }
        c.Children.Add(new Path { Data = Geometry.Parse("M100 44 L156 100 L100 156 L44 100 Z"), Stroke = new SolidColorBrush(Color.FromArgb(0xC0, gold.R, gold.G, gold.B)), StrokeThickness = 1.6 });
        c.Children.Add(new Path { Data = Geometry.Parse("M60 60 L140 60 L140 140 L60 140 Z"), Stroke = new SolidColorBrush(Color.FromArgb(0x55, gold.R, gold.G, gold.B)), StrokeThickness = 1 });
        // The gem: warm facets.
        void Face(string d, Color a, Color b) => c.Children.Add(new Path { Data = Geometry.Parse(d), Fill = new LinearGradientBrush(a, b, 45), Stroke = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xF0, 0xD0)), StrokeThickness = 0.6 });
        Face("M100 70 L122 86 L100 94 L78 86 Z", Color.FromRgb(0xF6, 0xDE, 0xA8), Color.FromRgb(0xD7, 0x8F, 0x3E));
        Face("M78 86 L100 94 L100 134 Z", Color.FromRgb(0xC9, 0x74, 0x2C), Color.FromRgb(0x6E, 0x2E, 0x10));
        Face("M122 86 L100 94 L100 134 Z", Color.FromRgb(0xE3, 0x9A, 0x4A), Color.FromRgb(0x7E, 0x36, 0x12));
        return new Viewbox { Width = size, Height = size, Child = c };
    }

    /// <summary>A gem socket: a ring with a dark middle (bright for a skill, quieter for a support).</summary>
    public static FrameworkElement GemSocket(double size, bool main)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(new Ellipse { Fill = new RadialGradientBrush(main ? Color.FromRgb(0x3A, 0x2A, 0x18) : Color.FromRgb(0x24, 0x1C, 0x14), Color.FromRgb(0x0C, 0x09, 0x07)) { GradientOrigin = new Point(0.35, 0.3) }, Stroke = main ? GoldBright : Gold, StrokeThickness = main ? 1.6 : 1 });
        if (main) g.Children.Add(new Ellipse { Width = size * 0.42, Height = size * 0.42, Fill = new RadialGradientBrush(Color.FromRgb(0xF4, 0xD9, 0x9C), Color.FromRgb(0xB0, 0x6A, 0x2A)) });
        return g;
    }

    public static TextBlock Text(string t, double size, Brush fg, FontWeight? w = null, bool wrap = false, bool serif = false) => new()
    {
        Text = t, FontSize = size, Foreground = fg, FontWeight = w ?? FontWeights.Normal, FontFamily = serif ? Serif : new FontFamily("Segoe UI Variable Text, Segoe UI"),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static Border Tag(string t, Brush fg = null, double size = 12) => new()
    {
        CornerRadius = new CornerRadius(3), Background = Chip, BorderBrush = ChipLine, BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 6, 6), Child = Text(t, size, fg ?? Dim),
    };

    /// <summary>A gold button: the page's main action.</summary>
    public static Button GoldButton(string text)
    {
        var face = new Border
        {
            CornerRadius = new CornerRadius(4), Padding = new Thickness(20, 9, 20, 10), BorderThickness = new Thickness(1),
            BorderBrush = new LinearGradientBrush(Color.FromRgb(0xF2, 0xD6, 0x9C), Color.FromRgb(0x8A, 0x67, 0x38), 90),
            Background = new LinearGradientBrush(Color.FromRgb(0x6B, 0x4C, 0x26), Color.FromRgb(0x3C, 0x2A, 0x15), 90),
            Child = new TextBlock { Text = text, FontFamily = Serif, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
        };
        Typography.SetCapitals((TextBlock)face.Child, FontCapitals.SmallCaps);
        var b = new Button { Content = face, Cursor = System.Windows.Input.Cursors.Hand, Template = Plain() };
        b.MouseEnter += (_, _) => face.Background = new LinearGradientBrush(Color.FromRgb(0x82, 0x5D, 0x2E), Color.FromRgb(0x4A, 0x34, 0x1A), 90);
        b.MouseLeave += (_, _) => face.Background = new LinearGradientBrush(Color.FromRgb(0x6B, 0x4C, 0x26), Color.FromRgb(0x3C, 0x2A, 0x15), 90);
        return b;
    }

    /// <summary>A quiet outlined button.</summary>
    public static Button QuietButton(string text)
    {
        var face = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(16, 8, 16, 9), BorderThickness = new Thickness(1), BorderBrush = GoldLine, Background = Brushes.Transparent,
            Child = Text(text, 13, Dim) };
        var b = new Button { Content = face, Cursor = System.Windows.Input.Cursors.Hand, Template = Plain() };
        b.MouseEnter += (_, _) => { face.Background = Chip; ((TextBlock)face.Child).Foreground = Ink; };
        b.MouseLeave += (_, _) => { face.Background = Brushes.Transparent; ((TextBlock)face.Child).Foreground = Dim; };
        return b;
    }

    static ControlTemplate Plain()
    {
        var t = new ControlTemplate(typeof(Button));
        t.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        return t;
    }
}
