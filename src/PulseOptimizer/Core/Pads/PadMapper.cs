namespace Pulse.Core.Pads;

/// <summary>Xbox 360 controller buttons, with XInput's own bit values.</summary>
[Flags]
public enum XButton : ushort
{
    None = 0,
    Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008,
    Start = 0x0010, Back = 0x0020, LS = 0x0040, RS = 0x0080,
    LB = 0x0100, RB = 0x0200, Guide = 0x0400,
    A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000,
}

/// <summary>One moment of the virtual Xbox controller.</summary>
public struct XState
{
    public XButton Buttons;
    public byte LT, RT;
    public short LX, LY, RX, RY;

    public bool Same(XState o) => Buttons == o.Buttons && LT == o.LT && RT == o.RT && LX == o.LX && LY == o.LY && RX == o.RX && RY == o.RY;
}

/// <summary>A controller setup: how the sticks and triggers feel, what each button does, lights and rumble.</summary>
public sealed class PadProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Default";
    /// <summary>Games (as Vanta names them) that switch this profile on while they run.</summary>
    public List<string> Games { get; set; } = new();

    /// <summary>How far a stick moves before it counts (0–0.5 of the way out).</summary>
    public double LeftDeadzone { get; set; } = 0.06;
    public double RightDeadzone { get; set; } = 0.06;
    /// <summary>Where a stick already counts as all the way out (0.7–1).</summary>
    public double OuterEdge { get; set; } = 0.98;
    /// <summary>Starts the stick a little way in once it moves, for games with a big deadzone of their own (0–0.4).</summary>
    public double AntiDeadzone { get; set; }
    /// <summary>1 is straight; above 1 is finer near the middle (more precise aim), below 1 is quicker.</summary>
    public double Curve { get; set; } = 1.0;
    /// <summary>How far a trigger goes before it counts (0–255).</summary>
    public int TriggerDeadzone { get; set; } = 4;
    /// <summary>Swaps the sticks' up and down (right stick only, like a game's "invert look").</summary>
    public bool InvertRightY { get; set; }

    /// <summary>PlayStation button name → Xbox button name ("None" turns it off). Buttons not listed keep their usual job.</summary>
    public Dictionary<string, string> Remap { get; set; } = new();

    /// <summary>"click" (the touchpad press is Back), "mouse" (the touchpad moves the mouse), or "off".</summary>
    public string Touchpad { get; set; } = "click";
    public double TouchSpeed { get; set; } = 1.0;

    /// <summary>Lightbar colour, as "#RRGGBB".</summary>
    public string Light { get; set; } = "#7B5CFF";
    /// <summary>The lightbar shows the battery instead (green, then amber, then red).</summary>
    public bool LightShowsBattery { get; set; }
    /// <summary>0–1: how strong rumble from games feels.</summary>
    public double Rumble { get; set; } = 1.0;

    public PadProfile Clone(string name) => new()
    {
        Name = name, Games = new(), LeftDeadzone = LeftDeadzone, RightDeadzone = RightDeadzone, OuterEdge = OuterEdge,
        AntiDeadzone = AntiDeadzone, Curve = Curve, TriggerDeadzone = TriggerDeadzone, InvertRightY = InvertRightY,
        Remap = new(Remap), Touchpad = Touchpad, TouchSpeed = TouchSpeed, Light = Light, LightShowsBattery = LightShowsBattery, Rumble = Rumble,
    };

    /// <summary>Puts every number back in its range (a hand-edited settings file can't break the controller).</summary>
    public void Clamp()
    {
        LeftDeadzone = Math.Clamp(Finite(LeftDeadzone, 0.06), 0, 0.5);
        RightDeadzone = Math.Clamp(Finite(RightDeadzone, 0.06), 0, 0.5);
        OuterEdge = Math.Clamp(Finite(OuterEdge, 0.98), 0.7, 1);
        AntiDeadzone = Math.Clamp(Finite(AntiDeadzone, 0), 0, 0.4);
        Curve = Math.Clamp(Finite(Curve, 1), 0.4, 3);
        TriggerDeadzone = Math.Clamp(TriggerDeadzone, 0, 200);
        TouchSpeed = Math.Clamp(Finite(TouchSpeed, 1), 0.2, 4);
        Rumble = Math.Clamp(Finite(Rumble, 1), 0, 1);
        Remap ??= new();
        Games ??= new();
        if (Touchpad is not ("click" or "mouse" or "off")) Touchpad = "click";
        if (Color(Light) == null) Light = "#7B5CFF";
    }

    static double Finite(double v, double fallback) => double.IsFinite(v) ? v : fallback;

    /// <summary>"#RRGGBB" → its three parts, or null.</summary>
    public static (byte R, byte G, byte B)? Color(string hex)
    {
        if (hex is not { Length: 7 } || hex[0] != '#') return null;
        try { var v = Convert.ToInt32(hex[1..], 16); return ((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        catch { return null; }
    }
}

/// <summary>Turns a PlayStation controller's state into an Xbox controller's, through a profile.</summary>
public static class PadMapper
{
    /// <summary>The PlayStation buttons that can be remapped, in the order the page lists them, with their usual Xbox job.</summary>
    public static readonly (PadButton Button, string Name, XButton Usual)[] Buttons =
    {
        (PadButton.Cross, "Cross", XButton.A), (PadButton.Circle, "Circle", XButton.B),
        (PadButton.Square, "Square", XButton.X), (PadButton.Triangle, "Triangle", XButton.Y),
        (PadButton.L1, "L1", XButton.LB), (PadButton.R1, "R1", XButton.RB),
        (PadButton.L3, "L3", XButton.LS), (PadButton.R3, "R3", XButton.RS),
        (PadButton.Share, "Share", XButton.Back), (PadButton.Options, "Options", XButton.Start),
        (PadButton.PS, "PS", XButton.Guide), (PadButton.Touchpad, "Touchpad", XButton.Back),
        (PadButton.Up, "Up", XButton.Up), (PadButton.Down, "Down", XButton.Down),
        (PadButton.Left, "Left", XButton.Left), (PadButton.Right, "Right", XButton.Right),
        (PadButton.Mute, "Mute", XButton.None),
        (PadButton.FnLeft, "Fn left", XButton.None), (PadButton.FnRight, "Fn right", XButton.None),
        (PadButton.PaddleLeft, "Left paddle", XButton.None), (PadButton.PaddleRight, "Right paddle", XButton.None),
    };

    /// <summary>What a button can be set to: an Xbox button, a full trigger pull, or nothing.</summary>
    public static readonly string[] Targets = { "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "LS", "RS", "Back", "Start", "Guide", "Up", "Down", "Left", "Right", "None" };

    public static string TargetOf(PadProfile p, string button, XButton usual) =>
        p.Remap != null && p.Remap.TryGetValue(button, out var t) && Array.IndexOf(Targets, t) >= 0 ? t : usual == XButton.None ? "None" : usual.ToString();

    public static XState Map(PadState s, PadProfile p)
    {
        var x = new XState();
        (x.LX, x.LY) = Stick(s.LX, s.LY, p.LeftDeadzone, p, false);
        (x.RX, x.RY) = Stick(s.RX, s.RY, p.RightDeadzone, p, p.InvertRightY);
        x.LT = Trigger(s.L2, p.TriggerDeadzone);
        x.RT = Trigger(s.R2, p.TriggerDeadzone);
        foreach (var (button, name, usual) in Buttons)
        {
            if (!s.Has(button)) continue;
            // With the touchpad moving the mouse, its press is the mouse's click instead; "off" ignores it.
            if (button == PadButton.Touchpad && p.Touchpad != "click") continue;
            switch (TargetOf(p, name, usual))
            {
                case "None": break;
                case "LT": x.LT = 255; break;
                case "RT": x.RT = 255; break;
                case var t: if (Enum.TryParse<XButton>(t, out var xb)) x.Buttons |= xb; break;
            }
        }
        return x;
    }

    /// <summary>A stick (0–255 each way, 128 the middle) → Xbox's −32768…32767, with up positive.</summary>
    public static (short X, short Y) Stick(byte bx, byte by, double deadzone, PadProfile p, bool invertY)
    {
        double x = (bx - 127.5) / 127.5, y = -(by - 127.5) / 127.5;
        if (invertY) y = -y;
        double r = Math.Sqrt(x * x + y * y);
        // A round deadzone, so moving a little in any direction is ignored the same way.
        if (r <= deadzone || r < 1e-9) return (0, 0);
        double outer = Math.Max(p.OuterEdge, deadzone + 0.01);
        double m = Math.Clamp((r - deadzone) / (outer - deadzone), 0, 1);
        m = Math.Pow(m, p.Curve);
        m = p.AntiDeadzone + (1 - p.AntiDeadzone) * m;
        double sx = x / r * m, sy = y / r * m;
        // A square-ish stick can't reach a corner past full: keep each axis in range.
        return (Axis(sx), Axis(sy));
    }

    static short Axis(double v) => (short)Math.Clamp(Math.Round(v * 32767), -32768, 32767);

    public static byte Trigger(byte t, int deadzone)
    {
        if (t <= deadzone) return 0;
        return (byte)Math.Clamp(Math.Round((t - deadzone) * 255.0 / (255 - deadzone)), 0, 255);
    }

    /// <summary>The lightbar colour for a battery level: green when there's plenty, amber, then red.</summary>
    public static (byte R, byte G, byte B) BatteryColor(int percent) => percent switch
    {
        < 0 => (0x7B, 0x5C, 0xFF),
        <= 20 => (0xFF, 0x20, 0x20),
        <= 50 => (0xFF, 0xA0, 0x00),
        _ => (0x20, 0xE0, 0x40),
    };

    /// <summary>DualSense player lights for player 1–4, the way a PS5 shows them.</summary>
    public static byte PlayerLeds(int player) => player switch
    {
        1 => 0b00100,
        2 => 0b01010,
        3 => 0b10101,
        4 => 0b11011,
        _ => 0b11111,
    };
}
