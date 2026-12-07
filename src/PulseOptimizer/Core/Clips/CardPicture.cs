using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pulse.Core.Clips;

/// <summary>
/// The look of a clip link's Discord card, made like Medal's: the clipper's name and the Vanta logo in the bottom
/// corner over a black fade, the play ("3K", "ACE") on a purple pill top left and the game top right.
/// Discord shows the first frame of the video in the card (not the page's picture), so the same design is also drawn
/// into the start of the Discord copy of the video; after that only a small name-and-logo mark stays, like Medal's.
/// Only the link's copies get this: the clip, its library thumbnail and the download stay untouched.
/// </summary>
public static class CardPicture
{
    static readonly Color Purple = Color.FromRgb(0x8B, 0x5C, 0xF6);
    /// <summary>How long the full design shows at the start of the Discord video.</summary>
    public const double FullSeconds = 3;

    /// <summary>"ACE" for 5 kills, "3K" for 2-4, else nothing (no pill).</summary>
    internal static string PlayLabel(string title)
    {
        int k = ClipLinks.KillsIn(title);
        return k >= 5 ? "ACE" : k >= 2 ? k + "K" : null;
    }

    /// <summary>Draws the design onto <paramref name="jpg"/> in place. False (picture left as it was) if anything fails.</summary>
    public static Task<bool> Brand(string jpg, string author, string title, string game) => OnSta(() =>
    {
        BitmapSource frame;
        using (var f = File.OpenRead(jpg))
            frame = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w < 200 || h < 100) return false;
        var bmp = Render(w, h, dc => { dc.DrawImage(frame, new Rect(0, 0, w, h)); Layer(dc, w, h, author, title, game, full: true); });
        Save(new JpegBitmapEncoder { QualityLevel = 90 }, bmp, jpg);
        return true;
    });

    /// <summary>
    /// Two see-through pictures the size of the video, for FFmpeg to lay over it: the full design (first seconds) and
    /// the small mark (the rest).
    /// </summary>
    public static Task<bool> Overlays(int w, int h, string author, string title, string game, string fullPng, string markPng) => OnSta(() =>
    {
        if (w < 200 || h < 100) return false;
        Save(new PngBitmapEncoder(), Render(w, h, dc => Layer(dc, w, h, author, title, game, full: true)), fullPng);
        Save(new PngBitmapEncoder(), Render(w, h, dc => Layer(dc, w, h, author, title, game, full: false)), markPng);
        return true;
    });

    static Task<bool> OnSta(Func<bool> work)
    {
        var done = new TaskCompletionSource<bool>();
        var t = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch { done.SetResult(false); }
        });
        t.SetApartmentState(ApartmentState.STA);   // WPF drawing needs its own STA thread
        t.IsBackground = true;
        t.Start();
        return done.Task;
    }

    static RenderTargetBitmap Render(int w, int h, Action<DrawingContext> draw)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        return bmp;
    }

    static void Save(BitmapEncoder enc, BitmapSource bmp, string path)
    {
        enc.Frames.Add(BitmapFrame.Create(bmp));
        var tmp = path + ".tmp";
        using (var o = File.Create(tmp)) enc.Save(o);
        File.Move(tmp, path, true);
    }

    /// <summary>The design. <paramref name="full"/>: fade, pills, big name; otherwise a small soft name-and-logo mark.</summary>
    static void Layer(DrawingContext dc, int w, int h, string author, string title, string game, bool full)
    {
        double u = w / 1280.0;   // every size below is for a 1280-wide picture
        var font = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var light = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText Text(string s, Typeface tf, double size, Brush b) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size * u, b, 1.0);
        string who = string.IsNullOrWhiteSpace(author) ? "Vanta" : author.Trim();

        if (!full)
        {
            // Like Medal's mark: small, bottom left, see-through enough not to get in the way.
            double p = 22 * u, lg = 34 * u;
            dc.PushOpacity(0.85);
            DrawLogo(dc, new Rect(p, h - p - lg, lg, lg), 9 * u);
            var n = Text(who, font, 20, Brushes.White);
            n.MaxTextWidth = w * 0.4; n.MaxLineCount = 1; n.Trimming = TextTrimming.CharacterEllipsis;
            var shadow = Text(who, font, 20, new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)));
            shadow.MaxTextWidth = n.MaxTextWidth; shadow.MaxLineCount = 1; shadow.Trimming = TextTrimming.CharacterEllipsis;
            double nx = p + lg + 10 * u, ny = h - p - lg - 1 * u;
            dc.DrawText(shadow, new Point(nx + 1.5 * u, ny + 1.5 * u));
            dc.DrawText(n, new Point(nx, ny));
            var vt = Text("Vanta", light, 14, new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xE4)));
            dc.DrawText(Text("Vanta", light, 14, new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0))), new Point(nx + 1.5 * u, ny + 22 * u + 1.5 * u));
            dc.DrawText(vt, new Point(nx, ny + 22 * u));
            dc.Pop();
            return;
        }

        // A black fade along the bottom, so the name reads on any picture.
        double fadeH = h * 0.34;
        var fade = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD9, 0, 0, 0), 90);
        dc.DrawRectangle(fade, null, new Rect(0, h - fadeH, w, fadeH));

        // Bottom left: the logo, the clipper's name, "Vanta" under it.
        double pad = 30 * u, logo = 58 * u;
        double ly = h - pad - logo;
        DrawLogo(dc, new Rect(pad, ly, logo, logo), 14 * u);
        var name = Text(who, font, 34, Brushes.White);
        name.MaxTextWidth = w * 0.55; name.MaxLineCount = 1; name.Trimming = TextTrimming.CharacterEllipsis;
        double tx = pad + logo + 16 * u;
        dc.DrawText(name, new Point(tx, ly - 4 * u));
        if (who != "Vanta")
            dc.DrawText(Text("Vanta", light, 22, new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xD6))), new Point(tx, ly + 34 * u));

        // Top left: the play on a purple pill. Top right: the game on a dark pill.
        void Pill(string s, Brush fill, bool right)
        {
            var ft = Text(s, font, 26, Brushes.White);
            double pw = ft.WidthIncludingTrailingWhitespace + 36 * u, ph = 48 * u;
            double x = right ? w - pad - pw : pad;
            dc.DrawRoundedRectangle(fill, null, new Rect(x, pad, pw, ph), ph / 2, ph / 2);
            dc.DrawText(ft, new Point(x + 18 * u, pad + (ph - ft.Height) / 2));
        }
        if (PlayLabel(title) is { } play) Pill(play, new SolidColorBrush(Purple), false);
        if (!string.IsNullOrWhiteSpace(game)) Pill(game.Trim(), new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), true);
    }

    static void DrawLogo(DrawingContext dc, Rect r, double radius)
    {
        var mark = Logo();
        if (mark == null) { dc.DrawRoundedRectangle(new SolidColorBrush(Purple), null, r, radius, radius); return; }
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        dc.DrawImage(mark, r);
        dc.Pop();
    }

    static BitmapSource _logo;
    static BitmapSource Logo()
    {
        if (_logo != null) return _logo;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Pulse;component/Assets/logo-128.png");
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return _logo = b;
        }
        catch { return null; }
    }
}
