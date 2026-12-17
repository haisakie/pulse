using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipLinkTests
{
    [Fact]
    public async Task The_discord_video_overlays_are_made_at_the_video_size()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string full = Path.Combine(dir, "full.png"), mark = Path.Combine(dir, "mark.png");
            Assert.True(await CardPicture.Overlays(1280, 720, "x_x", "Ace", "VALORANT", full, mark));
            foreach (var f in new[] { full, mark })
            {
                using var s = File.OpenRead(f);
                var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                Assert.Equal(1280, frame.PixelWidth);
                Assert.Equal(720, frame.PixelHeight);
            }
            Assert.True(new FileInfo(full).Length > new FileInfo(mark).Length);   // the full design has more on it
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task The_card_picture_is_branded_and_keeps_its_size()
    {
        var jpg = Path.Combine(Path.GetTempPath(), $"card-{Guid.NewGuid():N}.jpg");
        var made = new Thread(() =>
        {
            var px = new byte[1280 * 720 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 120; px[i + 1] = 130; px[i + 2] = 140; px[i + 3] = 255; }
            var src = System.Windows.Media.Imaging.BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4);
            var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
            using var f = File.Create(jpg);
            enc.Save(f);
        });
        made.SetApartmentState(ApartmentState.STA);
        made.Start();
        made.Join();
        try
        {
            var before = new FileInfo(jpg).Length;
            Assert.True(await CardPicture.Brand(jpg, "x_x", "3K", "Roblox"));
            using var f = File.OpenRead(jpg);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(f, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            Assert.Equal(1280, frame.PixelWidth);
            Assert.Equal(720, frame.PixelHeight);
            Assert.NotEqual(before, new FileInfo(jpg).Length);   // something was drawn on it
        }
        finally { File.Delete(jpg); }
    }

    [Theory]
    [InlineData("Ace", "ACE")]
    [InlineData("3K", "3K")]
    [InlineData("Ace on Bind", "ACE")]
    [InlineData("1v3 clutch", null)]
    [InlineData("Roblox", null)]
    public void The_card_picture_pill_shows_the_play(string title, string pill) =>
        Assert.Equal(pill, CardPicture.PlayLabel(title));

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
        Assert.Equal(5, ClipLinks.EmbedMbps(20L * 1024 * 1024, 30));    // small clips get one too: it carries the card design
        Assert.Equal(5, ClipLinks.EmbedMbps(110L * 1024 * 1024, 31));   // a 1440p link copy: about 5 Mb/s at 1280 wide
        Assert.Equal(12, ClipLinks.EmbedMbps(60L * 1024 * 1024, 10));   // short clips: 1080p at up to 12 Mb/s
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
