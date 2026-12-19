using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulse.Core.Monitor;

/// <summary>
/// What Vanta itself costs right now, counted like Task Manager does: the app plus Vanta Encoder (the recorder,
/// and any copy it's making). CPU as a share of the whole processor, GPU as the busiest engine it uses (the video
/// encoder while recording), memory as private working set.
/// </summary>
public sealed class AppUsage : IDisposable
{
    static readonly string[] Names = { "VantaEncoder", "ffmpeg" };
    readonly Dictionary<int, TimeSpan> _cpu = new();
    DateTime _at;
    readonly GpuEngines _gpu = new();

    public record Sample(double Cpu, double? Gpu, long Memory, int Processes);

    public Sample Read()
    {
        var procs = new List<Process> { Process.GetCurrentProcess() };
        foreach (var n in Names) procs.AddRange(Process.GetProcessesByName(n).Where(IsOurs));
        var now = DateTime.UtcNow;
        double seconds = _at == default ? 0 : (now - _at).TotalSeconds;
        double cpu = 0;
        long mem = 0;
        var seen = new Dictionary<int, TimeSpan>();
        foreach (var p in procs)
        {
            try
            {
                var t = p.TotalProcessorTime;
                seen[p.Id] = t;
                if (seconds > 0 && _cpu.TryGetValue(p.Id, out var last)) cpu += Math.Max(0, (t - last).TotalSeconds);
                mem += PrivateWorkingSet(p);
            }
            catch { }
        }
        _cpu.Clear();
        foreach (var kv in seen) _cpu[kv.Key] = kv.Value;
        _at = now;
        double share = seconds > 0 ? Math.Clamp(cpu / seconds / Environment.ProcessorCount, 0, 1) : 0;
        var gpu = _gpu.For(seen.Keys.ToHashSet());
        foreach (var p in procs) p.Dispose();
        return new Sample(share, gpu, mem, seen.Count);
    }

    /// <summary>An encoder Vanta started (from Vanta's own data folder), not someone else's ffmpeg.exe.</summary>
    static bool IsOurs(Process p)
    {
        try { return p.MainModule?.FileName?.StartsWith(Clips.Ffmpeg.Dir, StringComparison.OrdinalIgnoreCase) == true; }
        catch { return p.ProcessName.Equals("VantaEncoder", StringComparison.OrdinalIgnoreCase); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
    [DllImport("psapi.dll", SetLastError = true)] static extern bool GetProcessMemoryInfo(IntPtr process, ref PROCESS_MEMORY_COUNTERS_EX2 counters, uint size);

    /// <summary>Task Manager's "Memory" column (private working set), or the working set on older Windows.</summary>
    static long PrivateWorkingSet(Process p)
    {
        try
        {
            var c = new PROCESS_MEMORY_COUNTERS_EX2 { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>() };
            if (GetProcessMemoryInfo(p.Handle, ref c, c.cb) && c.PrivateWorkingSetSize != UIntPtr.Zero)
                return (long)(ulong)c.PrivateWorkingSetSize;
        }
        catch { }
        try { return p.WorkingSet64; } catch { return 0; }
    }

    public void Dispose() => _gpu.Dispose();
}

/// <summary>Windows' per-process GPU engine counters ("pid_1234_..._engtype_VideoEncode"), read by process.</summary>
sealed class GpuEngines : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, ref uint count, IntPtr buffer);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    const uint PDH_FMT_DOUBLE = 0x200, PDH_FMT_NOCAP100 = 0x8000;
    const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    IntPtr _query, _counter;
    readonly bool _ok;

    public GpuEngines()
    {
        try
        {
            _ok = PdhOpenQuery(null, IntPtr.Zero, out _query) == 0 && PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) == 0;
            if (_ok) PdhCollectQueryData(_query);
        }
        catch { _ok = false; }
    }

    /// <summary>The busiest GPU engine type these processes use, 0..1 (like Task Manager's GPU column), or null.</summary>
    public double? For(HashSet<int> pids)
    {
        if (!_ok) return null;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return null;
            uint bytes = 0, count = 0;
            if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref bytes, ref count, IntPtr.Zero) != PDH_MORE_DATA) return 0;
            var buf = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref bytes, ref count, buf) != 0) return null;
                int size = IntPtr.Size + 16;
                var byEngine = new Dictionary<string, double>();
                for (int i = 0; i < count; i++)
                {
                    var item = buf + i * size;
                    if (Marshal.ReadInt32(item + IntPtr.Size) != 0) continue;
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                    if (Parse(name) is not { } k || !pids.Contains(k.Pid)) continue;
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                    byEngine[k.Engine] = byEngine.GetValueOrDefault(k.Engine) + v;
                }
                return byEngine.Count == 0 ? 0 : Math.Clamp(byEngine.Values.Max() / 100, 0, 1);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return null; }
    }

    /// <summary>Every process's busiest GPU engine, 0..1 (Task Manager's GPU column), by process id; null when Windows doesn't report it.</summary>
    public Dictionary<int, double> ByProcess()
    {
        if (!_ok) return null;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return null;
            uint bytes = 0, count = 0;
            if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref bytes, ref count, IntPtr.Zero) != PDH_MORE_DATA) return new();
            var buf = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref bytes, ref count, buf) != 0) return null;
                int size = IntPtr.Size + 16;
                var sums = new Dictionary<(int, string), double>();
                for (int i = 0; i < count; i++)
                {
                    var item = buf + i * size;
                    if (Marshal.ReadInt32(item + IntPtr.Size) != 0) continue;
                    if (Parse(Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "") is not { } k) continue;
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                    sums[(k.Pid, k.Engine)] = sums.GetValueOrDefault((k.Pid, k.Engine)) + v;
                }
                var byPid = new Dictionary<int, double>();
                foreach (var ((pid, _), v) in sums) byPid[pid] = Math.Max(byPid.GetValueOrDefault(pid), Math.Clamp(v / 100, 0, 1));
                return byPid;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return null; }
    }

    /// <summary>"pid_1234_luid_0x0_0x1_phys_0_eng_3_engtype_VideoEncode" → (1234, "VideoEncode").</summary>
    internal static (int Pid, string Engine)? Parse(string instance)
    {
        var m = System.Text.RegularExpressions.Regex.Match(instance ?? "", @"^pid_(\d+)_.*engtype_(.+)$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var pid) ? (pid, m.Groups[2].Value) : null;
    }

    public void Dispose() { if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; } }
}
