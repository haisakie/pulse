using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipSaveAudioTests
{
    // What FFmpeg lists for a replay where one app's sound track had nothing in it yet.
    const string Info = """
Input #0, mpegts, from 'pulse-clip.ts':
  Duration: 00:00:16.50, start: 1.400000, bitrate: 118000 kb/s
  Program 1
    Stream #0:0[0x100]: Video: h264 (High) ([27][0][0][0] / 0x001B), yuv420p(tv, progressive), 2560x1440, 60 fps, 60 tbr, 90k tbn
    Stream #0:1[0x101](und): Audio: aac (LC) ([15][0][0][0] / 0x000F), 48000 Hz, stereo, fltp, 191 kb/s
    Stream #0:2[0x102](und): Audio: aac ([15][0][0][0] / 0x000F), 0 channels
    Stream #0:3[0x103]: Audio: aac (LC) ([15][0][0][0] / 0x000F), 48000 Hz, stereo, fltp
At least one output file must be specified
""";

    [Fact]
    public void FindsTheSoundTrackWithNoSampleRate() => Assert.Equal(new[] { 1 }, ReplayRecorder.UnreadableAudio(Info));

    [Fact]
    public void AllReadable() => Assert.Empty(ReplayRecorder.UnreadableAudio(Info.Replace("0 channels", "48000 Hz, stereo, fltp")));

    [Fact]
    public void ReadsFurtherThanFfmpegsDefault() => Assert.Contains("-probesize", ReplayRecorder.Probe);
}
