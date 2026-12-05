using Xunit;

namespace PulseOptimizer.Tests;

public class AppUsageTests
{
    [Fact]
    public void Gpu_engine_counters_are_read_by_process()
    {
        Assert.Equal((1234, "VideoEncode"), Pulse.Core.Monitor.GpuEngines.Parse("pid_1234_luid_0x00000000_0x0000D1F5_phys_0_eng_3_engtype_VideoEncode"));
        Assert.Equal((88, "3D"), Pulse.Core.Monitor.GpuEngines.Parse("pid_88_luid_0x0_0x1_phys_0_eng_0_engtype_3D"));
        Assert.Null(Pulse.Core.Monitor.GpuEngines.Parse("_Total"));
    }

    [Fact]
    public void Vantas_own_use_is_measured()
    {
        using var u = new Pulse.Core.Monitor.AppUsage();
        u.Read();
        Thread.Sleep(300);
        var s = u.Read();
        Assert.True(s.Processes >= 1);
        Assert.True(s.Memory > 1024 * 1024);
        Assert.InRange(s.Cpu, 0, 1);
    }
}
