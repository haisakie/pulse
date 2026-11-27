using System.Text.Json;
using Pulse.Core.Games.Deadlock;
using Xunit;

namespace PulseOptimizer.Tests;

public class DeadlockTests
{
    const string GameInfo =
        "\"GameInfo\"\r\n{\r\n\tgame\t\t\"Deadlock\"\r\n\tFileSystem\r\n\t{\r\n\t\tSearchPaths\r\n\t\t{\r\n" +
        "\t\t\tGame_Language\t\tcitadel_*LANGUAGE*\r\n\r\n\t\t\tGame\t\t\t\tcitadel\r\n\t\t\tGame\t\t\t\tcore\r\n\t\t}\r\n\t}\r\n}\r\n";

    [Fact]
    public void Mods_line_goes_first_in_SearchPaths_and_only_once()
    {
        var patched = DeadlockMods.WithAddons(GameInfo);
        Assert.NotNull(patched);
        Assert.True(DeadlockMods.ReadsAddons(patched));
        // First entry of the block, before the game's own folders, with the file's own line endings.
        Assert.Contains("SearchPaths\r\n\t\t{\r\n\t\t\tGame\t\t\t\tcitadel/addons\r\n\t\t\tGame_Language", patched);
        Assert.Equal(patched, DeadlockMods.WithAddons(patched));
        // Taking it out gives the original back.
        Assert.Equal(GameInfo, DeadlockMods.WithoutAddons(patched));
    }

    [Fact]
    public void A_commented_out_line_doesnt_count_and_an_unknown_file_is_left_alone()
    {
        var commented = GameInfo.Replace("\t\t\tGame\t\t\t\tcitadel\r\n", "\t\t\t// Game citadel/addons\r\n\t\t\tGame\t\t\t\tcitadel\r\n");
        Assert.False(DeadlockMods.ReadsAddons(commented));
        Assert.Null(DeadlockMods.WithAddons("\"GameInfo\" { }"));
    }

    [Fact]
    public void Mod_files_are_numbered_in_order_around_other_peoples_files()
    {
        var a = new DlMod { Id = "a", Files = { "pak01_dir.vpk" } };
        var b = new DlMod { Id = "b", Files = { "big_dir.vpk", "big_000.vpk", "big_001.vpk" } };
        var off = new DlMod { Id = "c", Files = { "x_dir.vpk" }, Enabled = false };
        var d = new DlMod { Id = "d", Files = { "weird name.vpk" } };
        // pak02 belongs to another mod manager: skipped.
        var plan = DeadlockMods.Plan(new[] { a, b, off, d }, new[] { "pak02_dir.vpk", "notes.txt" });
        Assert.Equal(new[]
        {
            ("a", "pak01_dir.vpk", "pak01_dir.vpk"),
            ("b", "big_dir.vpk", "pak03_dir.vpk"), ("b", "big_000.vpk", "pak03_000.vpk"), ("b", "big_001.vpk", "pak03_001.vpk"),
            ("d", "weird name.vpk", "pak04_dir.vpk"),
        }, plan);
    }

    [Fact]
    public void Never_more_than_pak99()
    {
        var mods = Enumerable.Range(0, 120).Select(i => new DlMod { Id = "m" + i, Files = { "pak01_dir.vpk" } });
        var plan = DeadlockMods.Plan(mods, Array.Empty<string>());
        Assert.Equal(99, plan.Count);
        Assert.Equal("pak99_dir.vpk", plan[^1].Target);
    }

    const string LocalConfig =
        "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n" +
        "\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-novid\"\n\t\t\t\t\t}\n" +
        "\t\t\t\t\t\"1422450\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1795000000\"\n\t\t\t\t\t\t\"cloud\"\n\t\t\t\t\t\t{\n\t\t\t\t\t\t\t\"quota\"\t\t\"1\"\n\t\t\t\t\t\t}\n\t\t\t\t\t}\n" +
        "\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";

