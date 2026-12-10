using System.Globalization;
using System.Text.RegularExpressions;

namespace Pulse.Core.Clips;

/// <summary>One way a capture card can send its picture: a size, a frame rate and a format.</summary>
public sealed record CaptureMode(int Width, int Height, double Fps, string Format, bool Compressed)
{
    /// <summary>"1080p 60", "4K 30".</summary>
    public string Label => (Height >= 2160 ? "4K" : Height + "p") + " " + Math.Round(Fps).ToString(CultureInfo.InvariantCulture);
    /// <summary>The value kept in settings: "1920x1080@60".</summary>
    public string Key => $"{Width}x{Height}@{Math.Round(Fps).ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>A capture card picked for recording a console, with the way it's read.</summary>
public sealed record CaptureSource(string Video, string Audio, CaptureMode Mode)
{
    /// <summary>The frame rate clips are made at: the card's, else 60.</summary>
    public int Fps => Mode is { Fps: > 1 } m ? (int)Math.Round(m.Fps) : 60;
}

/// <summary>
/// Capture cards (Elgato, AVerMedia, Razer, the cheap USB ones): how Vanta finds them and reads them. Every card that
/// shows up in Windows as a camera works, through DirectShow, the same way OBS sees them. The console's HDMI goes into
/// the card and the card's HDMI out goes to the TV, so you play with no delay while Vanta keeps the instant replay.
/// </summary>
public static class CaptureCards
{
    /// <summary>The consoles offered (the name clips are filed under).</summary>
    public static readonly string[] Consoles = { "PlayStation 5", "Xbox Series X|S", "Nintendo Switch 2", "Console" };

