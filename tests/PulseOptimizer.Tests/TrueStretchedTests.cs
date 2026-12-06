using Pulse.Core.Games.Valorant;
using Xunit;

namespace PulseOptimizer.Tests;

public class TrueStretchedTests
{
    [Theory]
    [InlineData(1440, 1080, 1920, 1080, true)]   // 4:3 on 16:9
    [InlineData(1280, 960, 1920, 1080, true)]
    [InlineData(1280, 1024, 2560, 1440, true)]   // 5:4
    [InlineData(1680, 1050, 1920, 1080, true)]   // 16:10
    [InlineData(1600, 900, 1920, 1080, false)]   // same shape: no stretch
    [InlineData(1024, 576, 1920, 1080, false)]
    [InlineData(800, 600, 1920, 1080, false)]    // too small to play
    public void Only_resolutions_narrower_than_the_screen_stretch(int w, int h, int sw, int sh, bool stretch) =>
        Assert.Equal(stretch, TrueStretched.IsStretchShape(w, h, sw, sh));

    const string Loading = "[2026.12.06-09.25.22:649][992]LogGameFlowStateManager: [PlatformTime: 134761.737268] Transitioning from MainMenu to TransitionToInGame\n"
        + "[2026.12.06-09.25.27:934][174]LogMapLoadModel: Update: [Map Name: RangeV2 | Changed: TRUE]\n";
    const string MapShows = "[2026.12.06-09.25.37:595][924]LogGameFlowStateManager: Reconcile called with state: TransitionToInGame and new state: InGame. Changing state.\n"
        + "[2026.12.06-09.25.37:595][924]LogGameFlowStateManager: [PlatformTime: 134776.684068] Transitioning from TransitionToInGame to InGame\n"
        + "[2026.12.06-09.25.37:595][924]LogGameFlowStateManager: [PlatformTime: 134776.684071] Current state TransitionToInGame exiting to InGame\n";
    const string Quit = "[2026.12.06-09.26.02:905][715]LogGameFlowStateManager: [PlatformTime: 134801.992917] Transitioning from InGame to TransitionToInGame\n"
        + "[2026.12.06-09.26.02:906][715]LogShooterPlayerController: Warning: [Client] Me Disconnect Reason: ManualQuit. Context: \n"
        + "[2026.12.06-09.26.02:906][715]LogGameFlowStateManager: [PlatformTime: 134801.995415] Transitioning from TransitionToInGame to TransitionToMainMenu\n";

    [Fact]
    public void It_stretches_when_the_map_shows_not_during_the_loading_screen()
    {
        var f = TrueStretched.LastFlow(Loading, "MainMenu");
        Assert.Equal("TransitionToInGame", f);                       // loading screen: leave the screen alone
        Assert.Equal("InGame", TrueStretched.LastFlow(MapShows, f)); // map shows: stretch
    }

    [Fact]
    public void Rounds_and_other_lines_dont_move_it()
    {
        Assert.Equal("InGame", TrueStretched.LastFlow("[2026.12.06-05.27.42:609][302]LogShooterGameState: Warning: Gameplay started at local time 0.007812\n", "InGame"));
        Assert.Equal("InGame", TrueStretched.LastFlow("", "InGame"));
        Assert.Equal("InGame", TrueStretched.LastFlow(null, "InGame"));
    }

    [Fact]
    public void It_goes_native_when_you_leave_the_match()
    {
        Assert.Equal("TransitionToMainMenu", TrueStretched.LastFlow(Quit, "InGame"));
        Assert.Equal("TransitionToMainMenu", TrueStretched.LastFlow(
            "[2026.12.06-05.53.26:483][852]LogGameFlowStateManager: [PlatformTime: 122045.572366] Transitioning from InGame to TransitionToMainMenu\n", "InGame"));
    }

    const string Ini = "[/Script/ShooterGame.ShooterGameUserSettings]\r\nbShouldLetterbox=True\r\nbLastConfirmedShouldLetterbox=True\r\nbUseVSync=False\r\n"
        + "ResolutionSizeX=2560\r\nResolutionSizeY=1440\r\nFullscreenMode=0\r\nLastConfirmedFullscreenMode=0\r\nPreferredFullscreenMode=0\r\n\r\n"
        + "[ScalabilityGroups]\r\nsg.ResolutionQuality=100.000000\r\n";

    [Fact]
    public void It_keeps_VALORANT_on_windowed_fullscreen_and_fill()
    {
        var o = TrueStretched.WithStretchSettings(Ini);
        Assert.Contains("FullscreenMode=1\r\n", o);
        Assert.Contains("\r\nLastConfirmedFullscreenMode=1\r\n", o);
        Assert.Contains("\r\nPreferredFullscreenMode=1\r\n", o);
        Assert.Contains("\r\nbShouldLetterbox=False\r\n", o);
        Assert.Contains("\r\nbLastConfirmedShouldLetterbox=False\r\n", o);
        Assert.DoesNotContain("=True", o);
        Assert.Contains("ResolutionSizeX=2560\r\n", o);           // everything else kept
        Assert.Contains("\r\n[ScalabilityGroups]\r\nsg.ResolutionQuality=100.000000\r\n", o);
        Assert.Equal(o, TrueStretched.WithStretchSettings(o));     // already right: file left alone
    }

    [Fact]
    public void Missing_keys_are_added_to_VALORANTs_section_only()
    {
        var o = TrueStretched.WithStretchSettings("[/Script/ShooterGame.ShooterGameUserSettings]\nbUseVSync=False\n\n[Other]\nFullscreenMode=0\n");
        var mine = o[..o.IndexOf("[Other]")];
        Assert.Contains("FullscreenMode=1", mine);
        Assert.Contains("bShouldLetterbox=False", mine);
        Assert.EndsWith("[Other]\nFullscreenMode=0\n", o);          // other sections untouched
        Assert.Equal("[Somewhere]\nx=1\n", TrueStretched.WithStretchSettings("[Somewhere]\nx=1\n"));
    }

    [Theory]
    [InlineData("1920x1440", 1920, 1440)]
    [InlineData(" 1440 x 1080 ", 1440, 1080)]
    [InlineData("1280×960", 1280, 960)]
    [InlineData("1728*1080", 1728, 1080)]
    [InlineData("1600,1200", 1600, 1200)]
    [InlineData("1080 1080", 1080, 1080)]
    [InlineData("1920X1440", 1920, 1440)]
    public void Any_typed_resolution_is_read(string text, int w, int h)
    {
        Assert.True(TrueStretched.TryParse(text, out var a, out var b));
        Assert.Equal((w, h), (a, b));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1920")]
    [InlineData("abc x def")]
    [InlineData("100x100")]
    [InlineData("99999x1440")]
    [InlineData("1920x1440x60")]
    public void Nonsense_is_refused(string text) => Assert.False(TrueStretched.TryParse(text, out _, out _));

    [Fact]
    public void It_is_off_until_turned_on()
    {
        var s = new StretchedSettings();
        Assert.False(s.On);
        Assert.Equal((1440, 1080), (s.Width, s.Height));
        Assert.Equal("", s.ActiveOn);
    }
}