    [Fact]
    public void Launch_options_are_added_changed_and_read_back_without_touching_other_games()
    {
        Assert.Equal("", SteamLaunch.Read(LocalConfig, 1422450));
        Assert.Equal("-novid", SteamLaunch.Read(LocalConfig, 730));
        var once = SteamLaunch.Write(LocalConfig, 1422450, "-dx11 +fps_max 162");
        Assert.Equal("-dx11 +fps_max 162", SteamLaunch.Read(once, 1422450));
        Assert.Equal("-novid", SteamLaunch.Read(once, 730));
        Assert.Contains("\"quota\"\t\t\"1\"", once);
        var twice = SteamLaunch.Write(once, 1422450, "-dx11");
        Assert.Equal("-dx11", SteamLaunch.Read(twice, 1422450));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(twice, "LaunchOptions\"\\s+\"-dx11\""));
        // Quotes in the options are kept.
        var quoted = SteamLaunch.Write(twice, 1422450, "+exec \"my cfg\"");
        Assert.Equal("+exec \"my cfg\"", SteamLaunch.Read(quoted, 1422450));
    }

    [Fact]
    public void A_game_Steam_hasnt_listed_yet_gets_its_own_entry()
    {
        var text = SteamLaunch.Write(LocalConfig, 999, "-dx11");
        Assert.Equal("-dx11", SteamLaunch.Read(text, 999));
        Assert.Equal("-novid", SteamLaunch.Read(text, 730));
    }

    [Theory]
    [InlineData("", true, 0, "-dx11")]
    [InlineData("-vulkan -novid", true, 237, "-novid -dx11 +fps_max 237")]
    [InlineData("-dx11 +fps_max 144 -console", false, 0, "-console")]
    [InlineData("-high +fps_max 300", false, 162, "-high +fps_max 162")]
    public void Pulse_only_changes_its_own_launch_options(string before, bool dx11, int cap, string after) =>
        Assert.Equal(after, SteamLaunch.Merge(before, dx11, cap));

    [Fact]
    public void GameBanana_lists_are_read_and_rated_mods_marked()
    {
        var json = """
        {"_aMetadata":{"_nRecordCount":2,"_bIsComplete":false,"_nPerpage":24},"_aRecords":[
          {"_idRow":711387,"_sModelName":"Mod","_sName":"Pink Drifter","_sProfileUrl":"https://gamebanana.com/mods/711387","_tsDateModified":1788032789,
           "_aPreviewMedia":{"_aImages":[{"_sBaseUrl":"https://images.gamebanana.com/img/ss/mods","_sFile":"a.jpg","_sFile220":"220-90_a.jpg"}]},
           "_aSubmitter":{"_sName":"Seaotterdawn"},"_aGame":{"_idRow":20948},"_aRootCategory":{"_sName":"Skins"},"_aSubCategory":{"_sName":"Drifter"},"_nViewCount":4},
          {"_idRow":5,"_sModelName":"Mod","_sName":"Rated","_aGame":{"_idRow":20948},"_bHasContentRatings":true},
          {"_idRow":6,"_sModelName":"Mod","_sName":"Other game","_aGame":{"_idRow":1}},
          {"_idRow":7,"_sModelName":"Sound","_sName":"A sound"}]}
        """;
        var (mods, total) = GameBanana.Parse(JsonDocument.Parse(json).RootElement);
        Assert.Equal(2, total);
        Assert.Equal(2, mods.Count);
        Assert.Equal("Pink Drifter", mods[0].Name);
        Assert.Equal("Drifter", mods[0].SubCategory);
        Assert.Equal("https://images.gamebanana.com/img/ss/mods/220-90_a.jpg", mods[0].PictureUrl);
        Assert.False(mods[0].Rated);
        Assert.True(mods[1].Rated);
    }

    [Fact]
    public void Only_GameBanana_download_links_are_used()
    {
        var json = """
        {"_bIsTrashed":false,"_bIsWithheld":false,"_aFiles":[
          {"_idRow":1801337,"_sFile":"pak52_dir_3154a.zip","_nFilesize":7493240,"_tsDateAdded":1788032691,"_sDownloadUrl":"https://gamebanana.com/dl/1801337","_sMd5Checksum":"03f6e9f9e25675d14521c84e010a33c2"},
          {"_idRow":2,"_sFile":"elsewhere.zip","_sDownloadUrl":"https://example.com/x.zip"}]}
        """;
        var files = GameBanana.ParseFiles(JsonDocument.Parse(json).RootElement);
        Assert.Single(files);
        Assert.Equal("https://gamebanana.com/dl/1801337", files[0].Url);
        Assert.Empty(GameBanana.ParseFiles(JsonDocument.Parse("{\"_bIsTrashed\":true,\"_aFiles\":[]}").RootElement));
    }
}

