using Pulse.Core;
using Pulse.Core.Declutter;
using Pulse.Core.Input;
using Xunit;

namespace PulseOptimizer.Tests;

public class CleanSlateTests
{
    static AppEntry App(string name, string kind = "Program", string remove = "\"C:\\Apps\\x\\uninstall.exe\"", string folder = "") =>
        new() { Name = name, Kind = kind, RemoveKey = remove, InstallLocation = folder };

    [Fact]
    public void Keeps_what_you_tick_and_removes_the_rest()
    {
        var items = CleanSlate.Build(new[] { App("Brave"), App("McAfee LiveSafe"), App("Spotify") }, new HashSet<string> { "Brave", "Spotify" });
        Assert.True(items.Single(i => i.Name == "Brave").Kept);
        Assert.True(items.Single(i => i.Name == "Spotify").Kept);
        Assert.False(items.Single(i => i.Name == "McAfee LiveSafe").Kept);
    }

    [Fact]
    public void VALORANT_keeps_the_Riot_Client()
    {
        var items = CleanSlate.Build(new[] { App("VALORANT", "Game"), App("Riot Client") }, new HashSet<string> { "VALORANT" });
        var riot = items.Single(i => i.Name == "Riot Client");
        Assert.True(riot.Kept);
        Assert.True(riot.Locked);
        Assert.Contains("VALORANT", riot.Detail);
    }

    [Fact]
    public void Unticking_a_game_lets_its_launcher_go()
    {
        var items = CleanSlate.Build(new[] { App("VALORANT", "Game"), App("Riot Client") }, new HashSet<string> { "VALORANT" });
        items.Single(i => i.Name == "VALORANT").Keep = SlateKeep.No;
        CleanSlate.Resolve(items);
        Assert.False(items.Single(i => i.Name == "Riot Client").Kept);
    }

    [Fact]
    public void Vanta_always_stays()
    {
        var items = CleanSlate.Build(new[] { App("Vanta") }, new HashSet<string>());
        Assert.True(items.Single().Kept);
        Assert.True(items.Single().Locked);
    }

    [Fact]
    public void Drivers_runtimes_and_anti_cheat_are_listed_but_always_stay()
    {
        var items = CleanSlate.Build(new[] { App("Riot Vanguard", "Protected"), App("Junk") }, new HashSet<string>());
        var vg = items.Single(i => i.Name == "Riot Vanguard");
        Assert.True(vg.Kept);
        Assert.True(vg.Locked);
        CleanSlate.Resolve(items);
        Assert.True(items.Single(i => i.Name == "Riot Vanguard").Kept);
        Assert.False(items.Single(i => i.Name == "Junk").Kept);
    }

    [Theory]
    [InlineData("Microsoft.WindowsStore", true)]
    [InlineData("NVIDIACorp.NVIDIAControlPanel", true)]
    [InlineData("SpotifyAB.SpotifyMusic", false)]
    [InlineData("Clipchamp.Clipchamp", false)]
    public void Store_apps_Windows_needs_are_protected(string pkg, bool expected) =>
        Assert.Equal(expected, CleanSlate.IsProtectedStoreApp(pkg));

    [Theory]
    [InlineData("MsiExec.exe /I{1234-ABCD}", "MsiExec.exe /X{1234-ABCD} /qn /norestart")]
    [InlineData("\"C:\\Program Files\\Foo\\unins000.exe\"", "\"C:\\Program Files\\Foo\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART")]
    [InlineData("\"C:\\Program Files\\Foo\\uninstall.exe\"", "\"C:\\Program Files\\Foo\\uninstall.exe\" /S")]
    [InlineData("\"C:\\Program Files\\Foo\\setup.exe\" --uninstall", "\"C:\\Program Files\\Foo\\setup.exe\" --uninstall")]
    [InlineData("\"C:\\Program Files\\Foo\\unins000.exe\" /SILENT", "\"C:\\Program Files\\Foo\\unins000.exe\" /SILENT")]
    public void Uninstallers_run_quietly_where_they_can(string cmd, string expected) =>
        Assert.Equal(expected, CleanSlate.Silent(cmd));

    [Theory]
    [InlineData(@"C:\Program Files\Foo\bar.exe", @"C:\Program Files\Foo", true)]
    [InlineData(@"""C:\Program Files\Foo\bar.exe"" --tray", @"C:\Program Files\Foo\", true)]
    [InlineData(@"C:\Program Files\FooBar\bar.exe", @"C:\Program Files\Foo", false)]
    [InlineData(@"", @"C:\Program Files\Foo", false)]
    public void Leftovers_match_whole_folders_only(string path, string folder, bool expected) =>
        Assert.Equal(expected, CleanSlate.Under(path.Split(" --")[0], folder));

    [Fact]
    public void Never_sweeps_system_or_shared_folders()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.False(CleanSlate.SafeFolder(pf, Array.Empty<string>()));
        Assert.False(CleanSlate.SafeFolder(@"C:\", Array.Empty<string>()));
        Assert.False(CleanSlate.SafeFolder(Path.Combine(pf, "Microsoft", "Edge"), Array.Empty<string>()));
        Assert.False(CleanSlate.SafeFolder(@"D:\Games", new[] { @"D:\Games\VALORANT" }));
        Assert.True(CleanSlate.SafeFolder(Path.Combine(pf, "SomeBloat"), new[] { @"D:\Games\VALORANT" }));
    }

    [Theory]
    [InlineData(new[] { "&Yes", "&No" }, 0)]
    [InlineData(new[] { "Cancel", "&Uninstall" }, 1)]
    [InlineData(new[] { "< &Back", "&Next >", "Cancel" }, 1)]
    [InlineData(new[] { "&Finish" }, 0)]
    [InlineData(new[] { "&No", "Cancel" }, -1)]
    public void Answers_uninstall_questions_but_never_says_no(string[] buttons, int expected) =>
        Assert.Equal(expected, UninstallClicker.Pick(buttons));

    [Theory]
    [InlineData("unins000", true)]
    [InlineData("Au_", true)]
    [InlineData("oalinst", true)]
    [InlineData("Uninstall", true)]
    [InlineData("explorer", false)]
    [InlineData("chrome", false)]
    public void Only_uninstaller_windows_are_answered(string process, bool expected) =>
        Assert.Equal(expected, UninstallClicker.LooksLikeUninstaller(process));

    [Fact]
    public void Finds_the_fastest_refresh_rate_at_the_same_resolution()
    {
        var best = LagCheck.Fastest(new ModeInfo(1920, 1080, 60), new[]
        {
            new ModeInfo(1920, 1080, 60), new ModeInfo(1920, 1080, 144), new ModeInfo(1920, 1080, 165), new ModeInfo(2560, 1440, 240),
        });
        Assert.Equal(165, best.Hz);
    }
}
