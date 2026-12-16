using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>Recording steps down after a capture hiccup, and comes back to the best quality later.</summary>
public class QualityLadderTests
{
    static readonly DateTime T0 = new(2026, 12, 16, 2, 15, 0);

    [Fact]
    public void Steps_down_one_at_a_time_and_stops_at_the_bottom()
    {
        var l = new QualityLadder();
        Assert.Equal("down", l.NoPicture(T0, 3));
        Assert.Equal("down", l.NoPicture(T0, 3));
        Assert.Equal("down", l.NoPicture(T0, 3));
        Assert.Equal(3, l.Level);
        Assert.Null(l.NoPicture(T0, 3));
        Assert.Equal(3, l.Level);
    }

    [Fact]
    public void Doesnt_try_the_best_way_again_straight_after_stepping_down()
    {
        var l = new QualityLadder();
        l.NoPicture(T0, 3);
        Assert.False(l.ShouldTryUp(T0));
        Assert.False(l.ShouldTryUp(T0 + TimeSpan.FromSeconds(90)));
        Assert.True(l.ShouldTryUp(T0 + QualityLadder.AfterDown));
    }

    [Fact]
    public void Never_tries_up_from_the_best_way()
    {
        var l = new QualityLadder();
        Assert.False(l.ShouldTryUp(T0 + TimeSpan.FromHours(1)));
        l.TryUp();
        Assert.Equal(0, l.Level);
        Assert.False(l.Trying);
    }

    [Fact]
    public void A_try_that_works_stays_at_the_best_way()
    {
        var l = new QualityLadder();
        l.NoPicture(T0, 3); l.NoPicture(T0, 3);
        var later = T0 + TimeSpan.FromMinutes(5);
        Assert.True(l.ShouldTryUp(later));
        l.TryUp();
        Assert.Equal(0, l.Level);
        Assert.True(l.Trying);
        Assert.True(l.Worked());
        Assert.False(l.Trying);
        Assert.Equal(0, l.Level);
        Assert.False(l.Worked());      // only reports a try once
    }

    [Fact]
    public void A_try_that_fails_goes_straight_back_and_waits_before_the_next()
    {
        var l = new QualityLadder();
        l.NoPicture(T0, 3); l.NoPicture(T0, 3);          // at step 2
        var at = T0 + TimeSpan.FromMinutes(3);
        l.TryUp();
        Assert.Equal("back", l.NoPicture(at, 3));      // one chance only, then back to the step that worked
        Assert.Equal(2, l.Level);
        Assert.False(l.Trying);
        Assert.False(l.ShouldTryUp(at + TimeSpan.FromMinutes(5)));
        Assert.True(l.ShouldTryUp(at + QualityLadder.Backoff));
    }

    [Fact]
    public void A_new_game_starts_at_the_best_way()
    {
        var l = new QualityLadder();
        l.NoPicture(T0, 3);
        l.TryUp();
        l.Reset();
        Assert.Equal(0, l.Level);
        Assert.False(l.Trying);
        Assert.False(l.ShouldTryUp(T0 + TimeSpan.FromHours(1)));
    }
}
