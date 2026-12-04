using System.Runtime.InteropServices;
using Pulse.Core.Clips;

namespace Pulse.Core.Audio;

/// <summary>What the sound boost is set to (kept with Vanta's settings).</summary>
public sealed class SoundBoostSettings
{
    /// <summary>The virtual playback device the boosted apps are sent to (VB-Cable's "CABLE Input", a Voicemeeter input...).</summary>
    public string CableId { get; set; }
    /// <summary>Vanta picks the cable itself (on unless someone chose one by hand).</summary>
    public bool AutoCable { get; set; } = true;
    public string CableName { get; set; }
    /// <summary>Where the boosted sound plays: a playback device id, or null for Windows' default.</summary>
    public string OutputId { get; set; }
    /// <summary>Boosted apps by program name (without .exe) → how loud: 1.0 is normal, up to <see cref="SoundBoost.MaxGain"/>.</summary>
    public Dictionary<string, double> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Makes chosen apps louder than Windows allows (its mixer stops at 100%). Windows applies an app's volume before
/// anything can capture it, so the app can't simply be captured, muted and played again. Instead, like the dedicated
/// tools do: the app is sent to a virtual cable nobody listens to, Vanta captures the cable, raises it (with a limiter
/// so loud parts never crackle) and plays it on your real output. Each app's own level is set with its Windows volume
/// on the cable (the loudest boosted app at 100%, the others in proportion).
/// </summary>
public sealed class SoundBoost : IDisposable
{
    public const double MaxGain = 3.0;

    AudioCapture _capture;
    AudioOut _out;
    readonly Limiter _limiter = new();
    volatile float _gain = 1f;
    public string Error => _out?.Error ?? _capture?.Error;

    /// <summary>The boost the whole cable gets (the loudest app's).</summary>
    public float Gain { get => _gain; set => _gain = (float)Math.Clamp(value, 1, MaxGain); }

    public void Start(string cableId, string outputId)
    {
        _capture = AudioCapture.Loopback(cableId);
        _capture.Start();
        _out = new AudioOut(outputId, Fill);
        _out.Start();
    }

    // Kept small so the boosted sound is only a few hundredths of a second behind (fine for music and video).
    const int MaxQueued = CoreAudio.Rate * 2 * 60 / 1000, Settle = CoreAudio.Rate * 2 * 25 / 1000;

    int Fill(float[] buffer, int count)
    {
        var c = _capture;
        if (c == null) return 0;
        if (c.Queued > MaxQueued) c.Trim(Settle); // the two clocks drift a little: never let delay build up
        int got = c.Read(buffer, count);
        _limiter.Process(buffer, got, _gain);
        return got;
    }

    public void Dispose()
    {
        try { _out?.Dispose(); } catch { }
        try { _capture?.Dispose(); } catch { }
        _out = null; _capture = null;
    }

    // ───────── choosing the cable ─────────

    public enum CableKind { None, VbCable, VoicemeeterAux, VoicemeeterVaio3, VoicemeeterMain, OtherVirtual }

    /// <summary>
    /// What kind of device this is, from the driver's part of its name (in brackets), so devices renamed in Windows
    /// ("Speakers (VB-Audio Voicemeeter VAIO)") are still recognized.
    /// </summary>
    public static CableKind Kind(string name)
    {
        var n = name ?? "";
        bool Has(string x) => n.Contains(x, StringComparison.OrdinalIgnoreCase);
        if (Has("Voicemeeter"))
            return Has("AUX") ? CableKind.VoicemeeterAux : Has("VAIO3") ? CableKind.VoicemeeterVaio3 : CableKind.VoicemeeterMain;
        if (Has("Virtual Cable") || Has("CABLE Input") || Has("CABLE-A") || Has("CABLE-B") || Has("Hi-Fi Cable")) return CableKind.VbCable;
        if (Has("VB-Audio") || Has("Virtual")) return CableKind.OtherVirtual;
        return CableKind.None;
    }

    /// <summary>Virtual playback devices: VB-Cable, Voicemeeter's inputs and other VB-Audio devices.</summary>
    public static bool IsVirtual(string name) => Kind(name) != CableKind.None;

    /// <summary>
    /// The cable to use, found automatically: VB-Cable first (nothing plays it unless something listens to CABLE
    /// Output), then Voicemeeter's spare inputs (AUX, VAIO3). Never Voicemeeter's main input or the device Windows
    /// plays everything on: everything already goes there, so boosting through it would loop or do nothing.
    /// </summary>
    public static (string Id, string Name)? Suggest(IEnumerable<(string Id, string Name)> devices, string defaultId)
    {
        int Rank(CableKind k) => k switch { CableKind.VbCable => 0, CableKind.VoicemeeterAux => 1, CableKind.VoicemeeterVaio3 => 2, _ => 99 };
        var best = devices.Where(d => d.Id != defaultId && Rank(Kind(d.Name)) < 99).OrderBy(d => Rank(Kind(d.Name))).FirstOrDefault();
        return best.Id == null ? null : ((string Id, string Name)?)best;
    }

