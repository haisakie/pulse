using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pulse.Ui;

/// <summary>
/// The Path of Exile 2 page and its in-game guide use Vanta's own theme: the app's cards, text colours, accent and
/// buttons. Only the item rarity colours come from the game, because they mean something there.
/// </summary>
public static class Poe2Look
{
    static Brush R(string key, uint fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(Color.FromArgb((byte)(fallback >> 24), (byte)(fallback >> 16), (byte)(fallback >> 8), (byte)fallback));
    static SolidColorBrush S(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }

    public static Brush Ink => R("TextBrush", 0xFFEDEDF2);
    public static Brush Dim => R("TextDimBrush", 0xFFA6A6B4);
    public static Brush Faint => R("TextFaintBrush", 0xFF707080);
    public static Brush Gold => R("AccentBrush", 0xFF8B7CF6);
    public static Brush Good => R("GoodBrush", 0xFF5FD08A);
    public static Brush Warn => R("WarnBrush", 0xFFE0A05A);
    public static Brush Line => R("BorderBrush", 0x22FFFFFF);
    public static Brush Row => R("SurfaceHoverBrush", 0x14FFFFFF);
    public static Brush Raised => R("SurfaceBrush", 0x0FFFFFFF);
    public static Brush Chip => R("SurfaceBrush", 0x0FFFFFFF);
    public static Brush ChipLine => R("EdgeBrush", 0x22FFFFFF);
    public static Brush PanelFill => R("FlyoutFill", 0xF0161620);
    public static Brush PanelEdge => R("EdgeBrush", 0x22FFFFFF);
    public static FontFamily Serif => Application.Current?.TryFindResource("DisplayFont") as FontFamily ?? new FontFamily("Segoe UI");
    static FontFamily Body => Application.Current?.TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");

    /// <summary>Item rarity colours, as in the game.</summary>
    public static readonly Brush Unique = S(0xFFD98B45), Rare = S(0xFFE3CF7C), Magic = S(0xFF9AA5F5);

    /// <summary>One of the app's cards.</summary>
    public static Border Panel(UIElement child, Thickness? padding = null, Thickness? margin = null)
    {
        var b = new Border { Child = child };
        if (Application.Current?.TryFindResource("Panel") is Style st) b.Style = st;
        b.Padding = padding ?? new Thickness(22, 18, 22, 20);
        b.Margin = margin ?? new Thickness(0, 0, 0, 14);
        return b;
    }

    public static TextBlock Text(string t, double size, Brush fg, FontWeight? w = null, bool wrap = false, bool display = false) => new()
    {
        Text = t, FontSize = size, Foreground = fg, FontWeight = w ?? (display ? FontWeights.SemiBold : FontWeights.Normal), FontFamily = display ? Serif : Body,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    /// <summary>The app's main button.</summary>
    public static Button MainButton(string text) => Make(text, "PrimaryButton");

    /// <summary>The app's quiet button.</summary>
    public static Button QuietButton(string text) => Make(text, "GhostButton");

    static Button Make(string text, string style)
    {
        var b = new Button { Content = text };
        if (Application.Current?.TryFindResource(style) is Style st) b.Style = st;
        return b;
    }
}
