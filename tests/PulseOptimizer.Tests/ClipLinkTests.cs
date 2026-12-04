using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipLinkTests
{
    [Fact]
    public void A_30_second_clip_is_1080p_at_8_Mbps_so_it_uploads_fast()
    {
        var (mbps, height) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1440);
        Assert.Equal(8, mbps);          // ~31 MB instead of ~260 MB
        Assert.Equal(1080, height);
        Assert.Equal((8, 0), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1080)); // 1080p stays its size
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
        var (mbps, _) = ClipLibrary.LinkQuality(190_000_000 * 0.88, 5, 6, 1080);
        Assert.Equal(6, mbps);
    }
}

public class ClipVolumeTests
{
    [Fact]
    public void Each_source_keeps_its_own_volume_in_copies()
    {
        Assert.Equal(3, ClipLibrary.WithGain(3, 1.0));                   // as recorded: the plain track
        var v = ClipLibrary.WithGain(2, 0.4);
        Assert.Equal((2, 0.4), ClipLibrary.SplitGain(v));
        var args = ClipLibrary.AudioArgs(new[] { ClipLibrary.WithGain(1, 1.0), ClipLibrary.WithGain(2, 0.4) });   // one source lowered
        Assert.Contains("[0:a:1]volume=1[a0]", args);
        Assert.Contains("[0:a:2]volume=0.4[a1]", args);
        Assert.Contains("amix=inputs=2", args);
        Assert.Equal("-map 0:a:1? -c:a aac -b:a 256k", ClipLibrary.AudioArgs(new[] { 1 }));   // mutes only: untouched
    }
}
