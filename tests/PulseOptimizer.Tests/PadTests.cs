using System.Text.RegularExpressions;
using Pulse.Core.Pads;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The Controller page: Sony's reports read and written byte for byte, and the PlayStation → Xbox mapping.</summary>
public class PadTests
{
    // ───────── reading ─────────

    static byte[] Ds4Common(int length, int o)
    {
        var d = new byte[length];
        d[o + 0] = 255; d[o + 1] = 0; d[o + 2] = 128; d[o + 3] = 128;
        d[o + 4] = 0x22;            // hat 2 (right) + cross
        d[o + 5] = 0x21;            // L1 + Options
        d[o + 6] = 0x01;            // PS
        d[o + 7] = 200; d[o + 8] = 0;
        d[o + 12] = 0x34; d[o + 13] = 0x12;   // gyro X 0x1234
        d[o + 29] = 0x1B;           // cable in, level 11: full
        d[o + 34] = 0x05; d[o + 35] = 0xE8; d[o + 36] = 0x43; d[o + 37] = 0x1F;   // finger 5 at (1000, 500)
        d[o + 38] = 0x80;           // second finger up
        return d;
    }

    static void AssertDs4(PadState s)
    {
        Assert.Equal(255, s.LX); Assert.Equal(0, s.LY);
        Assert.True(s.Has(PadButton.Cross));
        Assert.True(s.Has(PadButton.Right));
        Assert.False(s.Has(PadButton.Up));
        Assert.True(s.Has(PadButton.L1));
        Assert.True(s.Has(PadButton.Options));
        Assert.True(s.Has(PadButton.PS));
        Assert.False(s.Has(PadButton.Square));
        Assert.Equal(200, s.L2);
        Assert.Equal(0x1234, s.GyroX);
        Assert.Equal(100, s.Battery);
        Assert.True(s.Cable);
        Assert.False(s.Charging);
        Assert.True(s.Touch0.Down);
        Assert.Equal(5, s.Touch0.Id);
        Assert.Equal(1000, s.Touch0.X);
        Assert.Equal(500, s.Touch0.Y);
        Assert.False(s.Touch1.Down);
        Assert.True(s.Full);
    }

    [Fact]
    public void Reads_a_DualShock_4_over_USB()
    {
        var s = new PadState();
        Assert.True(PadReports.Parse(PadKind.DualShock4, 0x01, Ds4Common(63, 0), s));
        AssertDs4(s);
    }

    [Fact]
    public void Reads_a_DualShock_4_over_Bluetooth()
    {
        var s = new PadState();
        Assert.True(PadReports.Parse(PadKind.DualShock4, 0x11, Ds4Common(77, 2), s));
        AssertDs4(s);
    }

    [Fact]
    public void Reads_the_short_Bluetooth_report_before_the_full_one()
    {
        var s = new PadState();
        var d = Ds4Common(63, 0)[..9];
        Assert.True(PadReports.Parse(PadKind.DualSense, 0x01, d, s));
        Assert.Equal(255, s.LX);
        Assert.True(s.Has(PadButton.Cross));
        Assert.Equal(200, s.L2);
        Assert.False(s.Full);
        Assert.Equal(-1, s.Battery);
    }

    static byte[] SenseCommon(int length, int o)
    {
        var d = new byte[length];
        d[o + 0] = 0; d[o + 1] = 255; d[o + 2] = 128; d[o + 3] = 128;
        d[o + 4] = 10; d[o + 5] = 250;
        d[o + 7] = 0x88;             // no hat, triangle
        d[o + 8] = 0x02;             // R1
        d[o + 9] = 0x04 | 0x02 | 0x40; // mute, touchpad press, (Edge) left paddle
        d[o + 32] = 0x80;            // first finger up
        d[o + 36] = 0x01; d[o + 37] = 0x7F; d[o + 38] = 0x77; d[o + 39] = 0x43;   // finger 1 at (1919, 1079)
        d[o + 52] = 0x15;            // charging, level 5
        return d;
    }

    static void AssertSense(PadState s, bool edge)
    {
        Assert.Equal(0, s.LX); Assert.Equal(255, s.LY);
        Assert.Equal(10, s.L2); Assert.Equal(250, s.R2);
        Assert.True(s.Has(PadButton.Triangle));
        Assert.False(s.Has(PadButton.Up) || s.Has(PadButton.Down) || s.Has(PadButton.Left) || s.Has(PadButton.Right));
        Assert.True(s.Has(PadButton.R1));
        Assert.True(s.Has(PadButton.Mute));
        Assert.True(s.Has(PadButton.Touchpad));
        Assert.Equal(edge, s.Has(PadButton.PaddleLeft));
        Assert.False(s.Touch0.Down);
        Assert.True(s.Touch1.Down);
        Assert.Equal(1919, s.Touch1.X);
        Assert.Equal(1079, s.Touch1.Y);
        Assert.Equal(55, s.Battery);
        Assert.True(s.Charging);
    }

