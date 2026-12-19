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

    public static readonly ThemeDef[] All =
    {
        new("midnight", "Midnight", C("#7C6CFF"), C("#A35BFF"), C("#7B3CFF"), C("#2E3BFF"), C("#00B8D4")),
        new("ocean", "Ocean", C("#2F9BFF"), C("#18C6C9"), C("#1F5BFF"), C("#0E8FB0"), C("#22D3A6")),
        new("sunset", "Sunset", C("#FF6A4D"), C("#FF4F9A"), C("#FF5C3A"), C("#C2307A"), C("#FFB03B")),
        new("emerald", "Emerald", C("#22C38E"), C("#16B3C6"), C("#0FA36B"), C("#0E7C8C"), C("#7BD94A")),
        new("crimson", "Crimson", C("#FF3B5C"), C("#C2185B"), C("#E0203F"), C("#7A0F3A"), C("#FF7A45")),
        new("graphite", "Graphite", C("#C9CEDA"), C("#8B93A7"), C("#3A4458"), C("#262C3A"), C("#5A6478")),
    };

    public static ThemeDef Current { get; private set; } = All[0];
    public static event Action Changed;

    static readonly string[] Keys = { "AccentBrush", "AccentSoftBrush", "AccentLineBrush", "AccentGradient", "AccentGradientV", "PrimaryFill", "NavSelectedFill", "HeroFill", "HeroEdge" };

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

    // Each accent brush is replaced by a new one with the new colour. (Changing one in place fails once WPF has locked
    // it, which it does to brushes that styles and templates use; pages look these up live, so a new one repaints them.)
    static void Solid(ResourceDictionary r, string key, Color c)
    {
        try { r[key] = new SolidColorBrush(c); }
        catch (Exception ex) { Failed(key, ex); }
    }

    static void Stops(ResourceDictionary r, string key, params Color[] colors)
    {
        try
        {
            if (r[key] is not GradientBrush g) return;
            var n = g.CloneCurrentValue();
            var stops = new GradientStopCollection();
            for (int i = 0; i < g.GradientStops.Count; i++)
                stops.Add(new GradientStop(i < colors.Length ? colors[i] : g.GradientStops[i].Color, g.GradientStops[i].Offset));
            n.GradientStops = stops;
            r[key] = n;
        }
        catch (Exception ex) { Failed(key, ex); }
    }

    static void Failed(string key, Exception ex)
    {
        try { Core.TweakEngine.AddLog("theme", $"Couldn't recolour {key}: {ex.Message}"); } catch { }
    }

    static string _id = "midnight";

    /// <summary>The colour of the game being played (or played last), taken from its art; null: the theme's own.</summary>
    public static Color? GameColor { get; private set; }

    /// <summary>Gives the app the game's colour (null: back to the chosen theme's colours).</summary>
    public static void SetGameColor(Color? c)
    {
        if (GameColor == c) return;
        GameColor = c;
        try
        {
            var st = Core.TweakEngine.State.Settings;
            var hex = c is { } x ? $"#{x.R:X2}{x.G:X2}{x.B:X2}" : null;
            if (st.GameAccent != hex) { st.GameAccent = hex; Core.TweakEngine.Save(); }
        }
        catch { }
        Apply(_id);
    }

    /// <summary>At start-up, before any window: the colour of the game the app showed last time.</summary>
    public static void RestoreGameColor()
    {
        try
        {
            if (Core.TweakEngine.State.Settings.GameAccent is { Length: 7 } hex && ColorConverter.ConvertFromString(hex) is Color c) GameColor = c;
        }
        catch { }
    }

    /// <summary>The theme in the game's colour: its accent, a deeper shade of it, and the light behind the glass.</summary>
    static ThemeDef WithGame(ThemeDef t, Color g)
    {
        var deep = Color.FromRgb((byte)(g.R * 0.7), (byte)(g.G * 0.7), (byte)(g.B * 0.7));
        return t with { A = g, B = deep, Glow1 = g, Glow2 = Color.FromRgb((byte)(g.R * 0.45), (byte)(g.G * 0.45), (byte)(g.B * 0.45)), Glow3 = Mix(g, t.Glow3) };
    }

    /// <summary>Switches to a theme by id (unknown ids fall back to Midnight).</summary>
    public static void Apply(string id)
    {
        _id = id;
        var t = All.FirstOrDefault(x => x.Id == id) ?? All[0];
        if (GameColor is { } gc) t = WithGame(t, gc);
        Current = t;
        var r = Application.Current?.Resources;
        if (r == null) return;
        try
        {
            Solid(r, "AccentBrush", t.A);
            Solid(r, "AccentSoftBrush", Alpha(t.A, 0x2E));
            Solid(r, "AccentLineBrush", Alpha(t.A, 0x66));
            Stops(r, "AccentGradient", t.A, Mix(t.A, t.B), t.B);
            Stops(r, "AccentGradientV", t.A, t.B);
            Stops(r, "PrimaryFill", t.A, Mix(t.A, t.B));   // a quiet top-to-bottom shade, not a two-colour gradient
            Stops(r, "NavSelectedFill", Alpha(t.A, 0x40), Alpha(t.B, 0x26));
            Stops(r, "HeroFill", Alpha(t.A, 0x1F), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
            Stops(r, "HeroEdge", Alpha(Lighter(t.A), 0x4D), Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        }
        catch { }
        Changed?.Invoke();
    }

    /// <summary>The accent as a top-to-bottom gradient, for bars and rings drawn in code.</summary>
    public static Brush Gradient(double angle = 90) => new LinearGradientBrush(Current.B, Current.A, angle);
}
