using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Pulse.Core;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// The controller overlay from gamepadviewer.com, the same link people add to OBS. Instead of reading a controller
/// live, Pulse opens the link in a hidden browser (Edge WebView2, part of Windows) and plays back the buttons and
/// sticks it recorded for the clip, one moment at a time, taking a picture of each. The pictures are what the clip
/// player shows and what gets burned into copies, exactly like Pulse's own overlay.
/// </summary>
public static class PadViewer
{
    /// <summary>Only gamepadviewer.com links over https (the site sends you on to overlay.gamepadviewer.com): nothing else is opened.</summary>
    public static bool Valid(string url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.Equals("gamepadviewer.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".gamepadviewer.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Pulse's buttons in the standard browser controller order (0 = A / Cross … 16 = home, 17 = touchpad).</summary>
    static readonly PadButton[] Standard =
    {
        PadButton.South, PadButton.East, PadButton.West, PadButton.North, PadButton.LeftBumper, PadButton.RightBumper,
        PadButton.LeftTrigger, PadButton.RightTrigger, PadButton.Back, PadButton.Start, PadButton.LeftStick, PadButton.RightStick,
        PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right, PadButton.Home, PadButton.Touchpad,
    };

    static string N(double v) => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The script call that sets the pretend controller to one recorded moment. gamepadviewer draws inside a frame of
    /// its own page, so every frame's controller is set, and its drawing code is asked to read it straight away
    /// instead of on its next animation frame.
    /// </summary>
    internal static string Call(InputFrame f)
    {
        var p = (PadButton)(f?.Pad ?? 0);
        var st = f?.Sticks ?? new int[4];
        var tr = f?.Triggers ?? new int[2];
        var b = new string[Standard.Length];
        for (int i = 0; i < Standard.Length; i++)
        {
            double v = (p & Standard[i]) != 0 ? 1 : 0;
            if (i == 6) v = Math.Max(v, tr[0] / 100.0);
            if (i == 7) v = Math.Max(v, tr[1] / 100.0);
            b[i] = N(v);
        }
        // Browser controllers have y pointing down; Pulse records y up.
        var axes = new[] { st[0] / 100.0, -st[1] / 100.0, st[2] / 100.0, -st[3] / 100.0 }.Select(N);
        return $"__pulseAll([{string.Join(",", b)}],[{string.Join(",", axes)}])";
    }

    /// <summary>
    /// Runs before the page's own scripts: a pretend controller that only Pulse moves, in place of real ones, and a
    /// solid pink background around the drawing so the picture can be cut out cleanly.
    /// </summary>
    internal static string Script(string kind) => """
        (() => {
          const id = "%ID%";
          const pad = { id, index: 0, connected: true, mapping: "standard", timestamp: 0, vibrationActuator: null,
                        axes: [0, 0, 0, 0], buttons: Array.from({ length: 18 }, () => ({ pressed: false, touched: false, value: 0 })) };
          window.__pulseSet = (b, a) => {
            for (let i = 0; i < b.length; i++) pad.buttons[i] = { pressed: b[i] > 0.5, touched: b[i] > 0, value: b[i] };
            pad.axes = a;
            pad.timestamp = performance.now();
          };
          window.__pulseAll = (b, a) => {
            const wins = [window];
            for (const f of document.querySelectorAll("iframe")) { try { if (f.contentWindow) wins.push(f.contentWindow); } catch (e) { } }
            for (const w of wins) {
              try {
                if (w.__pulseSet) w.__pulseSet(b, a);
                if (w.gamepadSupport && w.gamepadSupport.pollStatus) w.gamepadSupport.pollStatus();
              } catch (e) { }
            }
          };
          const list = () => [pad, null, null, null];
          Object.defineProperty(Navigator.prototype, "getGamepads", { value: list, configurable: true });
          Object.defineProperty(Navigator.prototype, "webkitGetGamepads", { value: list, configurable: true });
          const announce = () => { const e = new Event("gamepadconnected"); e.gamepad = pad; window.dispatchEvent(e); };
          window.addEventListener("DOMContentLoaded", () => {
            const s = document.createElement("style");
            s.textContent = "html,body{background:#ff00ff !important;overflow:hidden !important}";
            document.head.appendChild(s);
            announce();
          });
          window.addEventListener("load", announce);
        })();
        """.Replace("%ID%", kind == "ps"
            ? "Wireless Controller (STANDARD GAMEPAD Vendor: 054c Product: 09cc)"
            : "Xbox 360 Controller (XInput STANDARD GAMEPAD)");

    static Task<CoreWebView2Environment> _env;

    /// <summary>One browser profile for Pulse, kept in its own folder. The page keeps drawing while hidden.</summary>
    internal static Task<CoreWebView2Environment> Environment() => _env ??= CoreWebView2Environment.CreateAsync(null,
        Path.Combine(TweakEngine.DataDir, "webview2"),
        new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --mute-audio"));

    // ───────── cutting the drawing out ─────────

    /// <summary>Pink, or pink blended into the drawing's edge.</summary>
    internal static bool IsKey(byte b, byte g, byte r) => r > 140 && b > 140 && g < Math.Min(r, b) - 70 && Math.Abs(r - b) < 70;

    /// <summary>The picture's pixels (blue, green, red, alpha), with the pink background made see-through.</summary>
    internal static (byte[] Px, int W, int H) Cut(byte[] png)
    {
        var dec = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var src = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4)
            if (IsKey(px[i], px[i + 1], px[i + 2])) { px[i] = px[i + 1] = px[i + 2] = px[i + 3] = 0; }
        return (px, w, h);
    }

    /// <summary>The smallest box holding everything that isn't see-through.</summary>
    internal static Int32Rect Bounds(byte[] px, int w, int h)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (px[(y * w + x) * 4 + 3] != 0) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        return x1 < 0 ? Int32Rect.Empty : new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    internal static Int32Rect Union(Int32Rect a, Int32Rect b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        int x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y);
        return new Int32Rect(x0, y0, Math.Max(a.X + a.Width, b.X + b.Width) - x0, Math.Max(a.Y + a.Height, b.Y + b.Height) - y0);
    }

    /// <summary>The box cut out of the picture, scaled to <paramref name="height"/> pixels tall (0 = as is).</summary>
    internal static BitmapSource Crop((byte[] Px, int W, int H) pic, Int32Rect box, double height = 0)
    {
        var whole = BitmapSource.Create(pic.W, pic.H, 96, 96, PixelFormats.Bgra32, null, pic.Px, pic.W * 4);
        int x = Math.Clamp(box.X, 0, pic.W - 1), y = Math.Clamp(box.Y, 0, pic.H - 1);
        box = new Int32Rect(x, y, Math.Max(1, Math.Min(box.Width, pic.W - x)), Math.Max(1, Math.Min(box.Height, pic.H - y)));
        BitmapSource cut = new CroppedBitmap(whole, box);
        if (height > 0 && Math.Abs(height - box.Height) > 0.5)
        {
            double s = height / box.Height;
            cut = new TransformedBitmap(cut, new ScaleTransform(s, s));
        }
        cut.Freeze();
        return cut;
    }
}

/// <summary>A hidden gamepadviewer page that Pulse moves frame by frame and photographs.</summary>
public sealed class PadViewerPage : IDisposable
{
    /// <summary>Where opening got to (for tests).</summary>
    internal static Action<string> Trace;

