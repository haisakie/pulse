using System.Runtime.InteropServices;

namespace Pulse.Core.Clips;

/// <summary>
/// Whether a screen is in Windows HDR, and how bright Windows shows normal (SDR) white on it. Read from Windows'
/// display settings (the same ones Settings › Display › HDR shows); nothing is changed.
///
/// Why it matters for clips: with HDR on, Windows hands a recorder the picture in HDR. Squeezed into a normal video
/// the way it was, everything brighter than SDR white turned flat white (a Roblox clip came out blown out).
/// Knowing the SDR white level lets Vanta's encoder bring the picture back to normal brightness on the graphics card.
/// </summary>
public static class HdrDisplay
{
    public readonly record struct Info(bool Hdr, double SdrWhiteNits);

    /// <summary>The screen a window is on.</summary>
    public static Info ForWindow(IntPtr hwnd) => hwnd == IntPtr.Zero ? default : ForMonitor(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST));

    /// <summary>The n-th screen in Windows' own order (0 = the first).</summary>
    public static Info ForScreenIndex(int index)
    {
        var mon = MonitorAt(index);
        return mon == IntPtr.Zero ? default : ForMonitor(mon);
    }

    /// <summary>The n-th screen's handle in Windows' order, or zero.</summary>
    public static IntPtr MonitorAt(int index)
    {
        var list = new List<IntPtr>();
        try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { list.Add(m); return true; }, IntPtr.Zero); } catch { }
        return index >= 0 && index < list.Count ? list[index] : IntPtr.Zero;
    }

    public static Info ForMonitor(IntPtr monitor)
    {
        try
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi)) return default;
            string device = mi.szDevice;

            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0) return default;
            var paths = new DISPLAYCONFIG_PATH_INFO[np];
            var modes = new DISPLAYCONFIG_MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return default;

            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                src.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                src.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                src.header.adapterId = p.sourceInfo.adapterId;
                src.header.id = p.sourceInfo.id;
                if (DisplayConfigGetDeviceInfo(ref src) != 0) continue;
                if (!string.Equals(src.viewGdiDeviceName, device, StringComparison.OrdinalIgnoreCase)) continue;

                var color = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                color.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                color.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                color.header.adapterId = p.targetInfo.adapterId;
                color.header.id = p.targetInfo.id;
                if (DisplayConfigGetDeviceInfo(ref color) != 0) return default;
                bool hdr = (color.value & 0x2) != 0; // advancedColorEnabled

                double white = 80;
                var sdr = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
                sdr.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                sdr.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SDR_WHITE_LEVEL>();
                sdr.header.adapterId = p.targetInfo.adapterId;
                sdr.header.id = p.targetInfo.id;
                // SDRWhiteLevel is in thousandths of 80 nits (1000 = 80 nits).
                if (DisplayConfigGetDeviceInfo(ref sdr) == 0 && sdr.SDRWhiteLevel > 0) white = sdr.SDRWhiteLevel / 1000.0 * 80.0;
                return new Info(hdr, Math.Clamp(white, 80, 2000));
            }
        }
        catch { }
        return default;
    }

    // --- Windows display settings (user32) ---
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const uint QDC_ONLY_ACTIVE_PATHS = 2;
    const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    const int DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9;
    const int DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL = 11;

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint numModes, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SDR_WHITE_LEVEL info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_RATIONAL { public uint Numerator, Denominator; }
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
        public uint scaling; public DISPLAYCONFIG_RATIONAL refreshRate; public uint scanLineOrdering; public int targetAvailable; public uint statusFlags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_PATH_INFO { public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo; public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo; public uint flags; }

    // 64 bytes: infoType, id, adapterId, then a 48-byte union (the largest member, the target mode).
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct DISPLAYCONFIG_MODE_INFO { [FieldOffset(0)] public uint infoType; }

    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_DEVICE_INFO_HEADER { public int type; public uint size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint value;          // bit 0 supported, bit 1 enabled, bit 2 wide colour forced, bit 3 forcibly disabled
        public uint colorEncoding;
        public uint bitsPerColorChannel;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_SDR_WHITE_LEVEL { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint SDRWhiteLevel; }
}
