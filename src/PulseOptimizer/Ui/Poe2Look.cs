using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pulse.Ui;

/// <summary>
/// The look of the Path of Exile 2 page and its in-game guide: the game's dark brown and muted gold, flat panels,
/// plain text. No ornaments, art or logos.
/// </summary>
public static class Poe2Look
{
    static SolidColorBrush S(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }

    public static readonly Brush Ink = S(0xFFE8E0D0), Dim = S(0xFFA89D88), Faint = S(0xFF776D5E);
    public static readonly Brush Gold = S(0xFFC8A469);
    public static readonly Brush Unique = S(0xFFD98B45), Rare = S(0xFFE3CF7C), Magic = S(0xFF9AA5F5), Good = S(0xFF8DBF79), Warn = S(0xFFE0A05A);
    public static readonly Brush Line = S(0xFF2E2720), Row = S(0xFF1E1914), Raised = S(0xFF221C16), Fill = S(0xFF17130F);
    public static readonly Brush Chip = S(0xFF241E17), ChipLine = S(0xFF3A3127);
    public static readonly FontFamily Serif = new("Palatino Linotype, Book Antiqua, Georgia, serif");

    public static Brush PanelFill => Fill;
    public static Brush PanelEdge => Line;

    /// <summary>A flat dark panel with a thin edge.</summary>
    public static Border Panel(UIElement child, Thickness? padding = null, Thickness? margin = null) => new()
    {
        CornerRadius = new CornerRadius(4), Background = Fill, BorderBrush = Line, BorderThickness = new Thickness(1),
        Padding = padding ?? new Thickness(20, 16, 20, 18), Margin = margin ?? new Thickness(0, 0, 0, 14), Child = child,
    };

    public static TextBlock Text(string t, double size, Brush fg, FontWeight? w = null, bool wrap = false, bool serif = false) => new()
    {
        Text = t, FontSize = size, Foreground = fg, FontWeight = w ?? FontWeights.Normal, FontFamily = serif ? Serif : new FontFamily("Segoe UI"),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    /// <summary>The main action: a plain gold-brown button.</summary>
    public static Button MainButton(string text) => Make(text, S(0xFF8A6B3C), S(0xFF9E7B45), S(0xFFFFFFFF), Brushes.Transparent);

    /// <summary>A secondary action: outlined.</summary>
    public static Button QuietButton(string text) => Make(text, Brushes.Transparent, Raised, Ink, ChipLine);

    static Button Make(string text, Brush bg, Brush hover, Brush fg, Brush edge)
    {
        var face = new Border
        {
            CornerRadius = new CornerRadius(3), Padding = new Thickness(14, 0, 14, 0), MinHeight = 36, Background = bg, BorderBrush = edge, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center },
        };
        var b = new Button { Content = face, Cursor = System.Windows.Input.Cursors.Hand, Template = Plain() };
        b.MouseEnter += (_, _) => face.Background = hover;
        b.MouseLeave += (_, _) => face.Background = bg;
        b.IsEnabledChanged += (_, _) => face.Opacity = b.IsEnabled ? 1 : 0.5;
        return b;
    }

    static ControlTemplate Plain() => new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
}
