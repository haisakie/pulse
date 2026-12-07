using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Pulse.Core.Measurement;

namespace Pulse.Core.Games;

/// <summary>What Pulse does while any game is running (Games page switches).</summary>
public class GameSessionSettings
{
    /// <summary>Windows' Best performance power mode while a game runs, put back when it closes.</summary>
    public bool GameMode { get; set; }
    /// <summary>Small FPS counter over the game (borderless and windowed games).</summary>
    public bool Overlay { get; set; }
    /// <summary>"tl", "tr", "bl", "br".</summary>
    public string OverlayCorner { get; set; } = "tl";
    /// <summary>What the overlay shows besides FPS.</summary>
    public bool OverlayGraph { get; set; } = true;
    public bool OverlayCpu { get; set; } = true;
    public bool OverlayGpu { get; set; } = true;
    public bool OverlayGpuTemp { get; set; } = true;
    public bool OverlayVram { get; set; }
    public bool OverlayRam { get; set; }
    public bool OverlayClock { get; set; }
    /// <summary>GPU core clock and power draw (NVIDIA cards, from the GPU tuning page's readings).</summary>
    public bool OverlayGpuClock { get; set; }
    public bool OverlayGpuPower { get; set; }
    /// <summary>"row" (one line across) or "stack" (one line per reading).</summary>
    public string OverlayLayout { get; set; } = "stack";
    /// <summary>0.8–1.6.</summary>
    public double OverlayScale { get; set; } = 1;
    /// <summary>Background opacity, 0–1.</summary>
    public double OverlayBackground { get; set; } = 0.7;
    /// <summary>Ctrl+Shift+O shows or hides it while you play.</summary>
    public bool OverlayHotkey { get; set; } = true;
    /// <summary>
    /// Boost while you play: Below normal for busy background programs,
    /// OneDrive closed; all put back when the game closes.
    /// </summary>
    public bool Boost { get; set; }
}

/// <summary>
/// While a game runs: Windows' own "Best performance" power mode (Settings → Power → Power mode), put back afterwards.
/// It stays on the Balanced plan, which is what AMD (Ryzen X3D core parking) and Intel (P-core/E-core fixes) build on,
/// and Microsoft says it also stops Windows throttling apps it thinks are in the background. The old way switched to
/// the High performance plan, which turned off core parking on dual-CCD Ryzen X3D. A PC on another plan (High
/// performance, Ultimate, a maker's plan) is left alone: power mode only exists on Balanced. Survives a Vanta restart.
/// </summary>
public static class GamePowerPlan
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    /// <summary>Power mode overlays (powrprof): Best performance, and the default "Balanced" (no overlay).</summary>
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    static string FilePath => Path.Combine(TweakEngine.DataDir, "game-power.txt");
    static string Powercfg => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    [System.Runtime.InteropServices.DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);
    [System.Runtime.InteropServices.DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid overlay);

    public static bool Active => File.Exists(FilePath) && File.ReadAllText(FilePath).Trim().Length > 0;

    internal static string Guid(string text)
    {
        var m = Regex.Match(text ?? "", @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    /// <summary>What's saved: "overlay:{guid}" (the power mode to put back), or a plan guid from older versions.</summary>
    internal static string Saved(Guid previousOverlay) => "overlay:" + previousOverlay.ToString("D");

    public static bool Start()
    {
        try
        {
            if (Active) return true;
            if (SystemInfo.HasBattery && !SystemInfo.IsPluggedIn) return false; // on battery: leave the laptop's power saving alone
            var plan = Guid(Shell.Run(Powercfg, "/getactivescheme", 10_000).Output);
            if (plan != Balanced) return false; // power mode only exists on Balanced; another plan is the user's choice
            if (PowerGetEffectiveOverlayScheme(out var current) != 0 || current == BestPerformance) return false;
            if (PowerSetActiveOverlayScheme(BestPerformance) != 0) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Saved(current));
            TweakEngine.AddLog("games", "Game boost: power mode set to Best performance");
            return true;
        }
        catch { return false; }
    }

    public static void End()
    {
        try
        {
            if (!Active) return;
            var text = File.ReadAllText(FilePath).Trim();
            if (text.StartsWith("overlay:") && System.Guid.TryParse(text[8..], out var overlay))
                PowerSetActiveOverlayScheme(overlay);
            else if (Guid(text) is string plan)
                Shell.Run(Powercfg, $"/setactive {plan}", 10_000); // left by an older version that switched plans
            File.WriteAllText(FilePath, "");
            TweakEngine.AddLog("games", "Game boost: power mode put back");
        }
        catch { }
    }
}