public class SimpleMacroTests
{
    static Pulse.Core.Input.MacroDef Seq(params Pulse.Core.Input.MacroStep[] steps) => new() { Kind = "sequence", Steps = steps.ToList() };
    static Pulse.Core.Input.MacroStep Tap(int vk, double ms = 0) => new() { Do = "tap", Key = vk, Ms = ms };
    static Pulse.Core.Input.MacroStep Wait(double ms) => new() { Do = "wait", Ms = ms };

    [Fact]
    public void The_1nq_macro_reads_as_three_keys_at_the_fast_speed()
    {
        var m = Seq(Tap(0x31, 1), Wait(1), Tap(0x51, 1), Wait(1), Tap(0x31, 1));
        var s = Pulse.Core.Input.SimpleMacro.Read(m);
        Assert.NotNull(s);
        Assert.Equal(new[] { 0x31, 0x51, 0x31 }, s.Keys);
        Assert.Equal("fast", Pulse.Core.Input.SimpleMacro.SpeedOf(s.Gap));
    }

    [Fact]
    public void Writing_and_reading_back_gives_the_same_keys_and_gap()
    {
        var m = new Pulse.Core.Input.MacroDef { Kind = "sequence" };
        Pulse.Core.Input.SimpleMacro.Write(m, new[] { 0x5A, Pulse.Core.Input.Keys.VK_XBUTTON1, 0x58 }, 30);
        Assert.Equal(5, m.Steps.Count);
        Assert.Equal("click", m.Steps[2].Do);
        var s = Pulse.Core.Input.SimpleMacro.Read(m);
        Assert.Equal(new[] { 0x5A, Pulse.Core.Input.Keys.VK_XBUTTON1, 0x58 }, s.Keys);
        Assert.Equal(30, s.Gap);
        Pulse.Core.Input.SimpleMacro.Write(m, new[] { 0x31, 0x32 }, 0);
        Assert.Equal(2, m.Steps.Count);
        Assert.Equal(0, Pulse.Core.Input.SimpleMacro.Read(m).Gap);
    }

    [Fact]
    public void Anything_more_needs_the_step_by_step_editor()
    {
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(Seq(Tap(0x31), Wait(10), Tap(0x32), Wait(50), Tap(0x33))));
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(Seq(Tap(0x31), new() { Do = "text", Text = "gg" })));
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(Seq(Tap(0x31, 200))));
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(Seq(Tap(0x31), Wait(20))));
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(Seq(Tap(0x31), Wait(10), Tap(0x32), Tap(0x33))));
        var withCtrl = Seq(Tap(0x31));
        withCtrl.Ctrl = true;
        Assert.Null(Pulse.Core.Input.SimpleMacro.Read(withCtrl));
        Assert.NotNull(Pulse.Core.Input.SimpleMacro.Read(Seq()));
    }
}

