using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;

namespace Pulse.Core.Clips;

/// <summary>
/// FFmpeg, the open-source video engine Clips records with. Pulse doesn't carry it: it's downloaded only when the user
/// turns Clips on, from this project's own GitHub release (the same release as the Pulse exe), and its SHA-256 is
/// checked against the value built into Pulse before it's used. That download is the only time Clips goes online.
/// </summary>
public static class Ffmpeg
{
    public static string Repo => AppInfo.Repo;
    public const string AssetName = "VantaEncoder.zip";
    /// <summary>The same file under its name before v0.8.0 (releases still carry it for older Vantas).</summary>
    public const string OldAssetName = "ffmpeg-win64.zip";

    public static string Dir => Path.Combine(TweakEngine.DataDir, "ffmpeg");

    /// <summary>
    /// Vanta Encoder: FFmpeg, packaged by Vanta's build under its own name and icon (like Medal's "Medal Encoder"), so
    /// Task Manager shows what it is. FFmpeg itself is unchanged; its licence and source link come with it.
    /// </summary>
    public const string EncoderName = "VantaEncoder";
    public static string EncoderExe => Path.Combine(Dir, EncoderName + ".exe");
    /// <summary>What installs before the rename had (and a release whose zip was reused from one).</summary>
    public static string LegacyExe => Path.Combine(Dir, "ffmpeg.exe");
    public static string Exe => File.Exists(EncoderExe) || !File.Exists(LegacyExe) ? EncoderExe : LegacyExe;

    static string _queueFor;
    static bool _queueOk = true;

    /// <summary>
    /// Does this FFmpeg take -thread_queue_size on an input? Older builds need it (a bigger queue so capture never
    /// waits); FFmpeg 9 only takes it on outputs and refuses to start with it on an input ("cannot be applied to input
    /// url"), which left recording with no picture from v0.7.9 on. Asked once per encoder file.
    /// </summary>
    public static bool InputQueueOption
    {
        get
        {
            try
            {
                var exe = Exe;
                var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                if (_queueFor == key) return _queueOk;
                var (code, err) = Task.Run(() => Run("-hide_banner -loglevel error -thread_queue_size 8 -f lavfi -i nullsrc=s=16x16:d=0.1 -frames:v 1 -f null -", timeoutMs: 15_000)).GetAwaiter().GetResult();
                _queueOk = TakesInputQueue(code, err);
                _queueFor = key;
                return _queueOk;
            }
            catch { return true; }
        }
    }

    static string _hdrFor;
    static bool _hdrOk;

    /// <summary>
    /// True when this encoder is Vanta's own build, which can turn an HDR screen back to normal brightness while it
    /// captures (gfxcapture's sdr_white option). FFmpeg as others build it can't, and refuses the option, so it's asked
    /// once per encoder file: an unknown option gives "not found"; a known one only complains that the window is wrong.
    /// </summary>
    public static bool TakesHdrToSdr
    {
        get
        {
            try
            {
                var exe = Exe;
                var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                if (_hdrFor == key) return _hdrOk;
                var (_, err) = Task.Run(() => Run("-hide_banner -loglevel error -f lavfi -i gfxcapture=hwnd=1:sdr_white=200 -frames:v 1 -f null -", timeoutMs: 15_000)).GetAwaiter().GetResult();
                _hdrOk = KnowsHdrOption(err);
                _hdrFor = key;
                return _hdrOk;
            }
            catch { return false; }
        }
    }

    /// <summary>The probe's answer: FFmpeg names an option it doesn't know ("Option 'sdr_white' not found").</summary>
    internal static bool KnowsHdrOption(string err) =>
        !(err ?? "").Contains("sdr_white", StringComparison.OrdinalIgnoreCase) && !(err ?? "").Contains("No such filter", StringComparison.OrdinalIgnoreCase);

