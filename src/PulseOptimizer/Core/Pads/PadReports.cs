namespace Pulse.Core.Pads;

public enum PadKind { DualShock4, DualSense, DualSenseEdge }

/// <summary>Every button a PlayStation controller has (the Edge's extra ones too).</summary>
[Flags]
public enum PadButton : uint
{
    None = 0,
    Cross = 1 << 0, Circle = 1 << 1, Square = 1 << 2, Triangle = 1 << 3,
    L1 = 1 << 4, R1 = 1 << 5, L2 = 1 << 6, R2 = 1 << 7,
    Share = 1 << 8, Options = 1 << 9, L3 = 1 << 10, R3 = 1 << 11,
    PS = 1 << 12, Touchpad = 1 << 13, Mute = 1 << 14,
    Up = 1 << 15, Down = 1 << 16, Left = 1 << 17, Right = 1 << 18,
    FnLeft = 1 << 19, FnRight = 1 << 20, PaddleLeft = 1 << 21, PaddleRight = 1 << 22,
}

public struct PadTouch
{
    public bool Down;
    public byte Id;
    public int X, Y;
}

/// <summary>One moment of a controller: sticks and triggers 0–255 (128 is the middle), buttons, touchpad, motion, battery.</summary>
public sealed class PadState
{
    public byte LX = 128, LY = 128, RX = 128, RY = 128, L2, R2;
    public PadButton Buttons;
    public PadTouch Touch0, Touch1;
    public short GyroX, GyroY, GyroZ, AccelX, AccelY, AccelZ;
    /// <summary>Battery percent, or -1 when the report doesn't say (Bluetooth's short report).</summary>
    public int Battery = -1;
    public bool Charging, Cable;
    /// <summary>False for the short Bluetooth report a pad sends before it's asked for the full one.</summary>
    public bool Full;

    public bool Has(PadButton b) => (Buttons & b) != 0;
    public PadState Copy() => (PadState)MemberwiseClone();
}

/// <summary>What Vanta sends to a controller: rumble (0–255 each), lightbar colour, the player lights, the mic light.</summary>
public struct PadOutput
{
    public byte Strong, Weak;
    public byte R, G, B;
    /// <summary>DualSense player lights: five bits, left to right.</summary>
    public byte PlayerLeds;
    public bool MicLed;

    public bool Same(PadOutput o) => Strong == o.Strong && Weak == o.Weak && R == o.R && G == o.G && B == o.B && PlayerLeds == o.PlayerLeds && MicLed == o.MicLed;
}

/// <summary>
/// Reads and writes Sony's controller reports, the layouts Linux's hid-playstation driver documents. Pure code (no
/// devices), so tests can check every byte.
/// </summary>
public static class PadReports
{
    public const ushort Sony = 0x054C;

    /// <summary>The PlayStation controllers Vanta knows, by USB product ID.</summary>
    public static PadKind? KindOf(ushort vendor, ushort product) => vendor != Sony ? null : product switch
    {
        0x05C4 or 0x09CC or 0x0BA0 => PadKind.DualShock4,   // first and second model, and Sony's USB wireless adapter
        0x0CE6 => PadKind.DualSense,
        0x0DF2 => PadKind.DualSenseEdge,
        _ => null,
    };

    public static string Name(PadKind k) => k switch
    {
        PadKind.DualShock4 => "DualShock 4",
        PadKind.DualSense => "DualSense",
        _ => "DualSense Edge",
    };

    /// <summary>Over Bluetooth, the feature report that switches the pad from its short report to the full one (calibration).</summary>
    public static byte FullReportFeature(PadKind k) => k == PadKind.DualShock4 ? (byte)0x02 : (byte)0x05;

    /// <summary>
    /// Reads one input report (<paramref name="data"/> without its report ID) into <paramref name="s"/>.
    /// False when it's not a report this reads.
    /// </summary>
    public static bool Parse(PadKind kind, byte reportId, ReadOnlySpan<byte> data, PadState s)
    {
        if (kind == PadKind.DualShock4)
        {
            if (reportId == 0x01 && data.Length >= 63) { Ds4(data, 0, s); return true; }        // USB
            if (reportId == 0x11 && data.Length >= 2 + 42) { Ds4(data, 2, s); return true; }    // Bluetooth, full
            if (reportId == 0x01 && data.Length >= 9) { Short(data, s); return true; }          // Bluetooth, short
            return false;
        }
        if (reportId == 0x01 && data.Length >= 63) { DualSense(kind, data, 0, s); return true; }  // USB
        if (reportId == 0x31 && data.Length >= 1 + 53) { DualSense(kind, data, 1, s); return true; } // Bluetooth, full
        if (reportId == 0x01 && data.Length >= 9) { Short(data, s); return true; }                // Bluetooth, short
        return false;
    }

