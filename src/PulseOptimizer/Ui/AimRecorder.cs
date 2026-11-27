using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Aim;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// Listens to the mouse while KovaaK's is the window in front, so the aim coach can see how you moved during each run.
/// Only mouse movement and the left and right buttons, never keys, and only while KovaaK's is in front. When KovaaK's
/// writes a run's stats file, the part of the mouse that belongs to that run is saved next to Pulse's other data (the
/// last 60 runs; nothing is uploaded) and the run is reviewed.
/// </summary>
public static class AimRecorder
{
    public const string KovaaksProcess = "FPSAimTrainer-Win64-Shipping";
    const int Ring = 1 << 18;           // ~4 minutes at 1000 reports a second (faster mice are merged to 1 ms)
    const int KeepTraces = 60;

    static readonly object Gate = new();
    static readonly double[] T = new double[Ring];
    static readonly int[] Dx = new int[Ring], Dy = new int[Ring];
    static readonly ushort[] Btn = new ushort[Ring];
    static long _count;
    static double _listeningSince = double.MaxValue;
    static bool _listening;
    static DateTime _lastFront;
    static DispatcherTimer _timer;
    static FileSystemWatcher _watch;
    static string _watching;

    /// <summary>A run was reviewed (on the window thread).</summary>
    public static event Action<string> Reviewed;

    static AimSettings S => TweakEngine.State.Aim ??= new AimSettings();
    public static string Folder => Path.Combine(TweakEngine.DataDir, "aim");

    public static void Init()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    static void Tick()
    {
        try
        {
            WatchStats();
            bool front = S.ReadMouse && KovaaksInFront();
            if (front) _lastFront = DateTime.UtcNow;
            // Keep listening a little after KovaaK's leaves the front (its stats file is written as the run ends).
            bool want = S.ReadMouse && DateTime.UtcNow - _lastFront < TimeSpan.FromMinutes(2);
            if (want && !_listening)
            {
                InputCapture.Acquire();
                InputCapture.MouseTap = Tap;
                _listening = true;
                _listeningSince = InputCapture.NowSeconds;
            }
            else if (!want && _listening)
            {
                InputCapture.MouseTap = null;
                InputCapture.Release();
                _listening = false;
                _listeningSince = double.MaxValue;
            }
        }
        catch { }
    }

    static void Tap(double t, int dx, int dy, ushort buttons)
    {
        if (!_inFront) return;
        // Only left and right presses matter to the coach.
        buttons &= 0x000F;
        lock (Gate)
        {
            long last = _count - 1;
            int li = (int)(last & (Ring - 1));
            // An 8000 Hz mouse sends 8 reports a millisecond: merge them, but never across a button press.
            if (last >= 0 && buttons == 0 && Btn[li] == 0 && t - T[li] < 0.001) { Dx[li] += dx; Dy[li] += dy; return; }
            int i = (int)(_count & (Ring - 1));
            T[i] = t; Dx[i] = dx; Dy[i] = dy; Btn[i] = buttons;
            _count++;
        }
    }

    static volatile bool _inFront;

    static bool KovaaksInFront()
    {
        bool front = false;
        var h = GetForegroundWindow();
        if (h != IntPtr.Zero)
        {
            GetWindowThreadProcessId(h, out var pid);
            try { using var p = Process.GetProcessById((int)pid); front = p.ProcessName.Equals(KovaaksProcess, StringComparison.OrdinalIgnoreCase); } catch { }
        }
        _inFront = front;
        return front;
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    // ───────── runs ─────────

    static void WatchStats()
    {
        var dir = KovaaksStats.Folder(S);
        if (dir == _watching) return;
        _watch?.Dispose();
        _watch = null;
        _watching = dir;
        if (dir == null) return;
        _watch = new FileSystemWatcher(dir, "* Stats.csv") { EnableRaisingEvents = true };
        _watch.Created += (_, e) => _ = Task.Run(async () =>
        {
            await Task.Delay(500); // let KovaaK's finish writing
            try { OnRun(e.FullPath); } catch { }
        });
    }

    static void OnRun(string csv)
    {
        var detail = RunDetail.Parse(csv, File.ReadAllText(csv));
        if (detail == null) return;
        var trace = Cut(detail);
        if (trace != null) Save(csv, trace);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Reviewed?.Invoke(csv));
    }

