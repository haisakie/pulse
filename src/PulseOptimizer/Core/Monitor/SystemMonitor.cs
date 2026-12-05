using System.Diagnostics;
using Microsoft.Win32;
using Pulse.Core.Gpu;
using Pulse.Core.Measurement;

namespace Pulse.Core.Monitor;

/// <summary>One reading of the whole PC, like NZXT CAM's dashboard. Null means this PC doesn't report it.</summary>
public sealed record Reading
{
    public double CpuLoad { get; init; }
    public double? CpuGhz { get; init; }
    public double? BoardTempC { get; init; }        // Windows' thermal zone (ACPI): close to the CPU on most PCs, not exact
    public double? GpuLoad { get; init; }
    public double? GpuTempC { get; init; }
    public double? GpuCoreMhz { get; init; }
    public double? GpuMemMhz { get; init; }
    public double? GpuPowerW { get; init; }
    public double? GpuPowerLimitW { get; init; }
    public double? GpuFanPercent { get; init; }
    public double? GpuFanRpm { get; init; }
    public double? VramUsed { get; init; }
    public double? VramTotal { get; init; }
    public string GpuLimit { get; init; }           // "Temperature", "Power" when the card is holding itself back
    public double RamUsed { get; init; }
    public double RamTotal { get; init; }
    public double? DiskBusy { get; init; }
    public double? NetDownBps { get; init; }
    public double? NetUpBps { get; init; }
    public IReadOnlyList<DriveReading> Drives { get; init; } = Array.Empty<DriveReading>();
    public IReadOnlyList<AppReading> TopApps { get; init; } = Array.Empty<AppReading>();
    public TimeSpan Uptime { get; init; }
}

public sealed record DriveReading(string Name, string Label, long Free, long Total, bool System);
public sealed record AppReading(string Name, double Cpu, long Memory);

/// <summary>
/// Samples the PC once a second while the Monitor page is open (and only then): CPU load and speed, the thermal zone,
/// the graphics card's load, temperature, clocks, power, fan and memory (NVIDIA through NVML, every card through
/// Windows' own adapter data), memory, drives, network and the apps using the most. Everything comes from Windows
/// and the graphics driver: no kernel driver is installed (anti-cheats flag those).
/// </summary>
public sealed class SystemMonitor : IDisposable
{
    readonly CpuMeter _cpu = new();
    readonly GpuMeter _gpu = new();
    readonly GpuSensors _sensors = new();
    readonly PdhSum _perf = new(@"\Processor Information(_Total)\% Processor Performance");
    readonly PdhSum _zone = new(@"\Thermal Zone Information(*)\High Precision Temperature");
    readonly PdhSum _zoneLow = new(@"\Thermal Zone Information(*)\Temperature");
    readonly PdhSum _idle = new(@"\PhysicalDisk(_Total)\% Idle Time");
    readonly PdhSum _down = new(@"\Network Interface(*)\Bytes Received/sec");
    readonly PdhSum _up = new(@"\Network Interface(*)\Bytes Sent/sec");
    readonly Dictionary<int, (TimeSpan Cpu, string Name)> _lastCpu = new();
    DateTime _lastAppsAt;
    IReadOnlyList<AppReading> _apps = Array.Empty<AppReading>();
    static readonly double BaseMhz = ReadBaseMhz();

    public static string CpuName { get; } = ReadCpuName();
    public static string GpuName => Nvml.CardName ?? _gpuName.Value;
    static readonly Lazy<string> _gpuName = new(ReadGpuName);

    public Reading Sample()
    {
        var mem = Native.Memory();
        double? ghz = _perf.Sample() is double p && BaseMhz > 0 ? BaseMhz * p / 100 / 1000 : null;
        double? zone = Kelvin(_zone.Sample(max: true), 10) ?? Kelvin(_zoneLow.Sample(max: true), 1);
        double? busy = _idle.Sample() is double idle ? Math.Clamp(100 - idle, 0, 100) / 100 : null;

        double? gpuTemp = _sensors.TemperatureC(), core = null, memClk = null, power = null, limit = null, fan = null, vramUsed = _sensors.VramBytes(), vramTotal = null;
        string throttle = null;
        if (Nvml.Device is IntPtr d)
        {
            try
            {
                if (Nvml.Temperature(d, 0, out var t) == 0) gpuTemp = t;
                if (Nvml.Clock(d, Nvml.ClockGraphics, out var c) == 0) core = c;
                if (Nvml.Clock(d, Nvml.ClockMemory, out var mc) == 0) memClk = mc;
                if (Nvml.PowerUsage(d, out var mw) == 0) power = mw / 1000.0;
                if (Nvml.EnforcedLimit(d, out var lw) == 0) limit = lw / 1000.0;
                if (Nvml.FanSpeed(d, out var f) == 0) fan = f;
                if (Nvml.Memory(d, out var m) == 0) { vramUsed = m.Used; vramTotal = m.Total; }
                if (Nvml.ThrottleReasons(d, out var r) == 0) throttle = ThrottleName(r);
            }
            catch { }
        }
        if (DateTime.UtcNow - _lastAppsAt > TimeSpan.FromSeconds(2)) { _apps = TopApps(); _lastAppsAt = DateTime.UtcNow; }

        return new Reading
        {
            CpuLoad = _cpu.Sample(), CpuGhz = ghz, BoardTempC = zone,
            GpuLoad = _gpu.Sample(), GpuTempC = gpuTemp, GpuCoreMhz = core, GpuMemMhz = memClk, GpuPowerW = power, GpuPowerLimitW = limit,
            GpuFanPercent = fan, VramUsed = vramUsed, VramTotal = vramTotal, GpuLimit = throttle,
            RamUsed = mem.ullTotalPhys - mem.ullAvailPhys, RamTotal = mem.ullTotalPhys,
            DiskBusy = busy, NetDownBps = _down.Sample(), NetUpBps = _up.Sample(),
            Drives = Drives(), TopApps = _apps, Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
        };
    }

