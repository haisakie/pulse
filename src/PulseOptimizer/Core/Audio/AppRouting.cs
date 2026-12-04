using System.Runtime.InteropServices;

namespace Pulse.Core.Audio;

/// <summary>
/// Which playback device one app plays on: the same setting as Windows' "App volume and device preferences" page
/// (Settings → System → Sound → Volume mixer), set from code the way EarTrumpet does. Windows keeps it per app (by
/// program file), so it survives the app restarting; clearing it puts the app back on the default device.
/// </summary>
public static class AppRouting
{
    const string Prefix = @"\\?\SWD#MMDEVAPI#";
    const string Suffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    /// <summary>Sends this process's sound to the device (a Windows playback device id), or back to the default (null).</summary>
    public static bool Set(int pid, string deviceId)
    {
        var f = Factory();
        if (f == null) return false;
        IntPtr h = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrEmpty(deviceId)) WindowsCreateString(Prefix + deviceId + Suffix, (Prefix + deviceId + Suffix).Length, out h);
            bool ok = true;
            // Both roles apps use for music and video (console and multimedia).
            foreach (int role in new[] { 0, 1 })
                ok &= (f.New != null ? f.New.SetPersistedDefaultAudioEndpoint((uint)pid, 0, role, h) : f.Old.SetPersistedDefaultAudioEndpoint((uint)pid, 0, role, h)) >= 0;
            return ok;
        }
        catch { return false; }
        finally { if (h != IntPtr.Zero) WindowsDeleteString(h); }
    }

    /// <summary>The device id this process is sent to, or null when it plays on the default device.</summary>
    public static string Get(int pid)
    {
        var f = Factory();
        if (f == null) return null;
        try
        {
            int hr = f.New != null ? f.New.GetPersistedDefaultAudioEndpoint((uint)pid, 0, 1, out var h) : f.Old.GetPersistedDefaultAudioEndpoint((uint)pid, 0, 1, out h);
            if (hr < 0 || h == IntPtr.Zero) return null;
            try { return Strip(Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out _))); }
            finally { WindowsDeleteString(h); }
        }
        catch { return null; }
    }

    /// <summary>"\\?\SWD#MMDEVAPI#{id}#{…}" → "{id}" (what Windows' device lists use).</summary>
    internal static string Strip(string full)
    {
        if (string.IsNullOrEmpty(full)) return null;
        if (full.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) full = full[Prefix.Length..];
        if (full.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) full = full[..^Suffix.Length];
        return full.Length == 0 ? null : full;
    }

    /// <summary>Per-app device switching is in Windows 10 April 2018 (build 17134) and later.</summary>
    public static bool Supported => Environment.OSVersion.Version.Build >= 17134;

    sealed record Factories(IPolicyNew New, IPolicyOld Old);
    static Factories _factory;
    static bool _tried;

    static Factories Factory()
    {
        if (_tried) return _factory;
        _tried = true;
        if (!Supported) return null;
        IntPtr cls = IntPtr.Zero;
        try
        {
            const string name = "Windows.Media.Internal.AudioPolicyConfig";
            WindowsCreateString(name, name.Length, out cls);
            // Windows 11 / Windows 10 21H2 and later use one interface, earlier builds another.
            var iid = typeof(IPolicyNew).GUID;
            if (RoGetActivationFactory(cls, ref iid, out var p) >= 0 && p != IntPtr.Zero)
                return _factory = new Factories((IPolicyNew)Marshal.GetObjectForIUnknown(p), null);
            iid = typeof(IPolicyOld).GUID;
            if (RoGetActivationFactory(cls, ref iid, out p) >= 0 && p != IntPtr.Zero)
                return _factory = new Factories(null, (IPolicyOld)Marshal.GetObjectForIUnknown(p));
        }
        catch { }
        finally { if (cls != IntPtr.Zero) WindowsDeleteString(cls); }
        return null;
    }

    [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    // Both interfaces: IInspectable's three methods, nineteen this doesn't use, then the three it does.
    [ComImport, Guid("ab3d4648-e242-459f-b02f-541c70306324"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyNew
    {
        void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
        void U1(); void U2(); void U3(); void U4(); void U5(); void U6(); void U7(); void U8(); void U9(); void U10();
        void U11(); void U12(); void U13(); void U14(); void U15(); void U16(); void U17(); void U18(); void U19();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint pid, int flow, int role, IntPtr deviceId);
        [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint pid, int flow, int role, out IntPtr deviceId);
        [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
    }

    [ComImport, Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyOld
    {
        void GetIids(); void GetRuntimeClassName(); void GetTrustLevel();
        void U1(); void U2(); void U3(); void U4(); void U5(); void U6(); void U7(); void U8(); void U9(); void U10();
        void U11(); void U12(); void U13(); void U14(); void U15(); void U16(); void U17(); void U18(); void U19();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint pid, int flow, int role, IntPtr deviceId);
        [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint pid, int flow, int role, out IntPtr deviceId);
        [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
    }
}
