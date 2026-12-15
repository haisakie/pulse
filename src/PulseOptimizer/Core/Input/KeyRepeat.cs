using System.Runtime.InteropServices;

namespace Pulse.Core.Input;

/// <summary>
/// Key repeat through Windows' FilterKeys, the way FilterKeys Setter does it: one SystemParametersInfo call, so held
/// keys repeat sooner and faster than the Keyboard settings slider allows. Windows keeps it (it survives a restart);
/// Vanta doesn't need to keep running. Slow keys and bounce keys stay off, and so does the "hold Shift for 8 seconds"
/// shortcut, which would otherwise pop up mid-game.
/// </summary>
public static class KeyRepeat
{
    [StructLayout(LayoutKind.Sequential)]
    public struct FILTERKEYS
    {
        public uint cbSize, dwFlags, iWaitMSec, iDelayMSec, iRepeatMSec, iBounceMSec;
    }

    [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint param, ref FILTERKEYS pv, uint winIni);

    const uint SPI_GETFILTERKEYS = 0x0032, SPI_SETFILTERKEYS = 0x0033, SPIF_UPDATEINIFILE = 0x01, SPIF_SENDCHANGE = 0x02;
    public const uint On = 0x01, Available = 0x02, HotkeyActive = 0x04, ConfirmHotkey = 0x08, HotkeySound = 0x10, Indicator = 0x20, ClickOn = 0x40;

    /// <summary>The ranges Vanta allows: delay before the first repeat, and time between repeats (milliseconds).</summary>
    public const int MinDelay = 0, MaxDelay = 1000, MinRepeat = 5, MaxRepeat = 500;

    /// <summary>Ready-made settings: name, delay before repeating, time between repeats.</summary>
    public static readonly (string Name, int Delay, int Repeat)[] Presets =
    {
        ("Quick", 200, 25),
        ("Fast", 150, 15),
        ("Fastest", 100, 8),
    };

    public static FILTERKEYS Read()
    {
        var fk = new FILTERKEYS { cbSize = (uint)Marshal.SizeOf<FILTERKEYS>() };
        if (!SystemParametersInfo(SPI_GETFILTERKEYS, fk.cbSize, ref fk, 0))
            throw new InvalidOperationException("Windows didn't say how FilterKeys is set (error " + Marshal.GetLastWin32Error() + ").");
        return fk;
    }

    public static void Write(FILTERKEYS fk)
    {
        fk.cbSize = (uint)Marshal.SizeOf<FILTERKEYS>();
        if (!SystemParametersInfo(SPI_SETFILTERKEYS, fk.cbSize, ref fk, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            throw new InvalidOperationException("Windows refused the key repeat setting (error " + Marshal.GetLastWin32Error() + ").");
    }

    /// <summary>
    /// FilterKeys set to repeat after <paramref name="delay"/> ms, every <paramref name="repeat"/> ms, built from what's
    /// there now: on, with slow keys, bounce keys, the Shift shortcut, its sound, the tray icon and the click turned off.
    /// </summary>
    public static FILTERKEYS Build(FILTERKEYS now, int delay, int repeat) => new()
    {
        cbSize = (uint)Marshal.SizeOf<FILTERKEYS>(),
        dwFlags = (now.dwFlags & ~(HotkeyActive | ConfirmHotkey | HotkeySound | Indicator | ClickOn)) | On | Available,
        iWaitMSec = 0,     // slow keys: keys count the moment they're pressed
        iBounceMSec = 0,   // bounce keys: quick double presses aren't ignored
        iDelayMSec = (uint)Math.Clamp(delay, MinDelay, MaxDelay),
        iRepeatMSec = (uint)Math.Clamp(repeat, MinRepeat, MaxRepeat),
    };

    /// <summary>Is FilterKeys on with Vanta's kind of setting (repeat only, keys accepted at once)?</summary>
    public static bool IsVantaStyle(FILTERKEYS fk) => (fk.dwFlags & On) != 0 && fk.iWaitMSec == 0 && fk.iBounceMSec == 0 && fk.iRepeatMSec > 0;

    /// <summary>Repeats per second for a time between repeats.</summary>
    public static double PerSecond(int repeat) => repeat <= 0 ? 0 : 1000.0 / repeat;
}

/// <summary>What Vanta changed on the Keyboard page, so it can be put back exactly.</summary>
public class KeyboardSettings
{
    public bool Saved { get; set; }
    public uint OldFlags { get; set; }
    public uint OldWait { get; set; }
    public uint OldDelay { get; set; }
    public uint OldRepeat { get; set; }
    public uint OldBounce { get; set; }
    /// <summary>The last delay and repeat picked (kept while it's off, so turning it on again picks them up).</summary>
    public int Delay { get; set; } = 150;
    public int Repeat { get; set; } = 15;

    public void Remember(KeyRepeat.FILTERKEYS fk)
    {
        if (Saved) return;
        (OldFlags, OldWait, OldDelay, OldRepeat, OldBounce, Saved) = (fk.dwFlags, fk.iWaitMSec, fk.iDelayMSec, fk.iRepeatMSec, fk.iBounceMSec, true);
    }

    public KeyRepeat.FILTERKEYS Original() => new() { dwFlags = OldFlags, iWaitMSec = OldWait, iDelayMSec = OldDelay, iRepeatMSec = OldRepeat, iBounceMSec = OldBounce };
}