    [Fact]
    public void Reads_a_DualSense_over_USB()
    {
        var s = new PadState();
        Assert.True(PadReports.Parse(PadKind.DualSense, 0x01, SenseCommon(63, 0), s));
        AssertSense(s, edge: false);
    }

    [Fact]
    public void Reads_a_DualSense_Edge_over_Bluetooth_with_its_paddles()
    {
        var s = new PadState();
        Assert.True(PadReports.Parse(PadKind.DualSenseEdge, 0x31, SenseCommon(77, 1), s));
        AssertSense(s, edge: true);
    }

    [Fact]
    public void Ignores_reports_it_doesnt_know()
    {
        var s = new PadState();
        Assert.False(PadReports.Parse(PadKind.DualSense, 0x20, new byte[63], s));
        Assert.False(PadReports.Parse(PadKind.DualShock4, 0x01, new byte[4], s));
    }

    [Theory]
    [InlineData(0x05C4, PadKind.DualShock4)]
    [InlineData(0x09CC, PadKind.DualShock4)]
    [InlineData(0x0CE6, PadKind.DualSense)]
    [InlineData(0x0DF2, PadKind.DualSenseEdge)]
    public void Knows_Sonys_controllers(int product, PadKind kind) => Assert.Equal(kind, PadReports.KindOf(0x054C, (ushort)product));

    [Fact]
    public void Never_takes_other_devices()
    {
        Assert.Null(PadReports.KindOf(0x045E, 0x028E));   // an Xbox 360 controller
        Assert.Null(PadReports.KindOf(0x046D, 0x0CE6));   // someone else's device with a DualSense's product number
        Assert.Null(PadReports.KindOf(0x054C, 0x0268));   // a DualShock 3: not read
    }

    // ───────── writing ─────────

    [Fact]
    public void Crc32_is_zips()
    {
        Assert.Equal(0xCBF43926u, PadReports.Crc32((byte)'1', System.Text.Encoding.ASCII.GetBytes("23456789")));
        Assert.Equal(0x37778ad7u, PadReports.Crc32(0xA2, Enumerable.Range(0, 74).Select(i => (byte)i).ToArray()));
    }

    static readonly PadOutput Sample = new() { Strong = 200, Weak = 50, R = 1, G = 2, B = 3, PlayerLeds = 0b00100, MicLed = true };

    [Fact]
    public void DualShock_4_USB_output_puts_rumble_and_light_in_place()
    {
        var r = PadReports.Output(PadKind.DualShock4, false, Sample);
        Assert.Equal(32, r.Length);
        Assert.Equal(0x05, r[0]);
        Assert.Equal(0x07, r[1]);
        Assert.Equal(50, r[4]);    // light motor
        Assert.Equal(200, r[5]);   // heavy motor
        Assert.Equal(new byte[] { 1, 2, 3 }, r[6..9]);
    }

    static uint Tail(byte[] r) => (uint)(r[^4] | r[^3] << 8 | r[^2] << 16 | r[^1] << 24);

    [Fact]
    public void DualShock_4_Bluetooth_output_ends_with_its_crc()
    {
        var r = PadReports.Output(PadKind.DualShock4, true, Sample);
        Assert.Equal(78, r.Length);
        Assert.Equal(0x11, r[0]);
        Assert.Equal(0xC4, r[1]);
        Assert.Equal(50, r[6]);
        Assert.Equal(200, r[7]);
        Assert.Equal(new byte[] { 1, 2, 3 }, r[8..11]);
        Assert.Equal(PadReports.Crc32(0xA2, r.AsSpan(0, 74)), Tail(r));
    }

    [Fact]
    public void DualSense_output_puts_rumble_lights_and_mic_in_place()
    {
        var u = PadReports.Output(PadKind.DualSense, false, Sample, first: true);
        Assert.Equal(0x02, u[0]);
        Assert.Equal(50, u[1 + 2]);
        Assert.Equal(200, u[1 + 3]);
        Assert.Equal(1, u[1 + 8]);
        Assert.Equal(0x02, u[1 + 41]);            // the startup glow is let go, the first time
        Assert.Equal(0b00100, u[1 + 43]);
        Assert.Equal(new byte[] { 1, 2, 3 }, u[(1 + 44)..(1 + 47)]);
        Assert.Equal(0, PadReports.Output(PadKind.DualSense, false, Sample)[1 + 41]);   // and only then

        var b = PadReports.Output(PadKind.DualSense, true, Sample, seq: 3);
        Assert.Equal(78, b.Length);
        Assert.Equal(0x31, b[0]);
        Assert.Equal(0x30, b[1]);
        Assert.Equal(0x10, b[2]);
        Assert.Equal(200, b[3 + 3]);
        Assert.Equal(new byte[] { 1, 2, 3 }, b[(3 + 44)..(3 + 47)]);
        Assert.Equal(PadReports.Crc32(0xA2, b.AsSpan(0, 74)), Tail(b));
    }