    /// <summary>The probe's answer: refused only when FFmpeg says the option can't go on an input.</summary>
    internal static bool TakesInputQueue(int code, string err) =>
        !(err ?? "").Contains("cannot be applied to input", StringComparison.OrdinalIgnoreCase) && !(code != 0 && (err ?? "").Contains("thread_queue_size", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Ends recorders an earlier Vanta left running (only Vanta's own encoder, never anyone else's ffmpeg.exe). A
    /// leftover keeps holding the screen capture and the encoder, so every new recording only gets a frame now and then.
    /// Returns how many were ended. Call at start-up, before Clips starts its own recorder.
    /// </summary>
    public static int EndLeftovers()
    {
        int ended = 0;
        foreach (var name in new[] { EncoderName, "ffmpeg" })
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
        {
            try
            {
                var file = p.MainModule?.FileName;
                if (string.Equals(file, EncoderExe, StringComparison.OrdinalIgnoreCase) || string.Equals(file, LegacyExe, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill(true);
                    p.WaitForExit(3000);
                    ended++;
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return ended;
    }
    public static bool Installed => File.Exists(EncoderExe) || File.Exists(LegacyExe);

    /// <summary>Installed before the rename: has ffmpeg.exe but not Vanta Encoder yet.</summary>
    public static bool NeedsRename => !File.Exists(EncoderExe) && File.Exists(LegacyExe);

    /// <summary>
    /// After Vanta Encoder is in place, the old ffmpeg.exe goes (only when nothing is running it). Call at start-up
    /// after <see cref="EndLeftovers"/>.
    /// </summary>
    public static void DropLegacy()
    {
        try { if (File.Exists(EncoderExe) && File.Exists(LegacyExe)) File.Delete(LegacyExe); } catch { }
    }

    /// <summary>Pulse's own version ("0.2.7"); "0.0.0" for test builds.</summary>
    public static string AppVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>The SHA-256 of the FFmpeg zip released with this build, embedded by the build. Empty in test builds.</summary>
    internal static string ExpectedSha256
    {
        get
        {
            try
            {
                using var s = typeof(Ffmpeg).Assembly.GetManifestResourceStream("ffmpeg.sha256");
                if (s == null) return "";
                using var r = new StreamReader(s);
                return r.ReadToEnd().Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
            }
            catch { return ""; }
        }
    }

    static string ReleaseUrl(string repo, string file) => AppVersion == "0.0.0"
        ? $"https://github.com/{repo}/releases/latest/download/{file}"
        : $"https://github.com/{repo}/releases/download/v{AppVersion}/{file}";

    /// <summary>The first of Pulse's homes (<see cref="AppInfo.Repos"/>) that has this file; the checksum is checked either way.</summary>
    static async Task<HttpResponseMessage> FromAnyHome(HttpClient http, string file, CancellationToken ct)
    {
        HttpResponseMessage last = null;
        foreach (var repo in AppInfo.Repos)
        {
            last?.Dispose();
            try { last = await http.GetAsync(ReleaseUrl(repo, file), HttpCompletionOption.ResponseHeadersRead, ct); }
            catch (HttpRequestException) when (repo != AppInfo.Repos[^1]) { last = null; continue; }
            if (last.IsSuccessStatusCode) return last;
        }
        return last;
    }

    /// <summary>Downloads, checks and unpacks FFmpeg. Progress is 0..1.</summary>
    public static async Task Install(IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var zip = Path.Combine(Dir, "download.zip");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PulseOptimizer");

        // The hash to trust: built into this exe, or for test builds the latest release's published SHA256SUMS.
        var expected = AppVersion == "0.0.0" ? "" : ExpectedSha256; // test builds download the latest release's FFmpeg
        if (expected.Length == 0)
        {
            using var sumsResp = await FromAnyHome(http, "SHA256SUMS.txt", ct);
            sumsResp.EnsureSuccessStatusCode();
            var sums = await sumsResp.Content.ReadAsStringAsync(ct);
            expected = sums.Split('\n').Select(l => l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(p => p.Length == 2 && (p[1] == AssetName || p[1] == OldAssetName))?[0]?.ToLowerInvariant() ?? "";
            if (expected.Length == 0) throw new InvalidOperationException("The release doesn't list FFmpeg's checksum, so Vanta won't use it.");
        }

        var first = await FromAnyHome(http, AssetName, ct);
        if (!first.IsSuccessStatusCode) { first.Dispose(); first = await FromAnyHome(http, OldAssetName, ct); }
        using (var resp = first)
        {
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Couldn't download FFmpeg (HTTP {(int)resp.StatusCode}). Check your internet connection and try again.");
            long total = resp.Content.Headers.ContentLength ?? 0, done = 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zip);
            var buf = new byte[1 << 16];
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report(done / (double)total);
            }
        }

        string actual;
        await using (var f = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).ToLowerInvariant();
        if (actual != expected)
        {
            File.Delete(zip);
            throw new InvalidOperationException("The FFmpeg download didn't match its checksum, so Vanta deleted it. Try again later.");
        }

        using (var archive = ZipFile.OpenRead(zip))
            foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
            {
                var target = Path.GetFullPath(Path.Combine(Dir, entry.Name)); // flat: no folders from the archive
                if (!target.StartsWith(Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase)) continue;
                entry.ExtractToFile(target, true);
            }
        File.Delete(zip);
        if (!Installed) throw new InvalidOperationException("The encoder download didn't contain the encoder.");
    }

    /// <summary>Removes the downloaded engine (when Clips is turned off and the user wants the space back).</summary>
    public static void Uninstall()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
    }

    public static ProcessStartInfo Start(string args, bool redirectOut = false) => new(Exe, args)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = redirectOut,
        RedirectStandardError = true,
        RedirectStandardInput = true,
        WorkingDirectory = Dir,
    };

    /// <summary>How fast the last run with progress went, as FFmpeg says it ("4.2x" = four times real time).</summary>
    public static string LastSpeed { get; private set; }

    /// <summary>
    /// Runs FFmpeg like <see cref="Run"/>, reporting how far it is (0 to 1) from the output time it has written, so
    /// progress bars and "time left" are real instead of guessed.
    /// </summary>
    public static async Task<(int Code, string Err)> Run(string args, double outputSeconds, Action<double> progress, CancellationToken ct = default, int timeoutMs = 600_000, bool background = false)
    {
        if (progress == null || outputSeconds <= 0) return await Run(args, ct, timeoutMs, background);
        using var p = Process.Start(Start("-progress pipe:1 -nostats " + args, redirectOut: true))!;
        // Heavy work (a Discord copy) gives way to everything else, so the PC and Vanta stay smooth while it runs.
        if (background) try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        var err = p.StandardError.ReadToEndAsync(ct);
        var read = Task.Run(async () =>
        {
            string line;
            while ((line = await p.StandardOutput.ReadLineAsync()) != null)
            {
                // out_time_us=12345678 (microseconds of output written so far)
                if (line.StartsWith("speed=", StringComparison.Ordinal)) LastSpeed = line[6..].Trim();
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us) && us > 0)
                    try { progress(Math.Clamp(us / 1e6 / outputSeconds, 0, 1)); } catch { }
            }
        });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
        try { await read; } catch { }
        return (p.ExitCode, await err);
    }

    /// <summary>Runs FFmpeg to completion. Returns (exit code, error text).</summary>
    public static async Task<(int Code, string Err)> Run(string args, CancellationToken ct = default, int timeoutMs = 600_000, bool background = false)
    {
        using var p = Process.Start(Start(args))!;
        // Work done ahead of time (a link copy made while you watch) gives way to everything else, playback included.
        if (background) try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        var err = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
        return (p.ExitCode, await err);
    }
}
