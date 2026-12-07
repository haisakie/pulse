using Pulse.Core.Games.Valorant;
using Xunit;

namespace PulseOptimizer.Tests;

public class StretchedPicksTests
{
    [Theory]
    [InlineData(1080, 1440, 1080)]
    [InlineData(1440, 1920, 1440)]
    [InlineData(1200, 1600, 1200)]
    [InlineData(768, 1024, 768)]
    public void Best_pick_keeps_the_screens_height(int screen, int w, int h)
    {
        var p = StretchedPicks.BestFor(screen);
        Assert.Equal((w, h), (p.W, p.H));
    }

    [Fact]
    public void Only_picks_that_fit_the_screen_are_offered()
    {
        Assert.All(StretchedPicks.For(1080), p => Assert.True(p.H <= 1080));
        Assert.Contains(StretchedPicks.For(1440), p => p.W == 1920);
        Assert.All(StretchedPicks.All, p => Assert.True(TrueStretched.TryParse($"{p.W}x{p.H}", out _, out _)));
    }
}