    // ───────── mapping ─────────

    static PadState Centered() => new();

    [Fact]
    public void Sticks_are_quiet_in_the_middle_and_full_at_the_edge()
    {
        var p = new PadProfile();
        var s = Centered();
        var x = PadMapper.Map(s, p);
        Assert.Equal(0, x.LX); Assert.Equal(0, x.LY); Assert.Equal(0, x.RX);

        s.LX = 130;   // a hair off the middle: inside the deadzone
        Assert.Equal(0, PadMapper.Map(s, p).LX);

        s.LX = 255; s.LY = 0;   // right and up
        x = PadMapper.Map(s, p);
        Assert.InRange(x.LX, 23000, 32767);
        Assert.InRange(x.LY, 23000, 32767);   // up is positive for Xbox

        s.LX = 255; s.LY = 128;
        Assert.Equal(32767, PadMapper.Map(s, p).LX);
        s.LX = 0;
        Assert.Equal(-32767, PadMapper.Map(s, p).LX);
    }

    [Fact]
    public void Curve_and_anti_deadzone_change_the_middle_only()
    {
        var s = Centered();
        s.RX = 128 + 50;
        var straight = PadMapper.Map(s, new PadProfile { RightDeadzone = 0 }).RX;
        var fine = PadMapper.Map(s, new PadProfile { RightDeadzone = 0, Curve = 2 }).RX;
        var anti = PadMapper.Map(s, new PadProfile { RightDeadzone = 0, AntiDeadzone = 0.3 }).RX;
        Assert.True(fine < straight);
        Assert.True(anti > straight);
        s.RX = 255;
        Assert.Equal(32767, PadMapper.Map(s, new PadProfile { Curve = 2, AntiDeadzone = 0.3 }).RX);
    }

    [Fact]
    public void Invert_flips_only_the_right_stick()
    {
        var s = Centered();
        s.LY = 0; s.RY = 0;
        var x = PadMapper.Map(s, new PadProfile { InvertRightY = true });
        Assert.True(x.LY > 0);
        Assert.True(x.RY < 0);
    }

    [Fact]
    public void Triggers_have_their_own_deadzone()
    {
        Assert.Equal(0, PadMapper.Trigger(4, 4));
        Assert.Equal(255, PadMapper.Trigger(255, 4));
        Assert.Equal(0, PadMapper.Trigger(30, 40));
        Assert.InRange(PadMapper.Trigger(128, 0), 127, 129);
    }

    [Fact]
    public void Buttons_do_their_usual_job_until_remapped()
    {
        var s = Centered();
        s.Buttons = PadButton.Cross | PadButton.Options | PadButton.Up | PadButton.Touchpad;
        var x = PadMapper.Map(s, new PadProfile());
        Assert.Equal(XButton.A | XButton.Start | XButton.Up | XButton.Back, x.Buttons);

        var p = new PadProfile();
        p.Remap["Cross"] = "B";
        p.Remap["Up"] = "None";
        p.Remap["Square"] = "RT";
        s.Buttons = PadButton.Cross | PadButton.Up | PadButton.Square;
        x = PadMapper.Map(s, p);
        Assert.Equal(XButton.B, x.Buttons);
        Assert.Equal(255, x.RT);
    }

    [Fact]
    public void The_touchpad_press_isnt_Back_when_it_moves_the_mouse()
    {
        var s = Centered();
        s.Buttons = PadButton.Touchpad;
        Assert.Equal(XButton.None, PadMapper.Map(s, new PadProfile { Touchpad = "mouse" }).Buttons);
        Assert.Equal(XButton.None, PadMapper.Map(s, new PadProfile { Touchpad = "off" }).Buttons);
    }

    [Fact]
    public void A_bad_remap_falls_back_to_the_usual_button()
    {
        var p = new PadProfile();
        p.Remap["Cross"] = "Jump";
        Assert.Equal("A", PadMapper.TargetOf(p, "Cross", XButton.A));
    }

    // ───────── profiles ─────────

    [Fact]
    public void A_game_switches_on_its_own_profile()
    {
        var s = new PadSettings();
        s.Normalize();
        var fps = new PadProfile { Name = "Shooters" };
        s.Profiles.Add(fps);
        s.Link(fps, "Apex Legends");
        Assert.Same(fps, s.For("apex legends"));
        Assert.Same(s.Default, s.For("Rocket League"));
        Assert.Same(s.Default, s.For(null));
        s.AutoSwitch = false;
        Assert.Same(s.Default, s.For("Apex Legends"));
    }