    static void Hat(int hat, ref PadButton b)
    {
        // 0 is up, going round clockwise; 8 is nothing pressed.
        if (hat is 7 or 0 or 1) b |= PadButton.Up;
        if (hat is 1 or 2 or 3) b |= PadButton.Right;
        if (hat is 3 or 4 or 5) b |= PadButton.Down;
        if (hat is 5 or 6 or 7) b |= PadButton.Left;
    }

    /// <summary>The face buttons and hat (one byte), then shoulders, sticks, Share/Create and Options (the next).</summary>
    static PadButton Buttons(byte face, byte shoulders)
    {
        var b = PadButton.None;
        Hat(face & 0x0F, ref b);
        if ((face & 0x10) != 0) b |= PadButton.Square;
        if ((face & 0x20) != 0) b |= PadButton.Cross;
        if ((face & 0x40) != 0) b |= PadButton.Circle;
        if ((face & 0x80) != 0) b |= PadButton.Triangle;
        if ((shoulders & 0x01) != 0) b |= PadButton.L1;
        if ((shoulders & 0x02) != 0) b |= PadButton.R1;
        if ((shoulders & 0x04) != 0) b |= PadButton.L2;
        if ((shoulders & 0x08) != 0) b |= PadButton.R2;
        if ((shoulders & 0x10) != 0) b |= PadButton.Share;
        if ((shoulders & 0x20) != 0) b |= PadButton.Options;
        if ((shoulders & 0x40) != 0) b |= PadButton.L3;
        if ((shoulders & 0x80) != 0) b |= PadButton.R3;
        return b;
    }

    /// <summary>Bluetooth's short report (both pads, before the full one is asked for): sticks, buttons, triggers.</summary>
    static void Short(ReadOnlySpan<byte> d, PadState s)
    {
        s.LX = d[0]; s.LY = d[1]; s.RX = d[2]; s.RY = d[3];
        s.Buttons = Buttons(d[4], d[5]);
        if ((d[6] & 0x01) != 0) s.Buttons |= PadButton.PS;
        if ((d[6] & 0x02) != 0) s.Buttons |= PadButton.Touchpad;
        s.L2 = d[7]; s.R2 = d[8];
        s.Touch0 = default; s.Touch1 = default;
        s.Full = false;
    }

    static short I16(ReadOnlySpan<byte> d, int i) => (short)(d[i] | (d[i + 1] << 8));

    static PadTouch Point(ReadOnlySpan<byte> d, int i) => new()
    {
        Down = (d[i] & 0x80) == 0,
        Id = (byte)(d[i] & 0x7F),
        X = d[i + 1] | ((d[i + 2] & 0x0F) << 8),
        Y = (d[i + 2] >> 4) | (d[i + 3] << 4),
    };

    static void Ds4(ReadOnlySpan<byte> d, int o, PadState s)
    {
        s.LX = d[o]; s.LY = d[o + 1]; s.RX = d[o + 2]; s.RY = d[o + 3];
        s.Buttons = Buttons(d[o + 4], d[o + 5]);
        if ((d[o + 6] & 0x01) != 0) s.Buttons |= PadButton.PS;
        if ((d[o + 6] & 0x02) != 0) s.Buttons |= PadButton.Touchpad;
        s.L2 = d[o + 7]; s.R2 = d[o + 8];
        s.GyroX = I16(d, o + 12); s.GyroY = I16(d, o + 14); s.GyroZ = I16(d, o + 16);
        s.AccelX = I16(d, o + 18); s.AccelY = I16(d, o + 20); s.AccelZ = I16(d, o + 22);
        // Battery: the low four bits count tenths; bit 4 means a cable is in (then 11 means full).
        byte st = d[o + 29];
        int cap = st & 0x0F;
        s.Cable = (st & 0x10) != 0;
        if (s.Cable) { s.Charging = cap <= 10; s.Battery = cap < 10 ? cap * 10 + 5 : 100; }
        else { s.Charging = false; s.Battery = cap < 10 ? cap * 10 + 5 : 100; }
        // The first touch packet: a timestamp, then two fingers.
        s.Touch0 = Point(d, o + 34);
        s.Touch1 = Point(d, o + 38);
        s.Full = true;
    }

