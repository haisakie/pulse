using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Pulse.Core.Mouse;

namespace Pulse.Core.Pads;

/// <summary>A PlayStation controller plugged in or paired, as found (not opened yet).</summary>
public sealed record PadInfo(string Path, PadKind Kind, bool Bluetooth, int InputLength, int OutputLength, int FeatureLength)
{
    public string Name => PadReports.Name(Kind);
}

/// <summary>
/// An opened PlayStation controller: its reports come in on a thread of their own, and rumble and light reports go
/// out. Only Sony's controllers are ever opened (see <see cref="PadReports.KindOf"/>), only through Windows' HID
/// functions, the same way a browser's WebHID would.
/// </summary>
public sealed class PadDevice : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);
    [DllImport("hid.dll")] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buffer, int length);
    [DllImport("hid.dll")] static extern bool HidD_SetNumInputBuffers(SafeFileHandle h, int count);

    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;

    /// <summary>Every PlayStation controller connected now.</summary>
    public static List<PadInfo> Find()
    {
        var found = new List<PadInfo>();
        foreach (var d in Hid.List())
        {
            if (PadReports.KindOf(d.VendorId, d.ProductId) is not { } kind) continue;
            // The gamepad collection (generic desktop, game pad).
            var c = d.Collections.FirstOrDefault(x => x.UsagePage == 0x01 && x.Usage == 0x05);
            if (c == null || c.InputLength <= 0) continue;
            // Over USB the report is 64 bytes; Bluetooth's are longer (they carry a CRC, and the DS4's carry sound).
            found.Add(new PadInfo(c.Path, kind, c.InputLength != 64, c.InputLength, c.OutputLength, c.FeatureLength));
        }
        return found;
    }

    public PadInfo Info { get; }
    /// <summary>Opened only by Vanta: games can't open it too, so they only see the Xbox controller.</summary>
    public bool Exclusive { get; }
    public PadState State { get; } = new();
    /// <summary>A report was read into <see cref="State"/> (on the reading thread).</summary>
    public event Action<PadDevice> Changed;
    /// <summary>The controller went away (unplugged, turned off, out of range).</summary>
    public event Action<PadDevice> Lost;

    readonly SafeFileHandle _h;
    readonly FileStream _fs;
    readonly CancellationTokenSource _stop = new();
    readonly object _writeGate = new();
    PadOutput _sent;
    bool _sentAny;
    byte _seq;

    public PadDevice(PadInfo info, bool exclusive)
    {
        Info = info;
        if (exclusive)
        {
            _h = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            Exclusive = !_h.IsInvalid;
            if (!Exclusive) _h.Dispose();
        }
        // Something else has it (Steam, DS4Windows, a game): share it.
        if (!Exclusive) _h = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (_h.IsInvalid) { _h.Dispose(); throw new IOException($"Windows didn't let Vanta open the {info.Name}."); }
        try { HidD_SetNumInputBuffers(_h, 8); } catch { }
        _fs = new FileStream(_h, FileAccess.ReadWrite, 0, true);
        // Over Bluetooth a pad sends a short report until something reads its calibration; then it sends the full one.
        if (info.Bluetooth) try { var f = new byte[Math.Max(info.FeatureLength, 64)]; f[0] = PadReports.FullReportFeature(info.Kind); HidD_GetFeature(_h, f, f.Length); } catch { }
        _ = Task.Run(ReadLoop);
    }

    async Task ReadLoop()
    {
        var buf = new byte[Math.Max(Info.InputLength, 64)];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int n = await _fs.ReadAsync(buf, _stop.Token);
                if (n <= 1) break;
                bool ok;
                lock (State) ok = PadReports.Parse(Info.Kind, buf[0], buf.AsSpan(1, n - 1), State);
                if (ok) try { Changed?.Invoke(this); } catch { }
            }
        }
        catch { }
        if (!_stop.IsCancellationRequested) try { Lost?.Invoke(this); } catch { }
    }

    /// <summary>Sets rumble and lights (skipped when nothing changed). Safe from any thread.</summary>
    public void Send(PadOutput o)
    {
        lock (_writeGate)
        {
            if (_sentAny && o.Same(_sent)) return;
            bool first = !_sentAny;
            var report = PadReports.Output(Info.Kind, Info.Bluetooth, o, first, _seq++);
            try
            {
                if (Info.Bluetooth && Info.Kind == PadKind.DualShock4)
                {
                    // The DS4's Bluetooth output is longer on paper (sound reports share it), so the light/rumble report
                    // goes through the control channel at its own length, the way DS4Windows sends it.
                    if (!HidD_SetOutputReport(_h, report, report.Length)) Write(report);
                }
                else Write(report);
                _sent = o;
                _sentAny = true;
            }
            catch { }
        }
    }

    void Write(byte[] report)
    {
        // Windows wants exactly the collection's output length.
        var buf = report.Length >= Info.OutputLength ? report : report.Concat(new byte[Info.OutputLength - report.Length]).ToArray();
        _fs.Write(buf, 0, buf.Length);
    }

    public void Dispose()
    {
        _stop.Cancel();
        // Stop any rumble before letting go (a game that quits mid-rumble would leave it buzzing).
        try { var o = _sent; o.Strong = o.Weak = 0; _sentAny = false; Send(o); } catch { }
        try { _fs.Dispose(); } catch { }
        try { _h.Dispose(); } catch { }
    }
}
