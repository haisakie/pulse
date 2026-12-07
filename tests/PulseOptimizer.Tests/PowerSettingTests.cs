using Pulse.Core;
using Xunit;

namespace PulseOptimizer.Tests;

public class PowerSettingTests
{
    const string Sample = @"Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
  Subgroup GUID: 54533251-82be-4824-96c1-47b60b740d00  (Processor power management)
    Power Setting GUID: 0cc5b647-c1df-4637-891a-dec35c318583  (Processor performance core parking min cores)
      Minimum Possible Setting: 0x00000000
      Maximum Possible Setting: 0x00000064
      Possible Settings increment: 0x00000001
      Possible Settings units: %
    Current AC Power Setting Index: 0x0000000a
    Current DC Power Setting Index: 0x00000005
";

    [Fact]
    public void Reads_the_plugged_in_value() => Assert.Equal(10, PowerSettingSnapAction.ReadAc(Sample));

    [Fact]
    public void Nothing_readable_is_null() => Assert.Null(PowerSettingSnapAction.ReadAc("The power scheme, subgroup or setting specified does not exist."));

    [Fact]
    public void The_deeper_tweaks_are_in_the_catalog()
    {
        var ids = TweakCatalog.All.Select(t => t.Id).ToHashSet();
        Assert.Contains("core-parking", ids);
        Assert.Contains("power-throttling", ids);
        Assert.Contains("memory-integrity", ids);
        Assert.False(TweakCatalog.All.Single(t => t.Id == "memory-integrity").Recommended);
    }
}