public class DeadlockBuildTests
{
    [Fact]
    public void Builds_that_win_over_many_games_beat_lucky_ones()
    {
        var builds = new[]
        {
            new DlBuild(1, 2000, 1100, 500),   // 55% over 2,000 games
            new DlBuild(2, 120, 84, 30),       // 70% over 120 games: could be luck
            new DlBuild(3, 50, 45, 10),        // too few games to rank at all
            new DlBuild(4, 5000, 2400, 900),   // 48%, very sure
        };
        var ranked = DeadlockBuilds.Rank(builds);
        // 70% over 120 is still clearly better than 55% over 2,000 (its low end is 61%); 48% over 5,000 is last.
        Assert.Equal(new long[] { 2, 1, 4 }, ranked.Select(b => b.Id));
        // But a big win rate over few games doesn't beat a solid one: 65% of 100 vs 58% of 3,000.
        Assert.True(DeadlockBuilds.WilsonLow(65, 100) < DeadlockBuilds.WilsonLow(1740, 3000));
        Assert.DoesNotContain(ranked, b => b.Id == 3);
        Assert.True(DeadlockBuilds.WilsonLow(1100, 2000) > DeadlockBuilds.WilsonLow(2400, 5000));
    }

    [Fact]
    public void Heroes_and_build_stats_are_read()
    {
        var heroes = DeadlockBuilds.ParseHeroes(JsonDocument.Parse("""
            [{"id":15,"name":"Bebop","images":{"icon_image_small":"https://assets-bucket.deadlock-api.com/x/bebop.png","icon_image_small_webp":"https://assets-bucket.deadlock-api.com/x/bebop.webp"}},
             {"id":99,"name":"Secret","disabled":true},
             {"id":1,"name":"Abrams","in_development":false,"images":{}}]
            """).RootElement);
        Assert.Equal(new[] { "Abrams", "Bebop" }, heroes.Select(h => h.Name));
        Assert.EndsWith("bebop.png", heroes[1].IconUrl);
        var stats = DeadlockBuilds.ParseStats(JsonDocument.Parse("""[{"hero_build_id":411712,"matches":1373,"wins":685,"players":450},{"hero_build_id":0,"matches":5,"wins":1}]""").RootElement);
        Assert.Single(stats);
        Assert.Equal(411712, stats[0].Id);
        Assert.Equal(685 / 1373.0, stats[0].WinRate, 6);
    }
}

public class DeadlockConVarTests
{
    const string Gi =
        "\"GameInfo\"\r\n{\r\n\tFileSystem\r\n\t{\r\n\t\tSearchPaths\r\n\t\t{\r\n\t\t\tGame\t\t\t\tcitadel\r\n\t\t}\r\n\t}\r\n" +
        "\tConVars\r\n\t{\r\n\t\t\"rate\"\r\n\t\t{\r\n\t\t\t\"min\"\t\"98304\"\r\n\t\t\t\"default\"\t\"786432\"\r\n\t\t}\r\n\t\t\"sv_minrate\"\t\t\"98304\"\r\n\t}\r\n" +
        "\t\"r_aspectratio\"\t\"9.9\"\r\n}\r\n"; // the same name outside ConVars must never be touched

    [Fact]
    public void A_setting_is_added_to_ConVars_changed_and_removed()
    {
        var on = DeadlockMods.WithConVar(Gi, "r_aspectratio", "2.3");
        Assert.Equal("2.3", DeadlockMods.ReadConVar(on, "r_aspectratio"));
        Assert.Contains("\tConVars\r\n\t{\r\n\t\t\"r_aspectratio\"\t\t\"2.3\"\r\n\t\t\"rate\"", on);
        var again = DeadlockMods.WithConVar(on, "r_aspectratio", "2.7");
        Assert.Equal("2.7", DeadlockMods.ReadConVar(again, "r_aspectratio"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(again, "r_aspectratio\"\t\t"));
        Assert.Equal(Gi, DeadlockMods.WithoutConVar(again, "r_aspectratio"));
        // Untouched: the nested entry and the same name outside the block.
        Assert.Contains("\"default\"\t\"786432\"", again);
        Assert.Contains("\t\"r_aspectratio\"\t\"9.9\"\r\n}", again);
        Assert.Null(DeadlockMods.ReadConVar(Gi, "r_aspectratio"));
    }

    [Fact]
    public void No_ConVars_block_means_no_change()
    {
        Assert.Null(DeadlockMods.WithConVar("\"GameInfo\"\n{\n}\n", "r_aspectratio", "2.3"));
    }
}

public class DeadlockNoConVarsTests
{
    const string Gi = "\"GameInfo\"\r\n{\r\n\tFileSystem\r\n\t{\r\n\t\tSearchPaths\r\n\t\t{\r\n\t\t\tGame citadel\r\n\t\t}\r\n\t}\r\n\tConVars\r\n\t{\r\n\t\t\"rate\"\t\"786432\"\r\n\t}\r\n}\r\n";

