using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Pulse.Core;

public enum CpuFamily { Other, X3dDualCcd, X3dSingleCcd, IntelHybrid }

/// <summary>
/// The kind of processor, because the same setting helps one and costs frames on another.
/// <para>
/// Dual-CCD Ryzen X3D (7900X3D, 7950X3D, 9900X3D, 9950X3D and the laptop 7945HX3D, 9955HX3D) have the extra cache on
/// one of their two dies. AMD's chipset driver ("3D V-Cache Performance Optimizer") parks the other die while a game
/// runs, using the Balanced power plan, Windows Game Mode and Xbox Game Bar's game detection. High performance or
/// Ultimate plans, keeping every core unparked, and turning Game Bar or Game Mode off all stop that, and games then
/// spread across both dies (community tests: 10 to 30% lower FPS). The 9950X3D2 has the cache on both dies, so none of
/// that applies to it.
/// </para>
/// <para>Intel hybrid (P and E cores): Intel's own fixes for Arrow Lake tune the Balanced plan, so it stays on Balanced.</para>
/// </summary>
public static class CpuKind
{
    static readonly Regex DualX3d = new(@"\b(7900X3D|7950X3D|9900X3D|9950X3D|7945HX3D|9955HX3D)\b(?!2)", RegexOptions.IgnoreCase);
    static readonly Regex AnyX3d = new(@"X3D", RegexOptions.IgnoreCase);

    /// <summary>From the processor's name and whether Windows sees cores of more than one efficiency class. For tests.</summary>
    public static CpuFamily Of(string name, bool hybridCores)
    {
        name ??= "";
        if (DualX3d.IsMatch(name)) return CpuFamily.X3dDualCcd;
        if (AnyX3d.IsMatch(name)) return CpuFamily.X3dSingleCcd;
        if (hybridCores && name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return CpuFamily.IntelHybrid;
        return CpuFamily.Other;
    }

    static readonly Lazy<CpuFamily> _now = new(() => { try { return Of(SystemInfo.Cpu, HasHybridCores()); } catch { return CpuFamily.Other; } });
    public static CpuFamily Now => _now.Value;
    public static bool DualCcdX3D => Now == CpuFamily.X3dDualCcd;
    public static bool IntelHybrid => Now == CpuFamily.IntelHybrid;

    /// <summary>Plain words for why a power or core setting is left alone on this processor, or null when it's fine.</summary>
    public static string KeepBalancedReason => Now switch
    {
        CpuFamily.X3dDualCcd => "Your Ryzen X3D keeps games on its cache cores using the Balanced plan and core parking. This would turn that off and can cost a lot of FPS.",
        CpuFamily.IntelHybrid => "Intel's own fixes for P-core and E-core processors tune the Balanced plan, so it's best left on Balanced.",
        _ => null,
    };

    // GetSystemCpuSetInformation: SYSTEM_CPU_SET_INFORMATION, EfficiencyClass at byte 18 of each entry.
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetSystemCpuSetInformation(IntPtr info, uint length, out uint returned, IntPtr process, uint flags);

    static bool HasHybridCores()
    {
        GetSystemCpuSetInformation(IntPtr.Zero, 0, out uint need, IntPtr.Zero, 0);
        if (need == 0) return false;
        var buf = Marshal.AllocHGlobal((int)need);
        try
        {
            if (!GetSystemCpuSetInformation(buf, need, out uint got, IntPtr.Zero, 0)) return false;
            var classes = new HashSet<byte>();
            int off = 0;
            while (off + 19 <= got)
            {
                int size = Marshal.ReadInt32(buf, off);
                if (size <= 0) break;
                classes.Add(Marshal.ReadByte(buf, off + 18));
                off += size;
            }
            return classes.Count > 1;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
