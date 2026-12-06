using Pulse.Core.Games.Valorant;
using Xunit;

namespace PulseOptimizer.Tests;

public class TrueStretchedTests
{
    [Theory]
    [InlineData(1440, 1080, 1920, 1080, true)]   // 4:3 on 16:9
    [InlineData(1280, 960, 1920, 1080, true)]
    [InlineData(1280, 1024, 2560, 1440, true)]   // 5:4
    [InlineData(1680, 1050, 1920, 1080, true)]   // 16:10
    [InlineData(1600, 900, 1920, 1080, false)]   // same shape: no stretch
    [InlineData(1024, 576, 1920, 1080, false)]
    [InlineData(800, 600, 1920, 1080, false)]    // too small to play
    public void Only_resolutions_narrower_than_the_screen_stretch(int w, int h, int sw, int sh, bool stretch) =>
        Assert.Equal(stretch, TrueStretched.IsStretchShape(w, h, sw, sh));

    [Fact]
    public void It_is_off_until_turned_on()
    {
        var s = new StretchedSettings();
        Assert.False(s.On);
        Assert.Equal((1440, 1080), (s.Width, s.Height));
        Assert.Equal("", s.ActiveOn);
    }
}
