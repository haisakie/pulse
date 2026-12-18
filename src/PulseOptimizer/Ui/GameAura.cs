using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulse.Core;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// Game Aura: Vanta takes on the mood of the game you're playing or played last. Two colours are taken from the
/// game's artwork (the art Vanta already has: from the game's launcher on this PC, Steam's cache, the covers built
/// into Vanta, or a frame of your latest clip of it), darkened so text stays readable, and drawn once as a soft
/// two-colour light into a small picture. The window stretches that picture behind everything and crossfades to a new
/// one when the game changes. Nothing is recalculated per frame. No art: Vanta purple.
/// </summary>
public static class GameAura
{
    /// <summary>The picture changed (the window crossfades to it).</summary>
    public static event Action Changed;

    /// <summary>The background picture to show now.</summary>
    public static ImageSource Picture { get; private set; }
    /// <summary>The game the aura is for, or null for the default purple.</summary>
    public static string Game { get; private set; }
    public static Color A { get; private set; }
    public static Color B { get; private set; }

    static string _want;
    static readonly Dictionary<string, (Color A, Color B)?> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The theme changed: draw the default aura again in its colour (only if no game's aura is showing).</summary>
    public static void ThemeChanged()
    {
        if (Game == null || Picture == null) ShowDefault();
    }

    public static void ShowDefault()
    {
        _want = null;
        var t = Themes.Current;
        Set(null, Darken(t.Glow1, 0.55), Darken(t.Glow2, 0.5));
    }

    /// <summary>Takes on the given game's colours (looks its artwork up the first time; purple if there's none).</summary>
    public static async void ShowGame(string game, ImageSource art = null)
    {
        if (string.IsNullOrWhiteSpace(game)) { if (Picture == null) ShowDefault(); return; }
        _want = game;
        if (string.Equals(Game, game, StringComparison.OrdinalIgnoreCase) && Picture != null) return;
        (Color A, Color B)? colors;
        if (!Known.TryGetValue(game, out colors))
        {
            try
            {
                art ??= await ArtFor(game);
                var src = art as BitmapSource;
                colors = src == null ? null : await Task.Run(() => Extract(src));
            }
            catch { colors = null; }
            Known[game] = colors;
        }
        if (_want != game) return;               // another game was asked for meanwhile
        if (colors is { } c) Set(game, c.A, c.B);
        else if (Game != null || Picture == null) ShowDefault();
    }

    static void Set(string game, Color a, Color b)
    {
        if (Picture != null && Game == game && A == a && B == b) return;
        Game = game; A = a; B = b;
        Picture = Render(a, b);
        Changed?.Invoke();
    }

    // ───────── Artwork ─────────

    static readonly Dictionary<string, ImageSource> ArtCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A game's wide artwork from this PC: its launcher's header picture, else its cover (Steam's cache or the one
    /// built into Vanta), else a frame from your latest clip of it. Null when there's none. Shared with Home's hero.
    /// </summary>
    public static async Task<ImageSource> ArtFor(string game)
    {
        if (string.IsNullOrEmpty(game)) return null;
        lock (ArtCache) if (ArtCache.TryGetValue(game, out var hit)) return hit;
        ImageSource art = null;
        try
        {
            // The launcher's wide art first (the game scan is capped at 3 seconds), then the cover built into Vanta.
            var scan = Core.Games.LatencyPlan.GamesAsync();
            if (await Task.WhenAny(scan, Task.Delay(3000)) == scan && scan.Status == TaskStatus.RanToCompletion)
            {
                var item = scan.Result.FirstOrDefault(g => g.Game.IsNamed(game) || string.Equals(g.Name, game, StringComparison.OrdinalIgnoreCase));
                if (item != null) try { art = Core.Games.GameArt.Hero(item.Game) ?? item.CoverImage; } catch { }
            }
        }
        catch { }
        try
        {
            art ??= Core.Games.GameArt.Bundled(game);
            if (art == null)
            {
                var s = TweakEngine.State.Clips ??= new ClipSettings();
                var thumb = await Task.Run(() => ClipLibrary.List(s).Where(c => c.Thumbnail != null && string.Equals(c.Game, game, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(c => c.Created).FirstOrDefault()?.Thumbnail);
                if (thumb != null) art = await Task.Run(() => Pages.ClipsPage.LoadImage(thumb));
            }
        }
        catch { }
        lock (ArtCache) ArtCache[game] = art;
        return art;
    }

    // ───────── Colours ─────────

    /// <summary>
    /// The two strongest colours of a picture: the most present saturated hue, and the next one at least 60° away
    /// from it (or a deeper shade of the first). Null for a picture with almost no colour (grey art keeps purple).
    /// Works on a 48-pixel copy, off the window's thread.
    /// </summary>
    internal static (Color A, Color B)? Extract(BitmapSource src)
    {
        BitmapSource b = src;
        double scale = 48.0 / Math.Max(b.PixelWidth, b.PixelHeight);
        if (scale < 1) b = new TransformedBitmap(b, new ScaleTransform(scale, scale));
        b = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight, stride = w * 4;
        var px = new byte[h * stride];
        b.CopyPixels(px, stride, 0);
        const int bins = 18;
        var weight = new double[bins];
        var sum = new double[bins, 3];
        double total = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < 128) continue;
            double bl = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
            var (hue, sat, val) = Hsv(r, g, bl);
            total++;
            if (sat < 0.22 || val < 0.16) continue;
            double wgt = sat * val;
            int k = (int)(hue / 360 * bins) % bins;
            weight[k] += wgt; sum[k, 0] += r * wgt; sum[k, 1] += g * wgt; sum[k, 2] += bl * wgt;
        }
        int top = Array.IndexOf(weight, weight.Max());
        // Dark art still has colour: only a picture that's nearly all grey keeps the purple.
        if (total == 0 || weight[top] / total < 0.008) return null;
        Color Avg(int k) => Color.FromRgb((byte)(sum[k, 0] / weight[k] * 255), (byte)(sum[k, 1] / weight[k] * 255), (byte)(sum[k, 2] / weight[k] * 255));
        var a = Avg(top);
        int second = -1;
        for (int k = 0; k < bins; k++)
        {
            int d = Math.Min(Math.Abs(k - top), bins - Math.Abs(k - top));
            if (d < 3 || weight[k] < weight[top] * 0.15) continue;
            if (second < 0 || weight[k] > weight[second]) second = k;
        }
        var bcol = second >= 0 ? Avg(second) : Shift(a, 25);
        return (Darken(a, 0.58), Darken(bcol, 0.48));
    }

    static (double h, double s, double v) Hsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    /// <summary>The colour kept dark and not too loud: brightness capped, saturation capped, so white text always reads.</summary>
    internal static Color Darken(Color c, double maxValue)
    {
        var (h, s, v) = Hsv(c.R / 255.0, c.G / 255.0, c.B / 255.0);
        return FromHsv(h, Math.Min(s, 0.85), Math.Min(Math.Max(v, maxValue * 0.7), maxValue));
    }

    static Color Shift(Color c, double degrees)
    {
        var (h, s, v) = Hsv(c.R / 255.0, c.G / 255.0, c.B / 255.0);
        return FromHsv((h + degrees + 360) % 360, s, v * 0.8);
    }

    // ───────── The picture ─────────

    /// <summary>
    /// Draws the aura once: the page colour, one soft light of the first colour up and to the left, one of the second
    /// down and to the right, and a darker floor so the bottom of the page stays calm. 480×270, stretched smoothly to
    /// the window (it's all gradients, so it stays smooth at any size).
    /// </summary>
    static ImageSource Render(Color a, Color b)
    {
        const int w = 480, h = 270;
        var bg = Application.Current?.TryFindResource("BgColor") is Color c ? c : Color.FromRgb(0x0A, 0x0B, 0x10);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w, h));
            RadialGradientBrush Light(Color col, byte alpha, Point center, double rx, double ry)
            {
                var g = new RadialGradientBrush { Center = center, GradientOrigin = center, RadiusX = rx, RadiusY = ry };
                g.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, col.R, col.G, col.B), 0));
                g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 0.45), col.R, col.G, col.B), 0.45));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1));
                return g;
            }
            dc.DrawRectangle(Light(a, 0xB0, new Point(0.22, 0.05), 0.75, 0.95), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(Light(b, 0x90, new Point(0.92, 0.85), 0.7, 0.9), null, new Rect(0, 0, w, h));
            var floor = new LinearGradientBrush(Color.FromArgb(0, bg.R, bg.G, bg.B), Color.FromArgb(0xA0, bg.R, bg.G, bg.B), 90);
            dc.DrawRectangle(floor, null, new Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
