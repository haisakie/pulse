using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulse.Core;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// The stage behind Home (the target design): the game you're playing or played last, in its own wide artwork, full
/// window. Only real art Vanta already has is used (Steam's wide "library hero" from this PC's Steam cache, or the
/// cover built into Vanta); there are no generated colour lights. A tall cover isn't stretched across the window: the
/// page shows it as a poster instead. One colour is taken from the art for the session's frame-rate line. No art:
/// a plain dark stage and Vanta purple.
/// </summary>
public static class GameAura
{
    /// <summary>The stage changed (the window crossfades to it).</summary>
    public static event Action Changed;

    /// <summary>Wide artwork to fill the window with, or null (no wide art: plain dark).</summary>
    public static ImageSource Picture { get; private set; }
    /// <summary>The game's art as found (wide or a tall cover), for the page's poster; null when there's none.</summary>
    public static ImageSource Art { get; private set; }
    /// <summary>The game the stage is for, or null.</summary>
    public static string Game { get; private set; }
    /// <summary>The art's strongest colour, bright, for lines drawn over it (Vanta purple when there's no art).</summary>
    public static Color Accent { get; private set; } = Color.FromRgb(0x7D, 0x6B, 0xFF);
    // Kept for code that still reads them: the accent and a darker shade of it.
    public static Color A => Accent;
    public static Color B => Darken(Accent, 0.4);

    static string _want;
    static readonly Dictionary<string, Color?> Known = new(StringComparer.OrdinalIgnoreCase);

    public static void ThemeChanged() { if (Game == null) ShowDefault(); }

    public static void ShowDefault()
    {
        _want = null;
        if (Game == null && Picture == null && Art == null) return;
        Game = null; Picture = null; Art = null; Accent = Color.FromRgb(0x7D, 0x6B, 0xFF);
        Changed?.Invoke();
    }

    /// <summary>Shows the given game's art (looked up the first time; plain dark if there's none).</summary>
    public static async void ShowGame(string game, ImageSource art = null)
    {
        if (string.IsNullOrWhiteSpace(game)) { ShowDefault(); return; }
        _want = game;
        if (string.Equals(Game, game, StringComparison.OrdinalIgnoreCase)) return;
        art ??= await ArtFor(game);
        Color? accent;
        if (!Known.TryGetValue(game, out accent))
        {
            try { accent = art is BitmapSource src ? await Task.Run(() => AccentOf(src)) : null; } catch { accent = null; }
            Known[game] = accent;
        }
        if (_want != game) return;
        Game = game;
        Art = art;
        // Only wide art big enough to fill the window without blurring (Steam's library hero is 1920 wide).
        Picture = art is BitmapSource bs && bs.PixelWidth >= bs.PixelHeight * 1.3 && bs.PixelWidth >= 1200 ? art : null;
        Accent = accent ?? Color.FromRgb(0x7D, 0x6B, 0xFF);
        Changed?.Invoke();
    }

    /// <summary>The art's strongest colour, made bright enough to read as a line over the dark bottom of the stage.</summary>
    internal static Color? AccentOf(BitmapSource src)
    {
        if (Extract(src) is not { } c) return null;
        var (h, sat, _) = Hsv(c.A.R / 255.0, c.A.G / 255.0, c.A.B / 255.0);
        return FromHsv(h, Math.Clamp(sat, 0.45, 0.8), 1.0);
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
            // Steam's wide art for the game, from this PC's Steam cache, first.
            try { art = Core.Games.GameArt.HeroByName(game); } catch { }
            // Then the launcher's art (the game scan is capped at 3 seconds), then the cover built into Vanta.
            var scan = Core.Games.LatencyPlan.GamesAsync();
            if (await Task.WhenAny(scan, Task.Delay(3000)) == scan && scan.Status == TaskStatus.RanToCompletion)
            {
                var item = scan.Result.FirstOrDefault(g => g.Game.IsNamed(game) || string.Equals(g.Name, game, StringComparison.OrdinalIgnoreCase));
                if (item != null && art == null) try { art = Core.Games.GameArt.Hero(item.Game) ?? item.CoverImage; } catch { }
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
                if (thumb != null) art = await Task.Run(() => Load(thumb, 480));   // your own frame of the game (small: never stretched across the window)
            }
        }
        catch { }
        lock (ArtCache) ArtCache[game] = art;
        return art;
    }

    static ImageSource Load(string path, int width)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            img.DecodePixelWidth = width; img.UriSource = new Uri(path); img.EndInit(); img.Freeze();
            return img;
        }
        catch { return null; }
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

}