    Window _host;
    Microsoft.Web.WebView2.Wpf.WebView2 _web;

    /// <summary>Opens the link out of sight. Call on the window thread.</summary>
    public static async Task<PadViewerPage> Open(string url, string kind, CancellationToken ct = default)
    {
        if (!PadViewer.Valid(url)) throw new ArgumentException("Not a gamepadviewer.com link");
        var page = new PadViewerPage();
        try
        {
            page._web = new Microsoft.Web.WebView2.Wpf.WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 255, 0, 255) };
            // Far off screen, never in the taskbar or focus: nobody sees it, but it still draws.
            page._host = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                Focusable = false, Left = -30000, Top = -30000, Width = 1000, Height = 800, Content = page._web, Title = "Vanta controller overlay",
            };
            page._host.Show();
            Trace?.Invoke("shown");
            await page._web.EnsureCoreWebView2Async(await PadViewer.Environment());
            var core = page._web.CoreWebView2;
            Trace?.Invoke("browser ready");
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            // Stay on gamepadviewer: no pop-ups, no leaving the site.
            core.NewWindowRequested += (_, e) => e.Handled = true;
            string blocked = null;
            core.NavigationStarting += (_, e) => { if (!PadViewer.Valid(e.Uri)) { blocked = e.Uri; e.Cancel = true; } };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PadViewer.Script(kind));
            var loaded = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e);
            core.Navigate(url.Trim());
            Trace?.Invoke("navigating");
            var done = await loaded.Task.WaitAsync(TimeSpan.FromSeconds(25), ct);
            if (!done.IsSuccess)
                throw new IOException($"gamepadviewer didn't load ({done.WebErrorStatus}, HTTP {done.HttpStatusCode}{(blocked != null ? ", left the site for " + blocked : "")})");
            // Its pictures load after the page; give them a moment.
            await Task.Delay(1200, ct);
            Trace?.Invoke("loaded");
            await core.ExecuteScriptAsync(PadViewer.Call(null));
            Trace?.Invoke("reset");
            await Task.Delay(150, ct);
            return page;
        }
        catch
        {
            page.Dispose();
            throw;
        }
    }

    /// <summary>The page showing <paramref name="frame"/>, as a PNG.</summary>
    public async Task<byte[]> Shot(InputFrame frame, CancellationToken ct = default)
    {
        var core = _web.CoreWebView2;
        await core.ExecuteScriptAsync(PadViewer.Call(frame));
        // The page reads the controller once per drawn frame: wait for two.
        await Task.Delay(40, ct);
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    /// <summary>Runs a script on the page and returns its result as JSON (for tests).</summary>
    internal Task<string> Eval(string script) => _web.CoreWebView2.ExecuteScriptAsync(script);

    public void Dispose()
    {
        try { _web?.Dispose(); } catch { }
        try { _host?.Close(); } catch { }
        _web = null;
        _host = null;
    }
}