    [Fact]
    public void A_game_belongs_to_one_profile()
    {
        var s = new PadSettings();
        s.Normalize();
        var a = new PadProfile { Name = "A" };
        var b = new PadProfile { Name = "B" };
        s.Profiles.Add(a); s.Profiles.Add(b);
        s.Link(a, "Fortnite");
        s.Link(b, "Fortnite");
        Assert.Empty(a.Games);
        Assert.Single(b.Games);
    }

    [Fact]
    public void Broken_settings_are_put_right()
    {
        var s = new PadSettings { Profiles = new() { new PadProfile { Id = "x", LeftDeadzone = double.NaN, Curve = 99, Touchpad = "laser", Light = "red" }, new PadProfile { Id = "x" } }, DefaultProfile = "gone" };
        s.Normalize();
        var p = s.Profiles[0];
        Assert.Equal(0.06, p.LeftDeadzone);
        Assert.Equal(3, p.Curve);
        Assert.Equal("click", p.Touchpad);
        Assert.NotNull(PadProfile.Color(p.Light));
        Assert.NotEqual(s.Profiles[0].Id, s.Profiles[1].Id);
        Assert.Equal(s.Profiles[0].Id, s.DefaultProfile);
        Assert.Single(new PadSettings { Profiles = null }.Also(x => x.Normalize()).Profiles);
    }

    // ───────── touchpad as a mouse ─────────

    sealed class Rec : TouchMouse.ISink
    {
        public int X, Y, Wheel;
        public readonly List<string> Clicks = new();
        public void Move(int dx, int dy) { X += dx; Y += dy; }
        public void Button(bool right, bool down) => Clicks.Add((right ? "R" : "L") + (down ? "↓" : "↑"));
        void TouchMouse.ISink.Wheel(int d) => Wheel += d;
    }

    static PadState Finger(int id, int x, int y, bool press = false, PadTouch? second = null)
    {
        var s = new PadState { Full = true, Touch0 = new PadTouch { Down = true, Id = (byte)id, X = x, Y = y } };
        if (second != null) s.Touch1 = second.Value;
        if (press) s.Buttons |= PadButton.Touchpad;
        return s;
    }

    [Fact]
    public void One_finger_moves_the_pointer()
    {
        var r = new Rec();
        var m = new TouchMouse(r);
        m.Update(Finger(1, 100, 100), 1, 1920);
        Assert.Equal(0, r.X);                      // the first touch only marks where the finger is
        m.Update(Finger(1, 160, 70), 1, 1920);
        Assert.True(r.X > 0);
        Assert.True(r.Y < 0);
        m.Update(Finger(2, 900, 900), 1, 1920);    // a new finger doesn't jump the pointer
        int x = r.X;
        m.Update(Finger(2, 900, 900), 1, 1920);
        Assert.Equal(x, r.X);
    }

    [Fact]
    public void Pressing_clicks_by_side_and_two_fingers_scroll()
    {
        var r = new Rec();
        var m = new TouchMouse(r);
        m.Update(Finger(1, 1500, 300, press: true), 1, 1920);
        m.Update(Finger(1, 1500, 300), 1, 1920);
        m.Update(Finger(1, 200, 300, press: true), 1, 1920);
        m.Release();
        Assert.Equal(new[] { "R↓", "R↑", "L↓", "L↑" }, r.Clicks);

        var two = new PadTouch { Down = true, Id = 9, X = 900, Y = 500 };
        m.Update(Finger(8, 700, 500, second: two), 1, 1920);
        two.Y = 400;
        m.Update(Finger(8, 700, 400, second: two), 1, 1920);
        Assert.True(r.Wheel > 0);                  // fingers up the pad: scroll up
    }

    // ───────── promises ─────────

    [Fact]
    public void The_controller_page_never_installs_drivers_itself()
    {
        var page = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ControllerPage.cs"));
        // It only opens the drivers' own GitHub pages in the browser; the user installs them.
        var urls = Regex.Matches(page, @"https?://[^\s""]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.StartsWith("https://github.com/nefarius/", u));
        foreach (var f in Repo.SourceFiles().Where(f => f.Replace('\\', '/').Contains("/Core/Pads/") || Path.GetFileName(f) is "PadService.cs" or "ControllerPage.cs"))
            Assert.DoesNotMatch(@"pnputil|msiexec|devcon|\.inf\b|\.msi\b|Verb\s*=\s*""runas""", File.ReadAllText(f));
    }

    [Fact]
    public void Only_Sonys_controllers_are_opened()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "PadDevice.cs"));
        Assert.Matches(@"if \(PadReports\.KindOf\(d\.VendorId, d\.ProductId\) is not \{ \} kind\) continue;", src);
        Assert.Matches(@"public const ushort Sony = 0x054C;", File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "PadReports.cs")));
    }
}

static class PadTestHelpers
{
    public static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
