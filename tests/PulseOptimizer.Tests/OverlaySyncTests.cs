using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class OverlaySyncTests
{
    static InputFrame F(double t, params int[] keys) => new() { T = t, Keys = keys };

    static InputTimeline Timeline(params InputFrame[] f) => new() { Frames = f.ToList() };

    /// <summary>Is <paramref name="key"/> lit in the burned-in pictures at <paramref name="t"/>?</summary>
    static bool LitAt(List<InputFrame> pics, double t, int key) => pics.LastOrDefault(p => p.T <= t)?.Keys.Contains(key) == true;

    [Fact]
    public void AMacroBurstDoesntLeaveKeysLit()
    {
        // What a macro sent in one clip: 1, Q, 1 a few milliseconds apart while W was held, then nothing but W.
        var tl = Timeline(F(0, 0x57), F(0.612, 0x31, 0x57), F(0.615, 0x57), F(0.616, 0x51, 0x57), F(0.619, 0x57),
            F(0.619, 0x31, 0x57), F(0.622, 0x57), F(0.705, 0x31, 0x57), F(0.708, 0x57), F(0.708, 0x51, 0x57),
            F(0.711, 0x57), F(0.712, 0x31, 0x57), F(0.715, 0x57), F(0.851));
        var pics = tl.ForPictures(1 / 30.0);
        Assert.True(LitAt(pics, 0.62, 0x31));               // the taps still show, for a frame
        Assert.True(LitAt(pics, 0.62, 0x51));
        Assert.False(LitAt(pics, 0.612 + 1 / 30.0 + 0.001, 0x31)); // and are gone a frame later
        Assert.False(LitAt(pics, 0.68, 0x51));
        Assert.True(LitAt(pics, 0.71, 0x31));
        Assert.False(LitAt(pics, 0.75, 0x31));
        Assert.False(LitAt(pics, 0.86, 0x57));              // W let go at 0.851 shows let go right then
        Assert.True(LitAt(pics, 0.84, 0x57));
    }

    [Fact]
    public void PicturesKeepTheRealTimes()
    {
        var tl = Timeline(F(0), F(1.000, 0x20), F(1.004), F(1.010, 0x20), F(1.015), F(2.500, 0x41), F(3.000));
        var pics = tl.ForPictures(1 / 30.0);
        for (int i = 1; i < pics.Count; i++) Assert.True(pics[i].T >= pics[i - 1].T);
        // Later presses aren't pushed back by the quick ones before them.
        Assert.Equal(2.5, pics.First(p => p.Keys.Contains(0x41)).T, 3);
        Assert.Equal(3.0, pics.Last().T, 3);
        Assert.Empty(pics.Last().Keys);
    }

    [Fact]
    public void SlowChangesAreUntouched()
    {
        var tl = Timeline(F(0), F(0.5, 0x57), F(1.0), F(1.5, 0x41));
        var pics = tl.ForPictures(1 / 30.0);
        Assert.Equal(new[] { 0.0, 0.5, 1.0, 1.5 }, pics.Select(p => p.T));
    }

    [Fact]
    public void NvidiaHandsFramesOutAsTheyreDoneWhileRecording()
    {
        var nvenc = new Encoder("h264_nvenc", "h264", "NVIDIA", true);
        Assert.Contains("-delay 0", Encoders.Options(nvenc, 120, 60, record: true));
        Assert.DoesNotContain("-delay", Encoders.Options(nvenc, 120, 60));          // copies and uploads keep the queue
        Assert.DoesNotContain("-delay", Encoders.Options(nvenc, 120, 240, record: true)); // needed to keep up at 240
    }
}

public class NvidiaImportTests
{
    [Theory]
    [InlineData("Path of Exile 2 2026.12.17 - 13.42.05.02.DVR.mp4", true)]   // instant replay
    [InlineData("VALORANT 2026.11.04 - 20.11.03.112.mp4", true)]            // a recording
    [InlineData("holiday video.mp4", false)]                                // anything else in Videos stays put
    [InlineData("VALORANT 2026-11-04 20-11-03.mp4", false)]                 // Game Bar / Vanta naming
    public void Only_NVIDIAs_own_files_are_picked_up(string name, bool nvidia) =>
        Assert.Equal(nvidia, Pulse.Core.Clips.ClipImport.IsNvidiaClip(name));
}
