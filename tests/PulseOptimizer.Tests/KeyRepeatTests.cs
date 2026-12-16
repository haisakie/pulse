using System.Runtime.InteropServices;
using Pulse.Core.Input;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The Keyboard page's FilterKeys setting: what's sent to Windows, and putting it back.</summary>
public class KeyRepeatTests
{
    [Fact]
    public void The_structure_is_the_size_Windows_expects() => Assert.Equal(24, Marshal.SizeOf<KeyRepeat.FILTERKEYS>());

    [Fact]
    public void Turning_it_on_keeps_every_press_and_drops_the_shift_shortcut()
    {
        // Someone's FilterKeys as an accessibility user might have it: slow keys, bounce keys, the Shift shortcut, a sound.
        var now = new KeyRepeat.FILTERKEYS
        {
            dwFlags = KeyRepeat.Available | KeyRepeat.HotkeyActive | KeyRepeat.ConfirmHotkey | KeyRepeat.HotkeySound | KeyRepeat.Indicator | KeyRepeat.ClickOn,
            iWaitMSec = 1000, iDelayMSec = 1000, iRepeatMSec = 500, iBounceMSec = 300,
        };
        var fk = KeyRepeat.Build(now, 150, 15);
        Assert.Equal(KeyRepeat.On | KeyRepeat.Available, fk.dwFlags);
        Assert.Equal(0u, fk.iWaitMSec);
        Assert.Equal(0u, fk.iBounceMSec);
        Assert.Equal(150u, fk.iDelayMSec);
        Assert.Equal(15u, fk.iRepeatMSec);
        Assert.Equal(24u, fk.cbSize);
        Assert.True(KeyRepeat.IsVantaStyle(fk));
        Assert.False(KeyRepeat.IsVantaStyle(now));
    }

    [Theory]
    [InlineData(-50, 0, 0, KeyRepeat.MinRepeat)]
    [InlineData(5000, 9999, KeyRepeat.MaxDelay, KeyRepeat.MaxRepeat)]
    [InlineData(200, 25, 200, 25)]
    public void Values_stay_in_range(int delay, int repeat, int wantDelay, int wantRepeat)
    {
        var fk = KeyRepeat.Build(default, delay, repeat);
        Assert.Equal((uint)wantDelay, fk.iDelayMSec);
        Assert.Equal((uint)wantRepeat, fk.iRepeatMSec);
    }

    [Fact]
    public void Presets_get_faster_and_stay_in_range()
    {
        var p = KeyRepeat.Presets;
        for (int i = 0; i < p.Length; i++)
        {
            Assert.InRange(p[i].Delay, KeyRepeat.MinDelay, KeyRepeat.MaxDelay);
            Assert.InRange(p[i].Repeat, KeyRepeat.MinRepeat, KeyRepeat.MaxRepeat);
            if (i > 0) { Assert.True(p[i].Delay < p[i - 1].Delay); Assert.True(p[i].Repeat < p[i - 1].Repeat); }
        }
        Assert.Equal(66.7, Math.Round(KeyRepeat.PerSecond(15), 1));
    }

    [Fact]
    public void The_first_setting_is_remembered_not_the_later_ones()
    {
        var s = new KeyboardSettings();
        var before = new KeyRepeat.FILTERKEYS { dwFlags = KeyRepeat.Available | KeyRepeat.HotkeyActive, iWaitMSec = 1000, iDelayMSec = 1000, iRepeatMSec = 500, iBounceMSec = 0 };
        s.Remember(before);
        s.Remember(KeyRepeat.Build(before, 100, 8));   // a second change must not overwrite what was there before Vanta
        var back = s.Original();
        Assert.Equal(before.dwFlags, back.dwFlags);
        Assert.Equal(1000u, back.iWaitMSec);
        Assert.Equal(1000u, back.iDelayMSec);
        Assert.Equal(500u, back.iRepeatMSec);
    }
}

/// <summary>On a real Windows PC: the setting is saved by Windows itself, so it lasts without Vanta running.</summary>
public class KeyRepeatOnWindowsTests
{
    [Fact]
    public void Windows_saves_it_in_the_users_settings()
    {
        if (!OperatingSystem.IsWindows()) return;
        var before = KeyRepeat.Read();
        try
        {
            KeyRepeat.Write(KeyRepeat.Build(before, 170, 17));
            // Where Windows keeps Filter Keys between sign-ins and restarts (not Vanta's own settings).
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\Keyboard Response");
            Assert.NotNull(key);
            Assert.Equal("170", key.GetValue("AutoRepeatDelay")?.ToString());
            Assert.Equal("17", key.GetValue("AutoRepeatRate")?.ToString());
            Assert.Equal("0", key.GetValue("DelayBeforeAcceptance")?.ToString());
            Assert.True((int.Parse(key.GetValue("Flags").ToString()) & 1) == 1);
            var back = KeyRepeat.Read();
            Assert.Equal(170u, back.iDelayMSec);
            Assert.Equal(17u, back.iRepeatMSec);
        }
        finally { KeyRepeat.Write(before); }
    }
}
