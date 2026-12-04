using Pulse.Core.Audio;
using Xunit;

namespace PulseOptimizer.Tests;

public class SoundBoostTests
{
    [Fact]
    public void The_limiter_raises_quiet_sound_and_never_clips_loud_sound()
    {
        var lim = new Limiter();
        var quiet = new float[] { 0.1f, -0.1f, 0.2f, -0.2f };
        lim.Process(quiet, quiet.Length, 2f);
        Assert.Equal(0.2f, quiet[0], 3);
        Assert.Equal(-0.4f, quiet[3], 3);

        var loud = Enumerable.Repeat(0.9f, 2000).ToArray();
        new Limiter().Process(loud, loud.Length, 3f);
        Assert.All(loud, x => Assert.InRange(x, -Limiter.Ceiling, Limiter.Ceiling));
    }

    [Fact]
    public void Each_app_gets_its_share_of_the_loudest_boost()
    {
        var (master, vols) = SoundBoost.Levels(new Dictionary<string, double> { ["Spotify"] = 2.0, ["chrome"] = 1.5 });
        Assert.Equal(2.0, master, 3);
        Assert.Equal(1f, vols["spotify"], 3);
        Assert.Equal(0.75f, vols["chrome"], 3);
        var (capped, _) = SoundBoost.Levels(new Dictionary<string, double> { ["x"] = 9 });
        Assert.Equal(SoundBoost.MaxGain, capped, 3);
    }

    [Fact]
    public void Suggests_VB_Cable_first_and_never_the_device_Windows_plays_on()
    {
        var devices = new List<(string, string)>
        {
            ("spk", "Speakers (Realtek)"),
            ("vm", "VoiceMeeter Input (VB-Audio VoiceMeeter VAIO)"),
            ("aux", "VoiceMeeter Aux Input (VB-Audio VoiceMeeter AUX VAIO)"),
            ("cable", "CABLE Input (VB-Audio Virtual Cable)"),
        };
        Assert.Equal("cable", SoundBoost.Suggest(devices, "vm")!.Value.Id);
        // Voicemeeter without VB-Cable: its AUX input, not "VoiceMeeter Input" that everything already plays on.
        Assert.Equal("aux", SoundBoost.Suggest(devices.Where(d => d.Item1 != "cable"), "vm")!.Value.Id);
        Assert.Null(SoundBoost.Suggest(new[] { ("spk", "Speakers (Realtek)") }, "spk"));
    }

    [Fact]
    public void Never_plays_the_boosted_sound_back_into_its_own_cable()
    {
        Assert.NotNull(SoundBoost.Problem(null, null, null, "spk"));
        Assert.NotNull(SoundBoost.Problem("cable", "CABLE Input (VB-Audio Virtual Cable)", null, "cable"));   // the cable is Windows' default output
        Assert.NotNull(SoundBoost.Problem("cable", "CABLE Input (VB-Audio Virtual Cable)", "cable", "spk"));
        Assert.NotNull(SoundBoost.Problem("vm", "Speakers (VB-Audio Voicemeeter VAIO)", "g733", "spk"));      // Voicemeeter's main input
        Assert.Null(SoundBoost.Problem("cable", "CABLE Input (VB-Audio Virtual Cable)", null, "spk"));
        Assert.Null(SoundBoost.Problem("aux", "VoiceMeeter Aux Input (VB-Audio VoiceMeeter AUX VAIO)", "vm", "vm"));
    }

    [Fact]
    public void Recognizes_devices_even_when_renamed_in_Windows()
    {
        Assert.Equal(SoundBoost.CableKind.VoicemeeterMain, SoundBoost.Kind("Speakers (VB-Audio Voicemeeter VAIO)"));
        Assert.Equal(SoundBoost.CableKind.VoicemeeterAux, SoundBoost.Kind("Music (VB-Audio Voicemeeter AUX VAIO)"));
        Assert.Equal(SoundBoost.CableKind.VbCable, SoundBoost.Kind("Speakers (VB-Audio Virtual Cable)"));
        Assert.Equal(SoundBoost.CableKind.None, SoundBoost.Kind("Speakers (G733 Gaming Headset)"));
        var devices = new List<(string, string)>
        {
            ("vm", "Speakers (VB-Audio Voicemeeter VAIO)"), ("g733", "Speakers (G733 Gaming Headset)"),
            ("aux", "Speakers 2 (VB-Audio Voicemeeter AUX VAIO)"), ("cable", "Speakers 3 (VB-Audio Virtual Cable)"),
        };
        Assert.Equal("cable", SoundBoost.Suggest(devices, "vm")!.Value.Id);
        Assert.Equal("aux", SoundBoost.Suggest(devices.Where(d => d.Item1 != "cable"), "vm")!.Value.Id);
        // Never Voicemeeter's main input, even when it isn't the default.
        Assert.Null(SoundBoost.Suggest(new[] { ("vm", "Speakers (VB-Audio Voicemeeter VAIO)"), ("g733", "Speakers (G733 Gaming Headset)") }, "g733"));
    }

    [Fact]
    public void Reads_Windows_per_app_device_ids()
    {
        Assert.Equal("{0.0.0.00000000}.{abc}", AppRouting.Strip(@"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{abc}#{e6327cad-dcec-4949-ae8a-991e976a79d2}"));
        Assert.Null(AppRouting.Strip(""));
    }
}