    static void DualSense(PadKind kind, ReadOnlySpan<byte> d, int o, PadState s)
    {
        s.LX = d[o]; s.LY = d[o + 1]; s.RX = d[o + 2]; s.RY = d[o + 3];
        s.L2 = d[o + 4]; s.R2 = d[o + 5];
        s.Buttons = Buttons(d[o + 7], d[o + 8]);
        byte more = d[o + 9];
        if ((more & 0x01) != 0) s.Buttons |= PadButton.PS;
        if ((more & 0x02) != 0) s.Buttons |= PadButton.Touchpad;
        if ((more & 0x04) != 0) s.Buttons |= PadButton.Mute;
        if (kind == PadKind.DualSenseEdge)
        {
            if ((more & 0x10) != 0) s.Buttons |= PadButton.FnLeft;
            if ((more & 0x20) != 0) s.Buttons |= PadButton.FnRight;
            if ((more & 0x40) != 0) s.Buttons |= PadButton.PaddleLeft;
            if ((more & 0x80) != 0) s.Buttons |= PadButton.PaddleRight;
        }
        s.GyroX = I16(d, o + 15); s.GyroY = I16(d, o + 17); s.GyroZ = I16(d, o + 19);
        s.AccelX = I16(d, o + 21); s.AccelY = I16(d, o + 23); s.AccelZ = I16(d, o + 25);
        s.Touch0 = Point(d, o + 32);
        s.Touch1 = Point(d, o + 36);
        // Battery: the low four bits count tenths, the high four say charging (1) or full (2).
        byte st = d[o + 52];
        int level = st & 0x0F, state = st >> 4;
        s.Charging = state == 1;
        s.Cable = state is 1 or 2;
        s.Battery = state switch { 0 or 1 => Math.Min(level * 10 + 5, 100), 2 => 100, _ => -1 };
        s.Full = true;
    }

    // ───────── output ─────────

    /// <summary>
    /// The report that sets rumble, lightbar and lights. <paramref name="first"/> also tells a DualSense to let go of its
    /// own blue startup glow (sent once, or the light flickers). <paramref name="seq"/> counts DualSense Bluetooth reports.
    /// </summary>
    public static byte[] Output(PadKind kind, bool bluetooth, PadOutput o, bool first = false, byte seq = 0)
    {
        if (kind == PadKind.DualShock4)
        {
            if (!bluetooth)
            {
                var u = new byte[32];
                u[0] = 0x05;
                Ds4Common(u, 1, o);
                return u;
            }
            var b = new byte[78];
            b[0] = 0x11;
            b[1] = 0xC0 | 4;   // HID + CRC, reports every 4 ms
            Ds4Common(b, 3, o);
            Seal(b);
            return b;
        }
        if (!bluetooth)
        {
            var u = new byte[63];
            u[0] = 0x02;
            SenseCommon(u, 1, o, first);
            return u;
        }
        var r = new byte[78];
        r[0] = 0x31;
        r[1] = (byte)((seq & 0x0F) << 4);
        r[2] = 0x10;
        SenseCommon(r, 3, o, first);
        Seal(r);
        return r;
    }

    static void Ds4Common(byte[] r, int i, PadOutput o)
    {
        r[i] = 0x07;            // rumble, lightbar, flashing (none) are set
        r[i + 3] = o.Weak;      // right motor: the light, fast one
        r[i + 4] = o.Strong;    // left motor: the heavy, slow one
        r[i + 5] = o.R; r[i + 6] = o.G; r[i + 7] = o.B;
        r[i + 8] = 0; r[i + 9] = 0;
    }

    static void SenseCommon(byte[] r, int i, PadOutput o, bool first)
    {
        r[i] = 0x01 | 0x02;               // rumble the old way (like a DualShock), not haptics
        r[i + 1] = 0x01 | 0x04 | 0x10;    // mic light, lightbar and player lights are set
        r[i + 2] = o.Weak;                // right motor
        r[i + 3] = o.Strong;              // left motor
        r[i + 8] = (byte)(o.MicLed ? 1 : 0);
        r[i + 38] = (byte)(0x04 | (first ? 0x02 : 0));   // rumble on newer firmware too; let go of the startup glow
        r[i + 41] = (byte)(first ? 0x02 : 0);
        r[i + 42] = 0;                    // light brightness: full
        r[i + 43] = (byte)(o.PlayerLeds & 0x1F);
        r[i + 44] = o.R; r[i + 45] = o.G; r[i + 46] = o.B;
    }

    /// <summary>Bluetooth output reports end with a CRC-32 of 0xA2 (the "output" header byte) and everything before it.</summary>
    static void Seal(byte[] r)
    {
        uint crc = Crc32(0xA2, r.AsSpan(0, r.Length - 4));
        r[^4] = (byte)crc; r[^3] = (byte)(crc >> 8); r[^2] = (byte)(crc >> 16); r[^1] = (byte)(crc >> 24);
    }

    static readonly uint[] Table = MakeTable();

    static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    /// <summary>The usual CRC-32 (zip's) of one header byte, then the data.</summary>
    public static uint Crc32(byte header, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        c = Table[(c ^ header) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }
}
