using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipLinkTests
{
    [Fact]
    public void A_30_second_clip_is_1080p_at_12_Mbps_so_it_uploads_fast()
    {
        var (mbps, height) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1440);
        Assert.Equal(12, mbps);         // ~46 MB instead of ~260 MB
        Assert.Equal(1080, height);
        Assert.Equal((12, 0), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1080)); // 1080p stays its size
    }

    [Fact]
    public void Longer_clips_step_down_to_1080p_then_720p()
    {
        var (m2, h2) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 150, 70, 1440);
        Assert.Equal(1080, h2);
        Assert.InRange(m2, 6, 13);
        var (m3, h3) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 400, 70, 1440);
        Assert.Equal(720, h3);
        Assert.InRange(m3, 1, 5);
    }

    [Fact]
    public void Never_more_than_the_clip_had()
    {
        var (mbps, _) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 5, 8, 1080);
        Assert.Equal(8, mbps);
    }
}