    /// <summary>A thermal zone reading in tenths of Kelvin (or Kelvin) → °C, if it's a believable CPU-area temperature.</summary>
    internal static double? Kelvin(double? v, double scale)
    {
        if (v is not double k || k <= 0) return null;
        double c = k / scale - 273.15;
        return c is > 15 and < 115 ? Math.Round(c, 1) : null;
    }

    /// <summary>NVML's throttle reasons → what's holding the card back (only the ones that cost FPS).</summary>
    internal static string ThrottleName(ulong r)
    {
        const ulong SwPower = 0x4, HwSlowdown = 0x8, SwThermal = 0x20, HwThermal = 0x40, HwPowerBrake = 0x80;
        if ((r & (SwThermal | HwThermal)) != 0) return "Temperature";
        if ((r & (HwSlowdown | HwPowerBrake)) != 0) return "Hardware slowdown";
        if ((r & SwPower) != 0) return "Power limit";
        return null;
    }

    static IReadOnlyList<DriveReading> Drives()
    {
        var sys = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var list = new List<DriveReading>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                list.Add(new DriveReading(d.Name.TrimEnd('\\'), d.VolumeLabel, d.AvailableFreeSpace, d.TotalSize, d.Name.Equals(sys, StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
        }
        return list.OrderByDescending(x => x.System).ThenBy(x => x.Name).ToList();
    }

    /// <summary>The apps using the most CPU since the last look (2 s), with their memory.</summary>
    IReadOnlyList<AppReading> TopApps()
    {
        var now = new Dictionary<int, (TimeSpan, string)>();
        var byName = new Dictionary<string, (double Cpu, long Mem)>(StringComparer.OrdinalIgnoreCase);
        double seconds = _lastAppsAt == default ? 0 : (DateTime.UtcNow - _lastAppsAt).TotalSeconds;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == 0 || p.Id == 4) continue;
                var name = p.ProcessName;
                var cpu = p.TotalProcessorTime;
                now[p.Id] = (cpu, name);
                double share = seconds > 0 && _lastCpu.TryGetValue(p.Id, out var last) && last.Name == name
                    ? Math.Max(0, (cpu - last.Cpu).TotalSeconds / seconds / Environment.ProcessorCount) : 0;
                var cur = byName.GetValueOrDefault(name);
                byName[name] = (cur.Cpu + share, cur.Mem + p.WorkingSet64);
            }
            catch { }
            finally { p.Dispose(); }
        }
        _lastCpu.Clear();
        foreach (var kv in now) _lastCpu[kv.Key] = kv.Value;
        return byName.Where(kv => kv.Key is not "Idle" and not "System" and not "Memory Compression" and not "Registry")
            .OrderByDescending(kv => kv.Value.Cpu).ThenByDescending(kv => kv.Value.Mem).Take(6)
            .Select(kv => new AppReading(kv.Key, kv.Value.Cpu, kv.Value.Mem)).ToList();
    }

    static double ReadBaseMhz()
    {
        try { return Convert.ToDouble(Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")?.GetValue("~MHz") ?? 0); }
        catch { return 0; }
    }

    static string ReadCpuName()
    {
        try { return (Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Processor"; }
        catch { return "Processor"; }
    }

    static string ReadGpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            string best = null;
            foreach (var sub in key?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!int.TryParse(sub, out _)) continue;
                var name = key.OpenSubKey(sub)?.GetValue("DriverDesc") as string;
                if (string.IsNullOrEmpty(name) || name.Contains("Basic", StringComparison.OrdinalIgnoreCase) || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) continue;
                // A separate card beats the processor's built-in graphics.
                if (best == null || (!name.Contains("Intel", StringComparison.OrdinalIgnoreCase) && best.Contains("Intel", StringComparison.OrdinalIgnoreCase))) best = name;
            }
            return best ?? "Graphics card";
        }
        catch { return "Graphics card"; }
    }

    public void Dispose()
    {
        _gpu.Dispose(); _sensors.Dispose(); _perf.Dispose(); _zone.Dispose(); _zoneLow.Dispose(); _idle.Dispose(); _down.Dispose(); _up.Dispose();
    }
}