    /// <summary>The mouse during the run, or null when Pulse wasn't listening for all of it.</summary>
    static MouseTrace Cut(RunDetail run)
    {
        // Stopwatch time for the run's start: map the wall clock now to Stopwatch now.
        double nowS = InputCapture.NowSeconds;
        double start = nowS - (DateTime.Now - run.StartLocal).TotalSeconds;
        double end = nowS - (DateTime.Now - run.EndLocal).TotalSeconds;
        if (start < _listeningSince || end - start < 5) return null;
        var tr = new MouseTrace();
        lock (Gate)
        {
            long from = Math.Max(0, _count - Ring);
            if (_count == 0 || T[(int)(from & (Ring - 1))] > start) return null; // the ring no longer reaches back far enough
            for (long k = from; k < _count; k++)
            {
                int i = (int)(k & (Ring - 1));
                double t = T[i];
                if (t < start || t > end + 0.2) continue;
                double rt = t - start;
                tr.T.Add(rt); tr.Dx.Add(Dx[i]); tr.Dy.Add(Dy[i]);
                ushort b = Btn[i];
                if ((b & 0x0001) != 0) tr.Clicks.Add(rt);
                if ((b & 0x0002) != 0) tr.Releases.Add(rt);
            }
        }
        return tr.T.Count > 200 ? tr : null;
    }

    // ───────── saved traces ─────────

    static string TraceFile(string csv) => Path.Combine(Folder, Path.GetFileNameWithoutExtension(csv) + ".mouse");

    /// <summary>The saved mouse for a run (null when Pulse wasn't listening during it).</summary>
    public static MouseTrace Load(string csv)
    {
        try
        {
            var f = TraceFile(csv);
            if (!File.Exists(f)) return null;
            using var gz = new GZipStream(File.OpenRead(f), CompressionMode.Decompress);
            using var r = new BinaryReader(gz);
            if (r.ReadInt32() != 1) return null; // version
            var tr = new MouseTrace();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) { tr.T.Add(r.ReadInt32() / 1e6); tr.Dx.Add(r.ReadInt32()); tr.Dy.Add(r.ReadInt32()); }
            int c = r.ReadInt32();
            for (int i = 0; i < c; i++) tr.Clicks.Add(r.ReadInt32() / 1e6);
            int u = r.ReadInt32();
            for (int i = 0; i < u; i++) tr.Releases.Add(r.ReadInt32() / 1e6);
            return tr;
        }
        catch { return null; }
    }

    static void Save(string csv, MouseTrace tr)
    {
        Directory.CreateDirectory(Folder);
        using (var gz = new GZipStream(File.Create(TraceFile(csv)), CompressionLevel.Fastest))
        using (var w = new BinaryWriter(gz))
        {
            w.Write(1);
            w.Write(tr.T.Count);
            for (int i = 0; i < tr.T.Count; i++) { w.Write((int)(tr.T[i] * 1e6)); w.Write(tr.Dx[i]); w.Write(tr.Dy[i]); }
            w.Write(tr.Clicks.Count); foreach (var c in tr.Clicks) w.Write((int)(c * 1e6));
            w.Write(tr.Releases.Count); foreach (var c in tr.Releases) w.Write((int)(c * 1e6));
        }
        // Keep the newest runs only.
        foreach (var old in new DirectoryInfo(Folder).GetFiles("*.mouse").OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepTraces))
            try { old.Delete(); } catch { }
    }
}