    /// <summary>
    /// Reads FFmpeg's device list ("-list_devices true -f dshow -i dummy"). Works with the current format
    /// (<c>"Name" (video)</c>) and the older one (a "DirectShow video devices" heading, then the names).
    /// </summary>
    public static (List<string> Video, List<string> Audio) ParseDevices(string ffmpegOutput)
    {
        var video = new List<string>();
        var audio = new List<string>();
        string section = null;
        foreach (var raw in (ffmpegOutput ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase)) { section = "video"; continue; }
            if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase)) { section = "audio"; continue; }
            var m = Regex.Match(line, "\"([^\"]+)\"\\s*(\\((video|audio|none)\\))?");
            if (!m.Success) continue;
            var name = m.Groups[1].Value.Trim();
            if (name.Length == 0 || name.StartsWith('@')) continue;
            var kind = m.Groups[3].Success ? m.Groups[3].Value : section;
            var list = kind == "video" ? video : kind == "audio" ? audio : null;
            if (list != null && !list.Contains(name)) list.Add(name);
        }
        return (video, audio);
    }

    /// <summary>Reads FFmpeg's option list for one device ("-list_options true -f dshow -i video=…").</summary>
    public static List<CaptureMode> ParseModes(string ffmpegOutput)
    {
        var modes = new List<CaptureMode>();
        var rx = new Regex(@"(pixel_format|vcodec)=(\S+)\s+min s=(\d+)x(\d+) fps=([\d.]+)\s+max s=(\d+)x(\d+) fps=([\d.]+)");
        foreach (var raw in (ffmpegOutput ?? "").Split('\n'))
        {
            var m = rx.Match(raw);
            if (m.Success)
            {
                bool compressed = m.Groups[1].Value == "vcodec";
                int w = int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture), h = int.Parse(m.Groups[7].Value, CultureInfo.InvariantCulture);
                double fps = double.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture);
                Add(new CaptureMode(w, h, fps, m.Groups[2].Value, compressed));
            }
        }
        return modes;

        void Add(CaptureMode c)
        {
            if (c.Width < 320 || c.Height < 240 || c.Fps < 1) return;
            if (!modes.Contains(c)) modes.Add(c);
        }
    }

    /// <summary>How good a way of reading is for recording: uncompressed formats need no decoding, NV12 the least work.</summary>
    static int FormatRank(CaptureMode m) => m.Compressed
        ? (m.Format == "mjpeg" ? 1 : 0)
        : m.Format switch { "nv12" => 5, "yuyv422" => 4, "uyvy422" => 4, "yuv420p" => 3, "p010" => 2, _ => 2 };

    /// <summary>
    /// The choices to offer (one per size and frame rate, each read the cheapest way the card has), biggest first.
    /// </summary>
    public static List<CaptureMode> Choices(IEnumerable<CaptureMode> modes) =>
        modes.Where(m => FormatRank(m) > 0 && m.Height >= 480)
            .GroupBy(m => (m.Width, m.Height, Fps: Math.Round(m.Fps)))
            .Select(g => g.OrderByDescending(FormatRank).ThenByDescending(m => m.Fps).First())
            .OrderByDescending(m => m.Height).ThenByDescending(m => m.Fps).ToList();

    /// <summary>
    /// The mode picked when nothing is chosen: 1080p at the highest frame rate up to 120 (what consoles send most and
    /// what clips look best at for their size), read uncompressed if the card can; else the closest to that.
    /// </summary>
    public static CaptureMode Best(IEnumerable<CaptureMode> modes)
    {
        var c = Choices(modes);
        if (c.Count == 0) return null;
        return c.Where(m => m.Height == 1080 && m.Fps <= 121).OrderByDescending(m => !m.Compressed).ThenByDescending(m => m.Fps).FirstOrDefault()
            ?? c.Where(m => m.Height <= 1080).OrderByDescending(m => m.Height).ThenByDescending(m => m.Fps).FirstOrDefault()
            ?? c.OrderBy(m => m.Height).ThenByDescending(m => m.Fps).First();
    }

    /// <summary>The mode saved as "1920x1080@60", if the card still offers it; else the best one.</summary>
    public static CaptureMode Pick(IEnumerable<CaptureMode> modes, string key)
    {
        var list = modes.ToList();
        if (!string.IsNullOrEmpty(key) && key != "auto")
        {
            var chosen = Choices(list).FirstOrDefault(m => m.Key == key);
            if (chosen != null) return chosen;
        }
        return Best(list);
    }

    /// <summary>
    /// The sound device that belongs to a capture card: the one whose name shares a word with the card's (HD60, Cam
    /// Link, AVerMedia, Live Gamer…). Null when none matches (pick it by hand, or record without console sound).
    /// </summary>
    public static string MatchAudio(string video, IEnumerable<string> audio)
    {
        if (string.IsNullOrWhiteSpace(video)) return null;
        static IEnumerable<string> Words(string s) => Regex.Split(s.ToLowerInvariant(), @"[^a-z0-9+]+")
            .Where(w => w.Length >= 3 && w is not ("usb" or "video" or "audio" or "capture" or "game" or "device" or "digital" or "interface" or "the" or "microphone" or "line" or "input"));
        var vw = Words(video).ToHashSet();
        string best = null;
        int bestScore = 0;
        foreach (var a in audio)
        {
            int score = Words(a).Count(vw.Contains);
            if (score > bestScore) { best = a; bestScore = score; }
        }
        if (best != null) return best;
        // Cards that call their sound just "… Capture" or "Digital Audio Interface (…)": the one naming a card brand.
        return audio.FirstOrDefault(a => Regex.IsMatch(a, @"elgato|avermedia|razer|hd60|4k60|cam link|live gamer|ezcap|magewell|genki|capture", RegexOptions.IgnoreCase));
    }

    /// <summary>A device name as FFmpeg takes it inside video="…": quotes can't be in it.</summary>
    internal static string Quote(string name) => (name ?? "").Replace("\"", "");

    /// <summary>The FFmpeg input for a capture card (video, and its sound when picked).</summary>
    public static string InputArgs(CaptureSource src, int queue = 64)
    {
        var a = new List<string> { "-f dshow", "-rtbufsize 512M" };
        if (queue > 0) a.Insert(0, $"-thread_queue_size {queue}");
        if (src.Mode is { } m)
        {
            a.Add(m.Compressed ? $"-vcodec {m.Format}" : $"-pixel_format {m.Format}");
            a.Add($"-video_size {m.Width}x{m.Height}");
            a.Add($"-framerate {m.Fps.ToString("0.###", CultureInfo.InvariantCulture)}");
        }
        // Sound in small pieces keeps it in step with the picture (the default is half a second).
        if (!string.IsNullOrEmpty(src.Audio)) a.Add("-audio_buffer_size 50");
        string input = $"video=\"{Quote(src.Video)}\"";
        if (!string.IsNullOrEmpty(src.Audio)) input += $":audio=\"{Quote(src.Audio)}\"";
        a.Add("-i " + input);
        return string.Join(" ", a);
    }

    /// <summary>Capture cards and sound devices on this PC (asks FFmpeg; takes a second).</summary>
    public static async Task<(List<string> Video, List<string> Audio)> Devices()
    {
        var (_, err) = await Ffmpeg.Run("-hide_banner -list_devices true -f dshow -i dummy", default, 20_000);
        return ParseDevices(err);
    }

    /// <summary>The sizes and frame rates a card can send (asks FFmpeg).</summary>
    public static async Task<List<CaptureMode>> Modes(string video)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -list_options true -f dshow -i video=\"{Quote(video)}\"", default, 20_000);
        return ParseModes(err);
    }

    /// <summary>Webcams also show up as video devices: these names are clearly not capture cards (listed last).</summary>
    public static bool LooksLikeWebcam(string name) =>
        Regex.IsMatch(name ?? "", @"webcam|camera|facetime|integrated|c9[0-9]{2}|brio|kiyo|obs virtual|virtual cam|nvidia broadcast|snap camera", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(name ?? "", @"cam link|capture", RegexOptions.IgnoreCase);

    /// <summary>What went wrong, in plain words, from FFmpeg's last lines.</summary>
    public static string Explain(string ffmpegError)
    {
        var e = ffmpegError ?? "";
        if (e.Contains("Could not find video device", StringComparison.OrdinalIgnoreCase) || e.Contains("Could not enumerate", StringComparison.OrdinalIgnoreCase))
            return "Vanta can't find the capture card. Check that it's plugged in, then pick it again under Console.";
        if (e.Contains("Could not find audio", StringComparison.OrdinalIgnoreCase))
            return "Vanta can't find the capture card's sound. Pick its sound again under Console, or choose No console sound.";
        if (e.Contains("Could not set video options", StringComparison.OrdinalIgnoreCase))
            return "The capture card didn't take that quality. Pick Automatic under Console.";
        if (e.Contains("Could not run graph", StringComparison.OrdinalIgnoreCase) || e.Contains("busy", StringComparison.OrdinalIgnoreCase) || e.Contains("I/O error", StringComparison.OrdinalIgnoreCase))
            return "Another app is using the capture card (OBS, the card's own app, Discord or a browser). Close it, and Vanta starts recording on its own.";
        return "No picture from the capture card. Check that the console is on and its HDMI goes into the card's HDMI IN.";
    }
}