    /// <summary>Why this setup can't work (null when it can): the boosted sound must never be played back into the cable.</summary>
    public static string Problem(string cableId, string cableName, string outputId, string defaultId)
    {
        if (string.IsNullOrEmpty(cableId))
            return "No spare virtual cable found. Install VB-Cable (free), or use one of Voicemeeter's spare inputs (AUX or VAIO3).";
        if (cableId == defaultId)
            return "That device is the one Windows plays everything on, so it can't be the cable. Vanta picks a spare one automatically.";
        if (Kind(cableName) == CableKind.VoicemeeterMain)
            return "That's Voicemeeter's main input (everything already plays through it). Use VB-Cable or Voicemeeter's AUX input instead.";
        var output = string.IsNullOrEmpty(outputId) ? defaultId : outputId;
        if (output == cableId) return "The boosted sound can't play on the cable it comes from. Pick a different output.";
        return null;
    }

    /// <summary>Each boosted app's own Windows volume on the cable: the loudest at 100%, the rest in proportion.</summary>
    public static (double Master, Dictionary<string, float> AppVolumes) Levels(IReadOnlyDictionary<string, double> apps)
    {
        double master = apps.Count == 0 ? 1 : Math.Clamp(apps.Values.Max(), 1, MaxGain);
        var vols = apps.ToDictionary(kv => kv.Key, kv => (float)Math.Clamp(Math.Clamp(kv.Value, 1, MaxGain) / master, 0, 1), StringComparer.OrdinalIgnoreCase);
        return (master, vols);
    }
}

/// <summary>
/// Raises the sound and keeps it under full scale: when a peak would go over, the level comes down at once and
/// eases back over a fraction of a second, so loud parts get a little quieter instead of crackling.
/// </summary>
public sealed class Limiter
{
    public const float Ceiling = 0.97f;
    float _env = 1f;
    static readonly float Release = 1f - (float)Math.Exp(-1.0 / (0.15 * CoreAudio.Rate)); // ~150 ms back up

    /// <summary>Applies <paramref name="gain"/> to <paramref name="count"/> interleaved stereo floats, limited.</summary>
    public void Process(float[] buf, int count, float gain)
    {
        for (int i = 0; i + 1 < count; i += 2)
        {
            float l = buf[i] * gain, r = buf[i + 1] * gain;
            float peak = Math.Max(Math.Abs(l), Math.Abs(r));
            float target = peak > Ceiling ? Ceiling / peak : 1f;
            _env = target < _env ? target : _env + (target - _env) * Release;
            buf[i] = Math.Clamp(l * _env, -Ceiling, Ceiling);
            buf[i + 1] = Math.Clamp(r * _env, -Ceiling, Ceiling);
        }
    }
}

/// <summary>Plays 48 kHz stereo float sound on a playback device (WASAPI, shared), pulling it from a callback.</summary>
public sealed class AudioOut : IDisposable
{
    readonly string _deviceId;
    readonly Func<float[], int, int> _fill;
    Thread _thread;
    volatile bool _stop;
    public string Error { get; private set; }

    public AudioOut(string deviceId, Func<float[], int, int> fill) { _deviceId = deviceId; _fill = fill; }

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Vanta sound boost", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    void Loop()
    {
        while (!_stop)
        {
            try { PlayUntilLost(); }
            catch (Exception ex) { Error = ex.Message; }
            for (int i = 0; i < 10 && !_stop; i++) Thread.Sleep(100); // device gone or changed: try again shortly
        }
    }

    const int AUTOCONVERT = unchecked((int)0x80000000), SRC_DEFAULT_QUALITY = 0x08000000;

    void PlayUntilLost()
    {
        var device = CoreAudio.Device(_deviceId);
        var iid = typeof(CoreAudio.IAudioClient).GUID;
        CoreAudio.Check(device.Activate(ref iid, 23, IntPtr.Zero, out var obj));
        var client = (CoreAudio.IAudioClient)obj;
        var fmt = new CoreAudio.WAVEFORMATEX { wFormatTag = 3, nChannels = 2, nSamplesPerSec = CoreAudio.Rate, wBitsPerSample = 32, nBlockAlign = 8, nAvgBytesPerSec = CoreAudio.Rate * 8 };
        var fmtPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<CoreAudio.WAVEFORMATEX>());
        try
        {
            Marshal.StructureToPtr(fmt, fmtPtr, false);
            CoreAudio.Check(client.Initialize(0, AUTOCONVERT | SRC_DEFAULT_QUALITY, 400_000 /*40 ms*/, 0, fmtPtr, IntPtr.Zero));
            CoreAudio.Check(client.GetBufferSize(out uint size));
            var riid = typeof(CoreAudio.IAudioRenderClient).GUID;
            CoreAudio.Check(client.GetService(ref riid, out var rObj));
            var render = (CoreAudio.IAudioRenderClient)rObj;
            var scratch = new float[size * 2];
            CoreAudio.Check(client.Start());
            Error = null;
            try
            {
                while (!_stop)
                {
                    Thread.Sleep(4);
                    if (client.GetCurrentPadding(out uint padding) < 0) return; // device lost
                    uint free = size - padding;
                    if (free == 0) continue;
                    int got = _fill(scratch, (int)free * 2);
                    if (got < 2) continue; // nothing new yet: let the device play what it has
                    uint frames = (uint)(got / 2);
                    if (render.GetBuffer(frames, out var data) < 0) return;
                    Marshal.Copy(scratch, 0, data, (int)frames * 2);
                    render.ReleaseBuffer(frames, 0);
                }
            }
            finally
            {
                client.Stop();
                Marshal.ReleaseComObject(render);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(fmtPtr);
            Marshal.ReleaseComObject(client);
            Marshal.ReleaseComObject(device);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(1000);
    }
}
