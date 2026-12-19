using Pulse.Core.Poe2;
using Xunit;

namespace PulseOptimizer.Tests;

public class Poe2EditTests
{
    static (PobBuild B, List<BuildStage> Stages) Made()
    {
        var plan = new MakerPlan { Class = "Witch", Ascendancy = "Infernalist" };
        var main = BuildMaker.FindGems("active", "Fireball").First();
        plan.Skills.Add(new MakerSkill { Gem = main.Id, Main = true, Supports = BuildMaker.FindGems("support", "").Take(2).Select(g => g.Id).ToList() });
        plan.Targets.Add(new MakerTarget { Node = BuildMaker.FindPassives("Heartstopper").First().Id, Stage = 1 });
        plan.Gear["Helmet"] = new() { "Life" };
        var b = PobBuild.FromCode(BuildMaker.ToXml(plan));
        return (b, BuildGuide.Stages(b));
    }

    [Fact]
    public void No_changes_leave_the_build_as_it_came()
    {
        var (b, stages) = Made();
        var before = stages.Select(s => s.From).ToList();
        BuildEdits.Read("").Apply(b, stages);
        Assert.Equal(before, stages.Select(s => s.From).ToList());
        Assert.Equal("", new BuildEdits().Save());
    }

    [Fact]
    public void Changes_reach_every_part_the_guide_follows()
    {
        var (b, stages) = Made();
        var e = new BuildEdits();
        // Skills: Fireball out, Spark in with a support, from the second stage on.
        var spark = BuildMaker.FindGems("active", "Spark").First();
        var sup = BuildMaker.FindGems("support", "").First();
        for (int j = 1; j < stages.Count; j++)
            e.For(j).Skills = new() { new EditSkill { Main = new EditGem { Id = spark.Id, Name = spark.Name }, Supports = { new EditGem { Id = sup.Id, Name = sup.Name } } } };
        // Gear, a passive and a stage level.
        e.For(1).Gear["Boots"] = new EditItem { Rarity = "UNIQUE", Name = "Wanderlust", Base = "Rough Greaves" };
        var target = BuildMaker.FindPassives("Avatar of Fire").First().Id;
        e.For(1).AddPassives.Add(target);
        e.For(1).From = 30;

        var json = e.Save();
        BuildEdits.Read(json).Apply(b, stages);

        Assert.Contains(stages[0].Skills.Skills, s => s.Main?.Name == "Fireball");
        Assert.All(stages.Skip(1), st => Assert.Equal(spark.Name, st.Skills.Skills.Single().Main.Name));
        Assert.Contains(stages[1].Skills.Skills[0].Supports, g => g.Id == sup.Id);
        var boots = stages[1].Gear.Slots.Single(s => s.Slot == "Boots");
        Assert.Equal("Wanderlust", b.Items[boots.ItemId].Name);
        Assert.DoesNotContain(stages[0].Gear?.Slots ?? new(), s => s.Slot == "Boots");
        // The passive and the way to it, in that stage and every later one, not before.
        Assert.Contains(target, stages[1].Tree.Nodes);
        Assert.Contains(target, stages[2].Tree.Nodes);
        Assert.DoesNotContain(target, stages[0].Tree.Nodes);
        Assert.Equal(30, stages[1].From);
        Assert.Equal(29, stages[0].To);
        // The build itself carries them, so the game's Build Planner gets them.
        Assert.Contains(b.Specs, s => s.Nodes.Contains(target));
        Assert.Equal(stages.Count, b.SkillSets.Count);
        Assert.Contains("Wanderlust", BuildGuide.ToBuildFile(b, "Test").Json);
    }

    [Fact]
    public void A_passive_taken_out_leaves_the_tree_from_that_stage_on()
    {
        var (b, stages) = Made();
        var heart = BuildMaker.FindPassives("Heartstopper").First().Id;
        Assert.Contains(heart, stages[2].Tree.Nodes);
        var e = new BuildEdits();
        e.For(1).RemovePassives.Add(heart);
        e.Apply(b, stages);
        Assert.DoesNotContain(heart, stages[1].Tree.Nodes);
        Assert.DoesNotContain(heart, stages[2].Tree.Nodes);
    }
}
