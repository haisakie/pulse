using System.Text.Json;
using Pulse.Core.Poe2;
using Xunit;

namespace PulseOptimizer.Tests;

public class Poe2Tests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Poe2", name));

    [Fact]
    public void Reads_a_Path_of_Building_code()
    {
        var b = PobBuild.FromCode(Fixture("pob-90pcuxN4XtJG.b64"));
        Assert.Equal("Ranger", b.Class);
        Assert.Equal("Deadeye", b.Ascendancy);
        Assert.Equal(7, b.Specs.Count);
        Assert.Equal("Campaign Start", b.Specs[0].Title);
        Assert.Equal(4, b.SkillSets.Count);
        Assert.NotEmpty(b.MainSkill);
    }

    [Fact]
    public void Stages_follow_the_guides_titles_in_level_order()
    {
        var stages = BuildGuide.Stages(PobBuild.FromCode(Fixture("pob-90pcuxN4XtJG.b64")));
        Assert.Equal(7, stages.Count);
        Assert.Equal(1, stages[0].From);
        Assert.Equal(100, stages[^1].To);
        for (int i = 1; i < stages.Count; i++)
        {
            Assert.True(stages[i].From > stages[i - 1].From, $"{stages[i].Title} starts after {stages[i - 1].Title}");
            Assert.Equal(stages[i].From - 1, stages[i - 1].To);
        }
        Assert.Equal(45, stages.First(s => s.Title == "Late Campaign").From);   // not mistaken for the endgame
        Assert.Equal(65, stages.First(s => s.Title == "Early Atlas").From);
        Assert.Equal("Late Campaign", BuildGuide.StageFor(stages, 50).Title);
        Assert.Equal("Campaign Start", BuildGuide.StageFor(stages, 0).Title);
    }

    [Theory]
    [InlineData("Level 1-30", 1)]
    [InlineData("lvl 45 swap", 45)]
    [InlineData("Act 3", 28)]
    [InlineData("Endgame", 65)]
    [InlineData("Late Atlas", 85)]
    [InlineData("Leveling", 1)]
    public void Levels_from_stage_titles(string title, int from) => Assert.Equal(from, BuildGuide.LevelsIn(title)?.From);

    [Fact]
    public void Writes_the_games_build_file_like_the_ones_it_accepts()
    {
        var b = PobBuild.Parse(Fixture("pob-stormweaver.xml"));
        var e = BuildGuide.ToBuildFile(b, "Stormweaver · Comet");
        Assert.EndsWith(".build", e.FileName);
        Assert.True(e.Passives > 100, "passives mapped to the game's ids");
        using var mine = JsonDocument.Parse(e.Json);
        using var game = JsonDocument.Parse(Fixture("game-accepted.build"));
        // Only fields the game's own files use, with the same shapes.
        var known = game.RootElement.EnumerateObject().Select(p => p.Name).Append("description").ToHashSet();
        foreach (var p in mine.RootElement.EnumerateObject()) Assert.Contains(p.Name, known);
        Assert.Equal("Sorceress1", mine.RootElement.GetProperty("ascendancy").GetString());
        var skill = mine.RootElement.GetProperty("skills")[0];
        Assert.StartsWith("Metadata/Items/Gem", skill.GetProperty("id").GetString());
        Assert.Equal(2, skill.GetProperty("level_interval").GetArrayLength());
        // Passive ids are the game's names ("spells18"), never Path of Building's numbers.
        foreach (var p in mine.RootElement.GetProperty("passives").EnumerateArray())
        {
            var id = p.ValueKind == JsonValueKind.String ? p.GetString() : p.GetProperty("id").GetString();
            Assert.False(int.TryParse(id, out _), id);
        }
        foreach (var slot in mine.RootElement.GetProperty("inventory_slots").EnumerateArray())
            Assert.Matches("^(Weapon[12]|Helm1|BodyArmour1|Gloves1|Boots1|Belt1|Amulet1|Ring[12]|Charm1|Flask1)$", slot.GetProperty("inventory_id").GetString());
    }

    [Fact]
    public void Reads_items()
    {
        var i = PobBuild.ParseItem("Rarity: RARE\nGale Grip\nOpulent Gloves\nUnique ID: abc\nItem Level: 80\nImplicits: 0\n+40 to maximum Life\n{crafted}+30% to Cold Resistance\n");
        Assert.Equal("RARE", i.Rarity);
        Assert.Equal("Opulent Gloves", i.Base);
        Assert.Equal(new[] { "+40 to maximum Life", "+30% to Cold Resistance" }, i.Mods);
    }

    [Fact]
    public void Reads_the_games_log_and_never_chat()
    {
        var area = PoeLog.Parse("2026/12/17 22:09:40 46018781 775ae813 [INFO Client 8880] [SCENE] Set Source [The Grelwood]");
        Assert.Equal(PoeEventKind.Area, area.Kind);
        Assert.Equal("The Grelwood", area.Name);
        Assert.Null(PoeLog.Parse("2026/12/17 22:09:40 46018781 775ae813 [INFO Client 8880] [SCENE] Set Source [(null)]"));
        var lvl = PoeLog.Parse("2026/12/17 11:09:20 6399031 2caa05ff [DEBUG Client 2432] Generating level 22 area \"G2_13\" with seed 509174845");
        Assert.Equal(22, lvl.Level);
        var up = PoeLog.Parse("2026/12/17 11:18:00 6918890 3ef23181 [INFO Client 2432] : Exile_One (Shadow) is now level 23");
        Assert.Equal(("Exile_One", "Shadow", 23), (up.Name, up.Class, up.Level));
        var died = PoeLog.Parse("2026/12/17 11:53:57 9075921 3ef23181 [INFO Client 19244] : Exile_One has been slain.");
        Assert.Equal(PoeEventKind.Died, died.Kind);
        // Someone typing it in chat isn't a level-up or a death.
        Assert.Null(PoeLog.Parse("2026/12/17 11:53:57 9075921 3ef23181 [INFO Client 19244] #Troll: Exile_One (Shadow) is now level 99"));
        Assert.Null(PoeLog.Parse("2026/12/17 11:53:57 9075921 3ef23181 [INFO Client 19244] @From Troll: Exile_One has been slain."));
    }

    [Fact]
    public void Follows_the_log_from_its_end()
    {
        var path = Path.Combine(Path.GetTempPath(), $"poe-log-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "2026/12/17 11:00:00 1 a [INFO Client 1] : Old (Monk) is now level 2\n");
        var log = new PoeLog(path);
        Assert.Empty(log.Read());
        File.AppendAllText(path, "2026/12/17 11:01:00 1 a [INFO Client 1] [SCENE] Set Source [Clearfell]\n2026/12/17 11:01:01 1 a [INFO Client 1] : Me has been sl");
        var e = log.Read();
        Assert.Single(e);
        File.AppendAllText(path, "ain.\n");
        Assert.Equal(PoeEventKind.Died, Assert.Single(log.Read()).Kind);
        File.Delete(path);
    }

    [Fact]
    public async Task Other_links_are_never_fetched()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => PobBuild.CodeFrom("https://example.com/build/abc"));
        Assert.Contains("pobb.in", ex.Message);
        Assert.Equal("abc", await PobBuild.CodeFrom("  abc "));   // not a link: the code itself
    }

    [Fact]
    public async Task Reads_a_PoE_Vault_planner_link_without_going_online()
    {
        var code = await PobBuild.CodeFrom(Fixture("vault-monk.txt"));
        Assert.StartsWith(PobBuild.VaultPrefix, code);
        var b = PobBuild.FromCode(code);
        Assert.Equal("Monk", b.Class);
        Assert.Equal("Martial Artist", b.Ascendancy);
        Assert.Equal(6, b.Specs.Count);
        Assert.Equal("End of Act 1", b.Specs[0].Title);
        Assert.Equal("Glacial Cascade", b.MainSkill);
        Assert.Contains(b.Items.Values, i => i.Base == "Narrow Hood" && i.Mods.Contains("+85 to maximum Life"));
        var stages = BuildGuide.Stages(b);
        Assert.Equal(new[] { 1, 16, 28, 40, 52, 58 }, stages.Select(s => s.From));
        var e = BuildGuide.ToBuildFile(b, "Martial Artist · Glacial Cascade");
        Assert.True(e.Passives > 100);
        Assert.Equal("Monk1", JsonDocument.Parse(e.Json).RootElement.GetProperty("ascendancy").GetString());
    }

    [Fact]
    public void Links_and_codes()
    {
        Assert.True(PobBuild.LooksLikeCode(Fixture("pob-90pcuxN4XtJG.b64").Trim()));
        Assert.False(PobBuild.LooksLikeCode("<html>"));
    }

    [Fact]
    public void Gear_help_knows_the_base_and_how_to_get_it()
    {
        var b = ItemHelp.BaseOf("Cultist Crown");
        Assert.NotNull(b);
        Assert.Equal("Helmet", b.Type);
        Assert.Equal(16, b.Level);
        var rare = ItemHelp.For(new PobItem { Rarity = "RARE", Name = "Doom Crown", Base = "Cultist Crown", Mods = { "+85 to maximum Life", "+30% to Fire Resistance" } });
        Assert.Equal("Cultist Crown", rare.Title);
        Assert.Equal(2, rare.AimFor.Count);
        Assert.Contains(rare.Ways, w => w.Title == "Craft" && w.Text.Contains("Regal"));
        Assert.Contains("Area level 16+", rare.Facts);
        Assert.Contains(rare.Ways, w => w.Text.Contains("Any armour and energy shield helmet works"));
        var staff = ItemHelp.For(new PobItem { Rarity = "RARE", Base = "Long Quarterstaff", Mods = { "+1 to Level of all Melee Skills" } });
        Assert.DoesNotContain(staff.Ways, w => w.Text.Contains("Any "));
        var unique = ItemHelp.For(new PobItem { Rarity = "UNIQUE", Name = "Goldrim", Base = "Felt Cap" });
        Assert.Equal("Goldrim", unique.Search);
        Assert.Contains(unique.Ways, w => w.Title == "Buy");
    }
}