/// <summary>
/// Live frame times from PresentMon (shipped inside Pulse) for the FPS overlay. Reads its CSV output as it's written;
/// nothing touches the game itself.
/// </summary>
public sealed class LiveFrames : IDisposable
{
    readonly Process _p;
    readonly object _gate = new();
    readonly Queue<(double At, double Ms)> _frames = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    public string ProcessName { get; }

    LiveFrames(Process p, string processName) { _p = p; ProcessName = processName; }

    public static LiveFrames Start(string processName)
    {
        if (!PresentMonCapture.Available) return null;
        var exe = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName : processName + ".exe";
        var psi = new ProcessStartInfo(PresentMonCapture.ExePath,
            $"--process_name \"{exe}\" --output_stdout --no_console_stats --session_name PulseOverlay --stop_existing_session")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        var p = Process.Start(psi);
        if (p == null) return null;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        var lf = new LiveFrames(p, processName);
        _ = Task.Run(lf.Read);
        _ = Task.Run(async () => { try { while (await p.StandardError.ReadLineAsync() != null) { } } catch { } });
        return lf;
    }

    async Task Read()
    {
        try
        {
            int col = -1;
            string line;
            while ((line = await _p.StandardOutput.ReadLineAsync()) != null)
            {
                var c = line.Split(',');
                if (col < 0)
                {
                    col = Array.FindIndex(c, h => h.Trim() is "MsBetweenPresents" or "msBetweenPresents" or "FrameTime");
                    continue;
                }
                if (col < c.Length && double.TryParse(c[col], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms > 0 && ms < 1000)
                    Add(_clock.Elapsed.TotalSeconds, ms);
            }
        }
        catch { }
    }

    /// <summary>Every frame of the whole session, for the weekly report.</summary>
    public Pulse.Core.Reports.FrameTally Tally { get; } = new();

    internal void Add(double at, double ms)
    {
        Tally.Add(ms);
        lock (_gate)
        {
            _frames.Enqueue((at, ms));
            while (_frames.Count > 0 && at - _frames.Peek().At > 10) _frames.Dequeue();
        }
    }

    /// <summary>Frame times (ms) of the last <paramref name="seconds"/> seconds, oldest first, for the frame time graph.</summary>
    public double[] Recent(double seconds)
    {
        lock (_gate)
        {
            double now = _clock.Elapsed.TotalSeconds;
            return _frames.Where(f => now - f.At <= seconds).Select(f => f.Ms).ToArray();
        }
    }

    /// <summary>FPS over the last second, 1% low over the last 10 seconds, and the last frame time.</summary>
    public (double Fps, double Low1, double FrameMs) Now()
    {
        lock (_gate) return Compute(_frames.ToList(), _clock.Elapsed.TotalSeconds);
    }

    internal static (double Fps, double Low1, double FrameMs) Compute(List<(double At, double Ms)> frames, double now)
    {
        if (frames.Count == 0) return (0, 0, 0);
        var lastSecond = frames.Where(f => now - f.At <= 1).Select(f => f.Ms).ToList();
        double fps = lastSecond.Count > 0 ? 1000 / lastSecond.Average() : 0;
        var sorted = frames.Select(f => f.Ms).OrderByDescending(x => x).ToList();
        int n = Math.Max(1, sorted.Count / 100);
        double low = 1000 / sorted.Take(n).Average();
        return (fps, low, frames[^1].Ms);
    }

    /// <summary>The game's typical frame time right now (median of the last second, ms), or 0 before any frames.</summary>
    public double TypicalFrameMs()
    {
        lock (_gate)
        {
            double now = _clock.Elapsed.TotalSeconds;
            var last = _frames.Where(f => now - f.At <= 1).Select(f => f.Ms).OrderBy(x => x).ToList();
            return last.Count == 0 ? 0 : last[last.Count / 2];
        }
    }

    public bool Running => !_p.HasExited;

    public void Dispose()
    {
        try { if (!_p.HasExited) _p.Kill(true); } catch { }
        _p.Dispose();
    }
}
