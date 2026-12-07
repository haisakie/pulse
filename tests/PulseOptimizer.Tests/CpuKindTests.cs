using Pulse.Core;
using Pulse.Core.Games;
using Xunit;

public class CpuKindTests
{
    [Theory]
    [InlineData("AMD Ryzen 9 7950X3D 16-Core Processor", false, CpuFamily.X3dDualCcd)]
    [InlineData("AMD Ryzen 9 9950X3D 16-Core Processor", false, CpuFamily.X3dDualCcd)]
    [InlineData("AMD Ryzen 9 7900X3D 12-Core Processor", false, CpuFamily.X3dDualCcd)]
    [InlineData("AMD Ryzen 9 9900X3D 12-Core Processor", false, CpuFamily.X3dDualCcd)]
    [InlineData("AMD Ryzen 9 7945HX3D with Radeon Graphics", false, CpuFamily.X3dDualCcd)]
    [InlineData("AMD Ryzen 9 9950X3D2 16-Core Processor", false, CpuFamily.X3dSingleCcd)]   // cache on both dies: nothing to park
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", false, CpuFamily.X3dSingleCcd)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", false, CpuFamily.X3dSingleCcd)]
    [InlineData("Intel(R) Core(TM) Ultra 9 285K", true, CpuFamily.IntelHybrid)]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", true, CpuFamily.IntelHybrid)]
    [InlineData("Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", false, CpuFamily.Other)]
    [InlineData("AMD Ryzen 5 7600X 6-Core Processor", false, CpuFamily.Other)]
    public void Knows_which_processors_need_Balanced(string name, bool hybrid, CpuFamily want) =>
        Assert.Equal(want, CpuKind.Of(name, hybrid));

    [Fact]
    public void Game_boost_saves_the_power_mode_to_put_back()
    {
        Assert.Equal("overlay:00000000-0000-0000-0000-000000000000", GamePowerPlan.Saved(Guid.Empty));
        Assert.Equal(new Guid("ded574b5-45a0-4f42-8737-46345c09c238"), GamePowerPlan.BestPerformance);
    }
}

public class HonestTweakTests
{
    [Fact]
    public void Tweaks_with_no_measured_gain_are_never_recommended_or_claimed()
    {
        foreach (var t in TweakCatalog.All.Where(t => t.Evidence == Evidence.NoMeasuredGain))
        {
            Assert.False(t.Recommended, t.Id);
            Assert.False(t.MakesPerformanceClaim, t.Id);
        }
        foreach (var id in new[] { "sys-responsiveness", "priority-separation", "core-parking", "dynamic-tick", "net-throttling", "power-plan", "net-adapter-latency" })
            Assert.Equal(Evidence.NoMeasuredGain, TweakCatalog.All.Single(t => t.Id == id).Evidence);
    }

    [Fact]
    public void Forced_hpet_is_read_from_bcdedit()
    {
        Assert.True(Bcd.HasForcedHpet("identifier              {current}\r\nuseplatformclock        Yes\r\n"));
        Assert.False(Bcd.HasForcedHpet("identifier              {current}\r\ndisabledynamictick      Yes\r\n"));
    }

    [Theory]
    [InlineData(34, 4800, true)]
    [InlineData(34, 5600, true)]
    [InlineData(34, 6000, false)]
    [InlineData(26, 2133, true)]
    [InlineData(26, 3200, false)]
    [InlineData(26, 0, false)]
    public void Ram_base_speeds(int type, int speed, bool atBase) => Assert.Equal(atBase, PcDiagnostics.AtBaseSpeed(type, speed));

    [Fact]
    public void Every_overlay_layout_only_shows_recorded_keys()
    {
        foreach (var layout in new[] { "compact", "full", "minimal" })
            foreach (var row in Pulse.Ui.InputOverlayView.RowsFor(layout))
                foreach (var k in row.Where(k => k.Vk >= 0))
                    Assert.Contains(k.Vk, Pulse.Core.Clips.InputTimeline.OverlayKeys);
    }
}
