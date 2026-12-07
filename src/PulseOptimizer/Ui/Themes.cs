using System.Windows;
using System.Windows.Media;

namespace Pulse.Ui;

/// <summary>A colour theme: the accent pair (buttons, selected tabs, charts) and the three lights behind the glass.</summary>
public sealed record ThemeDef(string Id, string Name, Color A, Color B, Color Glow1, Color Glow2, Color Glow3);

/// <summary>
/// Colour themes. The app's accent brushes are shared instances, so changing their colours repaints every page at
/// once, no restart. <see cref="Prepare"/> swaps them for editable copies before any window is built.
/// </summary>
public static class Themes
{
    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    // A = the fill (buttons, toggles that are on), B = the accent on dark (selected marks, chart lines, focus).
    // Each passes 4.5:1 with white text on the fill. Glow colours are unused now (Windows' Mica is the glass).
    public static readonly ThemeDef[] All =
    {
        new("midnight", "Midnight", C("#7A58E2"), C("#AA99FF"), C("#00000000"), C("#00000000"), C("#00000000")),
        new("ocean", "Ocean", C("#0F74C5"), C("#65B2F1"), C("#00000000"), C("#00000000"), C("#00000000")),
        new("sunset", "Sunset", C("#BB5000"), C("#EE8F57"), C("#00000000"), C("#00000000"), C("#00000000")),
        new("emerald", "Emerald", C("#008258"), C("#5EC199"), C("#00000000"), C("#00000000"), C("#00000000")),
        new("crimson", "Crimson", C("#C83841"), C("#FD7F7E"), C("#00000000"), C("#00000000"), C("#00000000")),
        new("graphite", "Graphite", C("#EDEDF0"), C("#EDEDF0"), C("#00000000"), C("#00000000"), C("#00000000")),
    };

    public static ThemeDef Current { get; private set; } = All[0];
    public static event Action Changed;

    static readonly string[] Keys = { "AccentBrush", "AccentSoftBrush", "AccentLineBrush", "AccentGradient", "AccentGradientV", "PrimaryFill", "NavSelectedFill", "OnAccentBrush" };

    /// <summary>Makes the shared accent brushes editable (XAML's are frozen). Call once, before the first window.</summary>
    public static void Prepare()
    {
        var r = Application.Current.Resources;
        foreach (var k in Keys)
        {
            try { if (r[k] is Brush b && b.IsFrozen) r[k] = b.Clone(); } catch { }
        }
    }

    static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    static Color Mix(Color a, Color b) => Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
    static Color Lighter(Color c) => Color.FromRgb((byte)(c.R + (255 - c.R) * 0.25), (byte)(c.G + (255 - c.G) * 0.25), (byte)(c.B + (255 - c.B) * 0.25));

    static void Solid(ResourceDictionary r, string key, Color c)
    {
        if (r[key] is SolidColorBrush s)
        {
            if (s.IsFrozen) r[key] = new SolidColorBrush(c);
            else s.Color = c;
        }
    }

    static void Stops(ResourceDictionary r, string key, params Color[] colors)
    {
        if (r[key] is not GradientBrush g) return;
        if (g.IsFrozen) { g = g.Clone(); r[key] = g; }
        for (int i = 0; i < g.GradientStops.Count && i < colors.Length; i++) g.GradientStops[i].Color = colors[i];
    }

    /// <summary>Switches to a theme by id (unknown ids fall back to Midnight).</summary>
    public static void Apply(string id)
    {
        var t = All.FirstOrDefault(x => x.Id == id) ?? All[0];
        Current = t;
        var r = Application.Current?.Resources;
        if (r == null) return;
        try
        {
            // The accent means "this is on / do this": selected marks and chart lines use B, fills use A.
            Solid(r, "AccentBrush", t.B);
            Solid(r, "AccentSoftBrush", Alpha(t.A, 0x24));
            Solid(r, "AccentLineBrush", Alpha(t.B, 0x66));
            Solid(r, "OnAccentBrush", t.Id == "graphite" ? Color.FromRgb(0x0C, 0x0C, 0x0F) : Colors.White);
            Stops(r, "AccentGradient", t.B, t.B, t.B);
            Stops(r, "AccentGradientV", t.B, t.B);
            Stops(r, "PrimaryFill", t.A, t.A);
            Stops(r, "NavSelectedFill", Alpha(t.A, 0x24), Alpha(t.A, 0x24));
        }
        catch { }
        Changed?.Invoke();
    }

    /// <summary>The accent as a top-to-bottom gradient, for bars and rings drawn in code.</summary>
    public static Brush Gradient(double angle = 90) => new SolidColorBrush(Current.B);
}
