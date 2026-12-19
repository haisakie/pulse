using Pulse.Core.Poe2;
using Xunit;

namespace PulseOptimizer.Tests;

public class Poe2MakerTests
{
    static MakerPlan Sample()
    {
        var plan = new MakerPlan { Class = "Witch", Ascendancy = "Infernalist" };
        var main = BuildMaker.FindGems("active", "Fireball").First();
        plan.Skills.Add(new MakerSkill { Gem = main.Id, Main = true, Supports = BuildMaker.FindGems("support", "").Take(3).Select(g => g.Id).ToList() });
        plan.Targets.Add(new MakerTarget { Node = BuildMaker.FindPassives("Avatar of Fire").First().Id, Stage = 2 });
        plan.Targets.Add(new MakerTarget { Node = BuildMaker.FindPassives("Heartstopper").First().Id, Stage = 1 });
        plan.Ascendancies.AddRange(BuildMaker.AscendancyNotables("Infernalist").Take(2).Select(n => n.Id));
        plan.Gear["Helmet"] = new() { "Life", "Resistances" };
        return plan;
    }

    [Fact]
    public void Tree_data_loads_with_every_class_and_a_way_to_its_keystones()
    {
        var classes = BuildMaker.Classes();
        Assert.Contains(classes, c => c.Class == "Witch" && c.Ascendancies.Contains("Infernalist"));
        Assert.True(classes.Count >= 8);
        Assert.NotEmpty(BuildMaker.FindPassives("life"));
        Assert.Contains(BuildMaker.FindPassives(""), n => n.Keystone);
    }

    [Fact]
    public void Planned_tree_is_a_connected_path_from_the_class_start()
    {
        var plan = Sample();
        var steps = BuildMaker.PlanTree(plan, out var unreachable);
        Assert.Empty(unreachable);
        Assert.Contains(steps, s => s.Node.Name == "Avatar of Fire");
        Assert.Contains(steps, s => s.Node.Name == "Heartstopper");
        // Mapping goals come before endgame ones.
        Assert.True(steps.FindIndex(s => s.Node.Name == "Heartstopper") < steps.FindIndex(s => s.Node.Name == "Avatar of Fire"));
        Assert.All(steps, s => Assert.Equal("", s.Node.Ascendancy));
        Assert.True(BuildMaker.PlanAscendancy(plan).Count >= 2);
    }

    [Fact]
    public void Made_build_reads_back_as_a_build_and_exports_for_the_game()
    {
        var xml = BuildMaker.ToXml(Sample());
        var b = PobBuild.FromCode(xml);
        Assert.Equal("Witch", b.Class);
        Assert.Equal("Infernalist", b.Ascendancy);
        Assert.Equal(3, b.Specs.Count);
        Assert.Equal("Fireball", b.MainSkill);
        var stages = BuildGuide.Stages(b);
        Assert.Equal(3, stages.Count);
        Assert.Equal(1, stages[0].From);
        Assert.Equal(66, stages[2].From);
        var e = BuildGuide.ToBuildFile(b, "Test");
        Assert.True(e.Passives > 10);
        Assert.Contains("Life", e.Json);
    }

    [Fact]
    public void Plan_saves_and_reads_back()
    {
        var p = Sample();
        var back = BuildMaker.Read(BuildMaker.Save(p));
        Assert.Equal(p.Class, back.Class);
        Assert.Equal(p.Targets.Count, back.Targets.Count);
        Assert.Equal(p.Gear["Helmet"], back.Gear["Helmet"]);
    }
}
