using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>Recording a console through a capture card: finding cards, reading their modes, and the recorder's command line.</summary>
public class ConsoleCaptureTests
{
    const string DevicesNew = """
[dshow @ 000001f8a1b2c3d0] "Elgato Game Capture HD60 S+" (video)
[dshow @ 000001f8a1b2c3d0]   Alternative name "@device_pnp_\\?\usb#vid_0fd9&pid_006a&mi_00#7&2b1f&0&0000#{65e8773d-8f56-11d0-a3b9-00a0c9223196}\global"
[dshow @ 000001f8a1b2c3d0] "Integrated Webcam" (video)
[dshow @ 000001f8a1b2c3d0]   Alternative name "@device_pnp_\\?\usb#vid_0c45&pid_6a10"
[dshow @ 000001f8a1b2c3d0] "OBS Virtual Camera" (none)
[dshow @ 000001f8a1b2c3d0] "Microphone (Realtek(R) Audio)" (audio)
[dshow @ 000001f8a1b2c3d0]   Alternative name "@device_cm_{33D9A762-90C8-11D0-BD43-00A0C911CE86}\wave_{1}"
[dshow @ 000001f8a1b2c3d0] "Digital Audio Interface (Game Capture HD60 S+)" (audio)
[dshow @ 000001f8a1b2c3d0]   Alternative name "@device_cm_{33D9A762-90C8-11D0-BD43-00A0C911CE86}\wave_{2}"
[in#0 @ 000001f8a1b2c3d0] Error opening input: Immediate exit requested
dummy: Immediate exit requested
""";

    const string DevicesOld = """
[dshow @ 0000020] DirectShow video devices (some may be both video and audio devices)
[dshow @ 0000020]  "AVerMedia Live Gamer ULTRA GC553"
[dshow @ 0000020]     Alternative name "@device_pnp_\\?\usb#vid_07ca"
[dshow @ 0000020] DirectShow audio devices
[dshow @ 0000020]  "AVerMedia Live Gamer ULTRA Audio"
[dshow @ 0000020]     Alternative name "@device_cm_{33D9}\wave_{3}"
""";

    const string Options = """
[dshow @ 0000018c] DirectShow video device options (from video devices)
[dshow @ 0000018c]  Pin "Capture" (alternative pin name "0")
[dshow @ 0000018c]   pixel_format=yuyv422  min s=1920x1080 fps=59.9402 max s=1920x1080 fps=60
[dshow @ 0000018c]   pixel_format=nv12  min s=1920x1080 fps=59.9402 max s=1920x1080 fps=60
[dshow @ 0000018c]   pixel_format=nv12  min s=1920x1080 fps=119.88 max s=1920x1080 fps=120
[dshow @ 0000018c]   pixel_format=nv12  min s=1280x720 fps=59.9402 max s=1280x720 fps=60
[dshow @ 0000018c]   vcodec=mjpeg  min s=3840x2160 fps=29.97 max s=3840x2160 fps=30
[dshow @ 0000018c]   pixel_format=yuyv422  min s=2560x1440 fps=59.9402 max s=2560x1440 fps=60
[dshow @ 0000018c]   unknown compression type 0x30313050  min s=1920x1080 fps=60 max s=1920x1080 fps=60
[dshow @ 0000018c]   pixel_format=nv12  min s=160x120 fps=30 max s=160x120 fps=30
""";

    [Fact]
    public void FindsCardsAndSound_NewFormat()
    {
        var (video, audio) = CaptureCards.ParseDevices(DevicesNew);
        Assert.Equal(new[] { "Elgato Game Capture HD60 S+", "Integrated Webcam" }, video);
        Assert.Equal(new[] { "Microphone (Realtek(R) Audio)", "Digital Audio Interface (Game Capture HD60 S+)" }, audio);
        Assert.True(CaptureCards.LooksLikeWebcam("Integrated Webcam"));
        Assert.False(CaptureCards.LooksLikeWebcam("Elgato Game Capture HD60 S+"));
        Assert.False(CaptureCards.LooksLikeWebcam("Cam Link 4K"));
    }

    [Fact]
    public void FindsCardsAndSound_OldFormat()
    {
        var (video, audio) = CaptureCards.ParseDevices(DevicesOld);
        Assert.Equal(new[] { "AVerMedia Live Gamer ULTRA GC553" }, video);
        Assert.Equal(new[] { "AVerMedia Live Gamer ULTRA Audio" }, audio);
    }

    [Fact]
    public void MatchesTheCardsOwnSound()
    {
        var (_, audio) = CaptureCards.ParseDevices(DevicesNew);
        Assert.Equal("Digital Audio Interface (Game Capture HD60 S+)", CaptureCards.MatchAudio("Elgato Game Capture HD60 S+", audio));
        Assert.Equal("AVerMedia Live Gamer ULTRA Audio", CaptureCards.MatchAudio("AVerMedia Live Gamer ULTRA GC553", new[] { "Microphone (USB)", "AVerMedia Live Gamer ULTRA Audio" }));
        Assert.Equal("Cam Link 4K", CaptureCards.MatchAudio("Cam Link 4K", new[] { "Headset (Arctis 7)", "Cam Link 4K" }));
        Assert.Null(CaptureCards.MatchAudio("USB Video", new[] { "Microphone (Realtek(R) Audio)" }));
    }

