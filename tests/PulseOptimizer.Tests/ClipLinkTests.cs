using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipLinkTests
{
    [Theory]
    [InlineData("Ace", 5)]
    [InlineData("3K", 3)]
    [InlineData("4K on Bind", 4)]
    [InlineData("1v3 clutch", 0)]
    [InlineData("VALORANT", 0)]
    [InlineData(null, 0)]
    public void The_link_page_knows_the_kills_from_the_clip_title(string title, int kills) =>
        Assert.Equal(kills, ClipLinks.KillsIn(title));

    [Fact]
    public void Discord_gets_a_small_embed_copy_of_big_link_files()
    {
        Assert.Equal(0, ClipLinks.EmbedMbps(20L * 1024 * 1024, 30));    // already small: Discord plays it as it is
        Assert.Equal(5, ClipLinks.EmbedMbps(110L * 1024 * 1024, 31));   // a 1440p link copy: about 5 Mb/s at 1280 wide
        Assert.Equal(6, ClipLinks.EmbedMbps(60L * 1024 * 1024, 10));    // never more than 6 Mb/s
        Assert.Equal(0, ClipLinks.EmbedMbps(190L * 1024 * 1024, 300));  // too long to look good that small: full copy
        long bytes = (long)(ClipLinks.EmbedMbps(110L * 1024 * 1024, 31) + 0.13) * 1_000_000 / 8 * 31;
        Assert.True(bytes < ClipLinks.EmbedMaxBytes);
    }

    [Fact]
    public void A_30_second_link_is_visually_lossless_at_full_size()
    {
        Assert.Equal((28, 0), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1440));   // ~105 MB, its own 1440p
        Assert.Equal((28, 0), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 70, 1080));
        Assert.Equal((28, 1440), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 90, 2160)); // 4K comes down to 1440p
        // A 240 FPS recording keeps every frame, with a little more room for them.
        Assert.Equal((40, 0), ClipLibrary.LinkQuality(190_000_000 * 0.88, 30, 75, 1440, 240));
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
