using System.Text.Json;

namespace Pulse.Core.Poe2;

/// <summary>A gem as you set it: the game's id and its name.</summary>
public sealed class EditGem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>A skill as you set it: the skill gem and its supports.</summary>
public sealed class EditSkill
{
    public EditGem Main { get; set; } = new();
    public List<EditGem> Supports { get; set; } = new();
}

/// <summary>A piece of gear as you set it. Removed: the slot is left empty.</summary>
public sealed class EditItem
{
    public string Rarity { get; set; } = "RARE";
    public string Name { get; set; } = "";
    public string Base { get; set; } = "";
    public List<string> Mods { get; set; } = new();
    public bool Removed { get; set; }
}

/// <summary>Your changes to one stage. Null or empty parts follow the guide.</summary>
public sealed class StageEdit
{
    /// <summary>The level the stage starts at.</summary>
    public int? From { get; set; }
    /// <summary>The stage's skills, all of them, once you've changed any (null: the guide's).</summary>
    public List<EditSkill> Skills { get; set; }
    /// <summary>Gear by slot ("Helmet", "Ring 1").</summary>
    public Dictionary<string, EditItem> Gear { get; set; } = new();
    /// <summary>Passives added (their ids) with the way to them, and passives taken out.</summary>
    public List<int> AddPassives { get; set; } = new();
    public List<int> RemovePassives { get; set; } = new();
}

/// <summary>
/// Your changes to an imported or made build, kept apart from the build itself so "Reset to the guide" is always
/// there. They're laid over the build each time it's read, so the page, the guide in the game and the game's Build
/// Planner all follow the build as you changed it.
/// </summary>
public sealed class BuildEdits
{
    public Dictionary<int, StageEdit> Stages { get; set; } = new();

    public bool Any => Stages.Values.Any(s => s.From != null || s.Skills != null || s.Gear.Count > 0 || s.AddPassives.Count > 0 || s.RemovePassives.Count > 0);

    public StageEdit For(int stage) => Stages.TryGetValue(stage, out var e) ? e : Stages[stage] = new StageEdit();

    public static BuildEdits Read(string json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<BuildEdits>(json) ?? new(); }
        catch { return new(); }
    }

    public string Save() => Any ? JsonSerializer.Serialize(this) : "";

    /// <summary>The guide's skills for a stage, as editable skills (the starting point for your changes).</summary>
    public static List<EditSkill> SkillsOf(BuildStage stage) =>
        (stage.Skills?.Skills ?? new()).Where(s => s.Enabled && s.Main != null)
            .Select(s => new EditSkill
            {
                Main = new EditGem { Id = s.Main.Id, Name = s.Main.Name },
                Supports = s.Supports.Select(g => new EditGem { Id = g.Id, Name = g.Name }).ToList(),
            }).ToList();

    /// <summary>
    /// Lays the changes over the build and its stages: each stage gets its own tree, skills and gear (copies, so a
    /// change to one stage never moves another), and the build's lists are rebuilt from them for the game's Build Planner.
    /// </summary>
    public void Apply(PobBuild b, List<BuildStage> stages)
    {
        if (!Any || stages.Count == 0) return;
        int nextItem = b.Items.Count == 0 ? 1 : b.Items.Keys.Max() + 1;
        for (int i = 0; i < stages.Count; i++)
        {
            var st = stages[i];
            st.Tree = st.Tree == null ? null : new PobSpec { Title = st.Tree.Title, Nodes = st.Tree.Nodes.ToList(), WeaponSet1 = st.Tree.WeaponSet1.ToList(), WeaponSet2 = st.Tree.WeaponSet2.ToList() };
            st.Gear = st.Gear == null ? null : new PobItemSet { Title = st.Gear.Title, Slots = st.Gear.Slots.ToList() };
            if (!Stages.TryGetValue(i, out var e)) continue;

            if (e.From is int from) st.From = Math.Clamp(from, 1, 100);

            if (e.Skills != null)
                st.Skills = new PobSkillSet
                {
                    Title = st.Skills?.Title ?? st.Title,
                    Skills = e.Skills.Select(s => new PobSkill
                    {
                        Label = s.Main.Name,
                        Gems = new[] { new PobGem { Id = s.Main.Id, Name = s.Main.Name, Level = 20 } }
                            .Concat(s.Supports.Select(g => new PobGem { Id = g.Id, Name = g.Name, Level = 1 })).ToList(),
                    }).ToList(),
                };

            if (e.Gear.Count > 0)
            {
                st.Gear ??= new PobItemSet { Title = st.Title };
                foreach (var (slot, item) in e.Gear)
                {
                    st.Gear.Slots.RemoveAll(s => s.Slot == slot);
                    if (item.Removed) continue;
                    int id = nextItem++;
                    b.Items[id] = new PobItem { Id = id, Rarity = item.Rarity, Name = item.Name, Base = item.Base, Mods = item.Mods.ToList() };
                    st.Gear.Slots.Add((slot, id));
                }
            }
        }

        // Passives carry forward: what you add or take out in a stage is the same in every stage after it.
        for (int i = 0; i < stages.Count; i++)
        {
            if (!Stages.TryGetValue(i, out var e)) continue;
            foreach (var target in e.AddPassives)
                for (int j = i; j < stages.Count; j++)
                {
                    var tree = stages[j].Tree ??= new PobSpec { Title = stages[j].Title };
                    if (tree.Nodes.Contains(target)) continue;
                    var path = BuildMaker.PathFrom(tree.Nodes, target, b.Class);
                    if (path == null) continue;
                    foreach (var n in path) if (!tree.Nodes.Contains(n)) tree.Nodes.Add(n);
                }
            foreach (var gone in e.RemovePassives)
                for (int j = i; j < stages.Count; j++) stages[j].Tree?.Nodes.Remove(gone);
        }

        // Starting levels stay in order; each stage ends where the next starts.
        for (int i = 1; i < stages.Count; i++) stages[i].From = Math.Max(stages[i].From, stages[i - 1].From + 1);
        for (int i = 0; i < stages.Count; i++) stages[i].To = i == stages.Count - 1 ? 100 : Math.Max(stages[i].From, stages[i + 1].From - 1);

        b.Specs = stages.Where(s => s.Tree != null).Select(s => s.Tree).ToList();
        b.SkillSets = stages.Where(s => s.Skills != null).Select(s => s.Skills).ToList();
        b.ItemSets = stages.Where(s => s.Gear != null).Select(s => s.Gear).ToList();
        b.ActiveSkillSet = Math.Max(1, b.SkillSets.Count);
        b.ActiveItemSet = Math.Max(1, b.ItemSets.Count);
        b.MainSocketGroup = 1;
    }
}