    [Fact]
    public void Pulse_takes_out_the_wide_view_line_it_wrote_before_and_never_adds_one()
    {
        var old = Pulse.Core.TweakEngine.State.Deadlock;
        try
        {
            Pulse.Core.TweakEngine.State.Deadlock = new DeadlockSettings { WideView = 3.0, WideViewWritten = true };
            var withOld = DeadlockMods.WithConVar(Gi, "r_aspectratio", "3");
            Assert.Null(DeadlockMods.ReadConVar(DeadlockMods.Patched(withOld), "r_aspectratio"));

            Pulse.Core.TweakEngine.State.Deadlock = new DeadlockSettings { WideView = 3.0 };
            Assert.Null(DeadlockMods.ReadConVar(DeadlockMods.Patched(Gi), "r_aspectratio"));
            // Someone else's line stays: Pulse only removes what it wrote.
            Assert.Equal("3", DeadlockMods.ReadConVar(DeadlockMods.Patched(withOld), "r_aspectratio"));
        }
        finally { Pulse.Core.TweakEngine.State.Deadlock = old; }
    }
}

public class StretchedLaunchTests
{
    [Fact]
    public void A_resolution_goes_in_with_fullscreen_and_replaces_the_old_one()
    {
        var o = SteamLaunch.Merge("-novid -w 1920 -h 1080 -sw", true, 0, 1440, 1080);
        Assert.Equal("-novid -dx11 -fullscreen -w 1440 -h 1080", o);
        Assert.Equal((1440, 1080), SteamLaunch.Resolution(o));
        Assert.Equal("-novid -dx11", SteamLaunch.Merge(o, true, 0, 0, 0));
        // Without a resolution choice, an existing one is left alone.
        Assert.Equal("-fullscreen -w 1440 -h 1080 +fps_max 237", SteamLaunch.Merge("-fullscreen -w 1440 -h 1080", false, 237));
        Assert.Equal((0, 0), SteamLaunch.Resolution("-novid"));
    }
}

public class DeadlockVideoTests
{
    const string Video = "\"video.cfg\"\r\n{\r\n\t\"setting.defaultres\"\t\t\"2560\"\r\n\t\"setting.mat_vsync\"\t\t\"1\"\r\n\t\"setting.r_citadel_ssao\"\t\t\"2\"\r\n\t\"setting.r_texture_stream_mip_bias\"\t\t\"0\"\r\n}\r\n";

    [Fact]
    public void Sets_Pulse_settings_keeps_the_rest_and_undoes_only_its_own()
    {
        var on = DeadlockVideo.With(Video, DeadlockVideo.Config);
        Assert.True(DeadlockVideo.Has(on));
        Assert.Equal("0", DeadlockVideo.Read(on, "setting.mat_vsync"));
        Assert.Equal("2560", DeadlockVideo.Read(on, "setting.defaultres"));        // resolution untouched
        Assert.Equal("0", DeadlockVideo.Read(on, "setting.r_texture_stream_mip_bias")); // textures untouched
        Assert.EndsWith("\"\r\n}\r\n", on);                                          // added inside the block
        // The player changes their resolution later; Undo keeps that and puts back only Pulse's settings.
        var later = on.Replace("\"2560\"", "\"1920\"");
        var undone = DeadlockVideo.Restored(later, Video);
        Assert.Equal("1", DeadlockVideo.Read(undone, "setting.mat_vsync"));
        Assert.Equal("2", DeadlockVideo.Read(undone, "setting.r_citadel_ssao"));
        Assert.Equal("1920", DeadlockVideo.Read(undone, "setting.defaultres"));
        Assert.Null(DeadlockVideo.With("not a settings file", DeadlockVideo.Config));
    }
}