    [Fact]
    public void ReadsModes_AndPicksTheBest()
    {
        var modes = CaptureCards.ParseModes(Options);
        Assert.DoesNotContain(modes, m => m.Width == 160);           // too small to be a picture
        var choices = CaptureCards.Choices(modes);
        // One choice per size and frame rate; 1080p 60 is read as NV12 (no conversion), not YUYV.
        var p60 = Assert.Single(choices, m => m.Key == "1920x1080@60");
        Assert.Equal("nv12", p60.Format);
        Assert.Contains(choices, m => m.Key == "3840x2160@30" && m.Compressed && m.Format == "mjpeg");
        Assert.Equal("4K 30", choices.First().Label);
        // Automatic: 1080p at the highest frame rate, uncompressed.
        var best = CaptureCards.Best(modes);
        Assert.Equal("1920x1080@120", best.Key);
        Assert.Equal("1080p 120", best.Label);
        Assert.Equal("1920x1080@60", CaptureCards.Pick(modes, "1920x1080@60").Key);
        Assert.Equal("1920x1080@120", CaptureCards.Pick(modes, "auto").Key);
        Assert.Equal("1920x1080@120", CaptureCards.Pick(modes, "1234x567@60").Key);   // gone: back to automatic
        Assert.Null(CaptureCards.Best(Array.Empty<CaptureMode>()));
    }

    [Fact]
    public void InputArguments()
    {
        var src = new CaptureSource("Elgato Game Capture HD60 S+", "Digital Audio Interface (Game Capture HD60 S+)", new CaptureMode(1920, 1080, 60, "nv12", false));
        var a = CaptureCards.InputArgs(src);
        Assert.Contains("-f dshow", a);
        Assert.Contains("-pixel_format nv12 -video_size 1920x1080 -framerate 60", a);
        Assert.Contains("-audio_buffer_size 50", a);
        Assert.EndsWith("-i video=\"Elgato Game Capture HD60 S+\":audio=\"Digital Audio Interface (Game Capture HD60 S+)\"", a);
        var mj = CaptureCards.InputArgs(new CaptureSource("Cam \"Link\"", null, new CaptureMode(3840, 2160, 29.97, "mjpeg", true)));
        Assert.Contains("-vcodec mjpeg", mj);
        Assert.Contains("-framerate 29.97", mj);
        Assert.Contains("video=\"Cam Link\"", mj);
        Assert.DoesNotContain("audio=", mj);
        Assert.Equal(30, new CaptureSource("x", null, new CaptureMode(3840, 2160, 29.97, "mjpeg", true)).Fps);
        Assert.Equal(60, new CaptureSource("x", null, null).Fps);
    }

    static readonly Encoder Nvenc = new("h264_nvenc", "h264", "NVIDIA", true);

    [Fact]
    public void RecorderRecordsTheCard_WithItsSound()
    {
        var card = new CaptureSource("HD60", "HD60 Audio", new CaptureMode(1920, 1080, 60, "nv12", false));
        var titles = new List<string>();
        var a = ReplayRecorder.Arguments(new ClipSettings { Fps = 144 }, Nvenc, null, null, titles: titles, card: card);
        Assert.Contains("-f dshow", a);
        Assert.DoesNotContain("ddagrab", a);
        Assert.DoesNotContain("gfxcapture", a);
        Assert.Contains("[0:v]fps=60,format=nv12[v]", a);          // the card's frame rate, not the PC setting
        Assert.Contains("-map 0:a", a);                             // the console's sound
        Assert.Equal(new[] { "All sound" }, titles);
        Assert.Contains("-c:a aac", a);

        // With the microphone: everything, then the console alone, then the mic alone.
        titles.Clear();
        var m = ReplayRecorder.Arguments(new ClipSettings(), Nvenc, null, @"\\.\pipe\mic", titles: titles, card: card);
        Assert.Contains("[0:a]asplit=2[g1][g2]", m);
        Assert.Equal(new[] { "All sound", "Console", "Microphone" }, titles);

        // A smaller size was picked: resized once, on the way to the encoder.
        var small = ReplayRecorder.Arguments(new ClipSettings { Resolution = "720" }, Nvenc, null, null, card: card);
        Assert.Contains("scale=-2:720:flags=bicubic,format=nv12[v]", small);

        // No console sound picked.
        var mute = ReplayRecorder.Arguments(new ClipSettings(), Nvenc, null, null, card: card with { Audio = null });
        Assert.DoesNotContain("-map 0:a", mute);
        Assert.DoesNotContain("-c:a", mute);
    }

    [Fact]
    public void ExplainsWhatWentWrong()
    {
        Assert.Contains("can't find the capture card", CaptureCards.Explain("Could not find video device with name [HD60] among source devices of type video."));
        Assert.Contains("Another app", CaptureCards.Explain("Could not run graph (sometimes caused by a device already in use by other application)"));
        Assert.Contains("Automatic", CaptureCards.Explain("Could not set video options"));
        Assert.Contains("HDMI IN", CaptureCards.Explain(""));
    }

    [Fact]
    public void SettingsDefault_ToThisPC()
    {
        var s = new ClipSettings();
        Assert.False(s.RecordsConsole());
        Assert.Equal("auto", s.CaptureMode);
        s.Source = "console";
        Assert.True(s.RecordsConsole());
        Assert.False(s.PhoneEnabled);
    }
}
