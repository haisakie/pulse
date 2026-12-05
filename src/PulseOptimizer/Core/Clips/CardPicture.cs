using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pulse.Core.Clips;

/// <summary>
/// The picture on a clip link's Discord card, made like Medal's: a frame of the clip with the clipper's name and the
/// Vanta logo in the bottom corner over a black fade, the play ("3K", "ACE") on a purple pill top left and the game
/// top right. Only the link's picture gets this: the clip, its library thumbnail and the video stay untouched.
/// </summary>
public static class CardPicture
{
    static readonly Color Purple = Color.FromRgb(0x8B, 0x5C, 0xF6);

    /// <summary>"ACE" for 5 kills, "3K" for 2-4, else nothing (no pill).</summary>
    internal static string PlayLabel(string title)
    {
        int k = ClipLinks.KillsIn(title);
        return k >= 5 ? "ACE" : k >= 2 ? k + "K" : null;
    }

    /// <summary>Draws the branding onto <paramref name="jpg"/> in place. False (picture left as it was) if anything fails.</summary>
    public static Task<bool> Brand(string jpg, string author, string title, string game)
    {
        var done = new TaskCompletionSource<bool>();
        var t = new Thread(() =>
        {
            try { done.SetResult(Draw(jpg, author, title, game)); }
            catch { done.SetResult(false); }
        });
        t.SetApartmentState(ApartmentState.STA);   // WPF drawing needs its own STA thread
        t.IsBackground = true;
        t.Start();
        return done.Task;
    }

    static bool Draw(string jpg, string author, string title, string game)
    {
        BitmapSource frame;
        using (var f = File.OpenRead(jpg))
        {
            var d = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame = d.Frames[0];
        }
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w < 200 || h < 100) return false;
        double u = w / 1280.0;   // every size below is for a 1280-wide picture
        var font = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var light = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText Text(string s, Typeface tf, double size, Brush b) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size * u, b, 1.0);

        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawImage(frame, new Rect(0, 0, w, h));

            // A black fade along the bottom, so the name reads on any picture.
            double fadeH = h * 0.34;
            var fade = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD9, 0, 0, 0), 90);
            dc.DrawRectangle(fade, null, new Rect(0, h - fadeH, w, fadeH));

            // Bottom left: the logo, the clipper's name, "Vanta" under it.
            double pad = 30 * u, logo = 58 * u;
            double ly = h - pad - logo;
            var mark = Logo();
            if (mark != null)
            {
                dc.PushClip(new RectangleGeometry(new Rect(pad, ly, logo, logo), 14 * u, 14 * u));
                dc.DrawImage(mark, new Rect(pad, ly, logo, logo));
                dc.Pop();
            }
            else dc.DrawRoundedRectangle(new SolidColorBrush(Purple), null, new Rect(pad, ly, logo, logo), 14 * u, 14 * u);
            string who = string.IsNullOrWhiteSpace(author) ? "Vanta" : author.Trim();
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
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new JpegBitmapEncoder { QualityLevel = 90 };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        var tmp = jpg + ".tmp";
        using (var o = File.Create(tmp)) enc.Save(o);
        File.Move(tmp, jpg, true);
        return true;
    }

    static BitmapSource Logo()
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Pulse;component/Assets/logo-128.png");
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }
}
