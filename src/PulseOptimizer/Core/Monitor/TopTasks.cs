using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulse.Core.Monitor;

/// <summary>
/// Which programs use the most of one part of the PC right now: processor, graphics card, memory or disk. Counted
/// like Task Manager (processes with the same name added together). Read-only: it only looks. The PC screen calls
/// it every couple of seconds while one of its rows is open, never otherwise.
/// </summary>
public sealed class TopTasks : IDisposable
{
    public enum Kind { Cpu, Gpu, Memory, Disk }
    public sealed record Item(string Name, double Value);

    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);

    readonly Dictionary<int, (TimeSpan Cpu, ulong Io, string Name)> _last = new();
    DateTime _lastAt;
    GpuEngines _gpu;

    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System", "Registry", "Memory Compression", "Secure System" };

    /// <summary>The busiest programs for one part, largest first. Processor and disk need a second look (about 2 s) before they show anything.</summary>
    public List<Item> Read(Kind kind, int count = 5)
    {
        var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var now = new Dictionary<int, (TimeSpan, ulong, string)>();
        double seconds = _lastAt == default ? 0 : (DateTime.UtcNow - _lastAt).TotalSeconds;
        Dictionary<int, double> gpu = null;
        if (kind == Kind.Gpu) { _gpu ??= new GpuEngines(); gpu = _gpu.ByProcess(); if (gpu == null) return new(); }
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id is 0 or 4 || Skip.Contains(p.ProcessName)) continue;
                var name = p.ProcessName;
                double v = 0;
                switch (kind)
                {
                    case Kind.Memory:
                        v = p.WorkingSet64;
                        break;
                    case Kind.Gpu:
                        v = gpu.GetValueOrDefault(p.Id);
                        break;
                    case Kind.Cpu:
                        var cpu = p.TotalProcessorTime;
                        now[p.Id] = (cpu, 0, name);
                        if (seconds > 0 && _last.TryGetValue(p.Id, out var lc) && lc.Name == name)
                            v = Math.Max(0, (cpu - lc.Cpu).TotalSeconds / seconds / Environment.ProcessorCount);
                        break;
                    case Kind.Disk:
                        if (!GetProcessIoCounters(p.Handle, out var io)) continue;
                        ulong total = io.ReadBytes + io.WriteBytes;
                        now[p.Id] = (TimeSpan.Zero, total, name);
                        if (seconds > 0 && _last.TryGetValue(p.Id, out var ld) && ld.Name == name && total >= ld.Io)
                            v = (total - ld.Io) / seconds;
                        break;
                }
                byName[name] = byName.GetValueOrDefault(name) + v;
            }
            catch { }
            finally { p.Dispose(); }
        }
        if (kind is Kind.Cpu or Kind.Disk)
        {
            _last.Clear();
            foreach (var kv in now) _last[kv.Key] = kv.Value;
            _lastAt = DateTime.UtcNow;
            if (seconds <= 0) return new();
        }
        return byName.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Take(count).Select(kv => new Item(kv.Key, kv.Value)).ToList();
    }

    /// <summary>Starts counting again (another part was chosen).</summary>
    public void Reset() { _last.Clear(); _lastAt = default; }

    public void Dispose() { _gpu?.Dispose(); _gpu = null; }
}
