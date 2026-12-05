using System.Diagnostics;
using System.Runtime.InteropServices;
using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipHotkeyTests
{
    static HotkeyHook.Binding B(int mods, int key, string name) => new(mods, key, () => { }) { };

    [Fact]
    public void A_plain_key_fires_while_Shift_or_Ctrl_is_held()
    {
        var save = B(0, 0x77, "save");
        var list = new[] { save };
        Assert.Same(save, HotkeyHook.Match(list, 0x77, 0));
        Assert.Same(save, HotkeyHook.Match(list, 0x77, 4)); // Shift held to walk
        Assert.Same(save, HotkeyHook.Match(list, 0x77, 2)); // Ctrl held to crouch
        Assert.Null(HotkeyHook.Match(list, 0x76, 0));
    }

    [Fact]
    public void The_more_specific_hotkey_wins_when_two_share_a_key()
    {
        var save = B(0, 0x77, "save");          // F8
        var session = B(1, 0x77, "session");    // Alt+F8
        var list = new[] { save, session };
        Assert.Same(save, HotkeyHook.Match(list, 0x77, 0));
        Assert.Same(session, HotkeyHook.Match(list, 0x77, 1));
        Assert.Same(session, HotkeyHook.Match(list, 0x77, 1 | 4)); // Alt+Shift+F8 still records
        Assert.Same(save, HotkeyHook.Match(list, 0x77, 4));
    }

    [Fact]
    public void A_hotkey_with_a_modifier_needs_that_modifier()
    {
        var shot = B(1, 0x76, "shot"); // Alt+F7
        Assert.Null(HotkeyHook.Match(new[] { shot }, 0x76, 0));
        Assert.Same(shot, HotkeyHook.Match(new[] { shot }, 0x76, 1 | 2));
    }

    [Fact]
    public void A_moment_where_Windows_refuses_the_screen_is_not_a_reason_to_record_the_slow_way()
    {
        // What the user's log showed on Nov 20 and 22.
        Assert.True(Pulse.Ui.ClipsService.IsMomentary("[Parsed_ddagrab_0 @ 000001fc5719f580] Failed to configure output pad on Parsed_ddagrab_0\r\n[in#0 @ 000001fc571134c0] Error opening input: Operation not permitted"));
        Assert.False(Pulse.Ui.ClipsService.IsMomentary("Unknown encoder 'h264_nvenc'"));
        Assert.False(Pulse.Ui.ClipsService.IsMomentary(""));
    }

    [Fact]
    public void The_recorder_is_never_below_the_game_in_line()
    {
        var nv = new Pulse.Core.Clips.Encoder("h264_nvenc", "h264", "NVIDIA", true);
        var cpu = new Pulse.Core.Clips.Encoder("libx264", "h264", "CPU", false);
        Assert.Equal(ProcessPriorityClass.AboveNormal, ReplayRecorder.RecorderPriority(nv, 0));
        Assert.Equal(ProcessPriorityClass.AboveNormal, ReplayRecorder.RecorderPriority(nv, 1));   // still on the graphics card
        Assert.Equal(ProcessPriorityClass.Normal, ReplayRecorder.RecorderPriority(nv, 2));        // the processor's turn
        Assert.Equal(ProcessPriorityClass.Normal, ReplayRecorder.RecorderPriority(cpu, 0));
    }

    /// <summary>On a real Windows desktop: F8 pressed while Shift is held (walking) is heard.</summary>
    [Fact]
    public void The_listener_hears_F8_with_Shift_held_on_a_real_desktop()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("PULSE_TASK_TEST") != "1") return;
        int fired = 0;
        using var hook = new HotkeyHook(a => a());
        Assert.True(hook.Start(), "the keyboard listener didn't install");
        hook.Set(new[] { new HotkeyHook.Binding(0, 0x77, () => Interlocked.Increment(ref fired)) });
        Send(0x10, false); Send(0x77, false); Send(0x77, true); Send(0x10, true);
        Thread.Sleep(300);
        Assert.Equal(1, fired);
        // Holding the key (auto-repeat) doesn't save again and again.
        Send(0x77, false); Send(0x77, false); Send(0x77, false); Send(0x77, true);
        Thread.Sleep(300);
        Assert.Equal(2, fired);
    }

    static void Send(ushort vk, bool up)
    {
        var i = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } };
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }

    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
}
