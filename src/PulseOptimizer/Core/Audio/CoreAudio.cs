using System.Runtime.InteropServices;

namespace Pulse.Core.Audio;

/// <summary>
/// Windows' Core Audio (WASAPI) as the sound boost needs it: playback devices, each app's sound session on a device
/// (its own volume, which can only go down), and a stream that plays sound out.
/// </summary>
internal static class CoreAudio
{
    public const int Rate = 48000;

    /// <summary>Playback devices that are turned on: Windows' id and the name Windows shows (the same reader Clips uses for microphones).</summary>
    public static List<(string Id, string Name)> PlaybackDevices() => Pulse.Core.Clips.AudioCapture.PlaybackDevices();

    /// <summary>The playback device Windows plays everything on (its id), or null.</summary>
    public static string DefaultPlayback() => Pulse.Core.Clips.AudioCapture.DefaultPlaybackId();

    public static IMMDevice Device(string id)
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        if (!string.IsNullOrEmpty(id) && en.GetDevice(id, out var d) == 0) return d;
        Check(en.GetDefaultAudioEndpoint(0, 0, out var def));
        return def;
    }

    static string Name(IMMDevice d)
    {
        try
        {
            if (d.OpenPropertyStore(0, out var store) != 0) return null;
            var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            if (store.GetValue(ref key, out var v) != 0) return null;
            try { return v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null; }
            finally { PropVariantClear(ref v); }
        }
        catch { return null; }
    }

    /// <summary>
    /// Sets the volume (0 to 1) of every sound session the given processes have on a device. Windows applies this
    /// before anything else hears the app, so it's how each app's share of the boost is set. Returns how many it set.
    /// </summary>
    public static int SetAppVolume(string deviceId, ISet<int> pids, float volume) => Sta.Run(() => SetAppVolumeCore(deviceId, pids, volume));

    static int SetAppVolumeCore(string deviceId, ISet<int> pids, float volume)
    {
        int done = 0;
        try
        {
            var d = Device(deviceId);
            var iid = typeof(IAudioSessionManager2).GUID;
            if (d.Activate(ref iid, 23, IntPtr.Zero, out var mgrObj) != 0) return 0;
            var mgr = (IAudioSessionManager2)mgrObj;
            if (mgr.GetSessionEnumerator(out var sessions) != 0) return 0;
            sessions.GetCount(out int count);
            var ctx = Guid.Empty;
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var ctl) != 0 || ctl is not IAudioSessionControl2 c2) continue;
                if (c2.GetProcessId(out uint pid) != 0 || !pids.Contains((int)pid)) continue;
                if (ctl is ISimpleAudioVolume vol && vol.SetMasterVolume(Math.Clamp(volume, 0f, 1f), ref ctx) == 0) done++;
            }
        }
        catch { }
        return done;
    }

    /// <summary>An app with sound on one of the playback devices: its process, program name and friendly name.</summary>
    public sealed record AppSound(int Pid, string Program, string Name, string DeviceId, string DeviceName, bool Playing);

    /// <summary>
    /// Every app with sound on any playback device (not only the default one: with Voicemeeter, apps are often sent
    /// to different inputs). Playing ones first. Vanta itself and Windows' system sounds are left out.
    /// </summary>
    public static List<AppSound> AppsWithSound() => Sta.Run(() =>
    {
        var list = new List<AppSound>();
        foreach (var (id, devName) in Pulse.Core.Clips.AudioCapture.PlaybackDevices())
        {
            try
            {
                var d = Device(id);
                var iid = typeof(IAudioSessionManager2).GUID;
                if (d.Activate(ref iid, 23, IntPtr.Zero, out var mgrObj) != 0) continue;
                if (((IAudioSessionManager2)mgrObj).GetSessionEnumerator(out var sessions) != 0) continue;
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var ctl) != 0 || ctl is not IAudioSessionControl2 c2) continue;
                    if (c2.GetState(out int state) != 0 || state == 2 /*expired*/) continue;
                    if (c2.IsSystemSoundsSession() == 0) continue;
                    if (c2.GetProcessId(out uint pid) != 0 || pid == 0 || pid == Environment.ProcessId) continue;
                    string program, name;
                    try
                    {
                        using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                        program = p.ProcessName;
                        string desc = null;
                        try { desc = p.MainModule?.FileVersionInfo.FileDescription; } catch { }
                        name = string.IsNullOrWhiteSpace(desc) ? program : desc.Trim();
                    }
                    catch { continue; }
                    if (program.Equals("audiodg", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new AppSound((int)pid, program, name.Length > 40 ? name[..40].Trim() : name, id, devName, state == 1));
                }
            }
            catch { }
        }
        return list.OrderByDescending(a => a.Playing).ToList();
    });

    public static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    // ───────── COM ─────────

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [StructLayout(LayoutKind.Sequential)] internal struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Sequential)] internal struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute(bool mute, ref Guid ctx);
        [PreserveSig] int GetMute(out bool mute);
    }
}
