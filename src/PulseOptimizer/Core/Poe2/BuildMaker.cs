using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Pulse.Core.Poe2;

/// <summary>One passive on Path of Exile 2's tree: its name, what it does, and what it connects to.</summary>
public sealed record TreeNode(int Id, string Name, string Stats, bool Notable, bool Keystone, bool Jewel, bool AscendancyStart, string Ascendancy, IReadOnlyList<string> ClassStarts);

/// <summary>What you chose in the build maker. Saved, so you can come back and change it.</summary>
public sealed class MakerPlan
{
    public string Class { get; set; } = "";
    public string Ascendancy { get; set; } = "";
    /// <summary>Skills: the active gem, its supports, and the stage it comes in (0 leveling, 1 mapping, 2 endgame).</summary>
    public List<MakerSkill> Skills { get; set; } = new();
    /// <summary>Passives to aim for (notables, keystones, jewel sockets), in the order to get them, each with its stage.</summary>
    public List<MakerTarget> Targets { get; set; } = new();
    /// <summary>Ascendancy passives, in the order to take them (2 points per trial).</summary>
    public List<int> Ascendancies { get; set; } = new();
    /// <summary>Gear slot → the stats to look for, most important first.</summary>
    public Dictionary<string, List<string>> Gear { get; set; } = new();
    public string Notes { get; set; } = "";
}

public sealed class MakerSkill
{
    public string Gem { get; set; } = "";
    public List<string> Supports { get; set; } = new();
    public int Stage { get; set; }
    public bool Main { get; set; }
}

public sealed class MakerTarget
{
    public int Node { get; set; }
    public int Stage { get; set; }
}

/// <summary>
/// The build maker: from a class, an ascendancy, the skills you want and the passives you aim for, it plans the whole
/// passive tree (the shortest way from your class's start to each passive you chose, in your order), splits it into
/// leveling, mapping and endgame, and writes it as a Path of Building build. That build then goes through the same
/// guide as an imported one: the game's own Build Planner, the stages and the small guide over the game.
/// The tree (names, what each passive does, connections) comes from Path of Building Community's copy of the game's
/// passive tree (MIT); skills come from the game's own gem list. Nothing is invented: Vanta only finds paths.
/// </summary>
public static class BuildMaker
{
    public static readonly (string Title, int From, int To)[] Stages = { ("Leveling", 1, 35), ("Mapping", 36, 65), ("Endgame", 66, 100) };

    /// <summary>The slots, as Path of Building names them, and stats people look for on each (a starting list).</summary>
    public static readonly (string Slot, string[] Ideas)[] Slots =
    {
        ("Weapon 1", new[] { "+ level of skills", "Physical damage", "Elemental damage", "Spell damage", "Attack speed", "Cast speed", "Critical hit chance", "Critical damage bonus" }),
        ("Weapon 2", new[] { "Energy shield", "Armour", "Evasion", "Block chance", "+ level of skills", "Spirit", "Resistances" }),
        ("Helmet", new[] { "Life", "Energy shield", "Armour", "Evasion", "Resistances", "Mana", "Accuracy", "Spirit" }),
        ("Body Armour", new[] { "Life", "Energy shield", "Armour", "Evasion", "Resistances", "Spirit", "Strength", "Intelligence" }),
        ("Gloves", new[] { "Life", "Attack speed", "Added damage", "Resistances", "Accuracy", "Energy shield", "Armour", "Evasion" }),
        ("Boots", new[] { "Movement speed", "Life", "Resistances", "Energy shield", "Armour", "Evasion", "Dexterity" }),
        ("Amulet", new[] { "+ level of skills", "Spirit", "Life", "Mana", "Resistances", "Critical damage bonus", "Attributes" }),
        ("Ring 1", new[] { "Resistances", "Life", "Mana", "Added damage", "Attack speed", "Cast speed", "Attributes" }),
        ("Ring 2", new[] { "Resistances", "Life", "Mana", "Added damage", "Attack speed", "Cast speed", "Attributes" }),
        ("Belt", new[] { "Life", "Resistances", "Armour", "Strength", "Flask charges", "Charm slots" }),
    };

    // ───────── The tree ─────────

    sealed class Tree
    {
        public readonly Dictionary<int, TreeNode> Nodes = new();
        public readonly Dictionary<int, List<int>> Links = new();
        public readonly List<(string Class, List<(string Name, string Key)> Ascendancies)> Classes = new();
        public string Source = "";
    }

    static Tree _tree;
    static Tree T => _tree ??= Load();

    static Tree Load()
    {
        var t = new Tree();
        try
        {
            using var s = typeof(BuildMaker).Assembly.GetManifestResourceStream("poe2tree.json.gz");
            if (s == null) return t;
            using var z = new GZipStream(s, CompressionMode.Decompress);
            var root = JsonNode.Parse(z)!;
            t.Source = (string)root["source"] ?? "";
            foreach (var (k, v) in root["nodes"]!.AsObject())
            {
                if (!int.TryParse(k, out var id)) continue;
                var a = v!.AsArray();
                int flags = (int)a[2]!;
                var starts = a[5] is JsonArray sa ? sa.Select(x => (string)x!).ToList() : new List<string>();
                t.Nodes[id] = new TreeNode(id, (string)a[0]!, (string)a[1]!, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (string)a[4]!, starts);
                foreach (var c in a[3]!.AsArray())
                {
                    int to = (int)c!;
                    Link(t, id, to); Link(t, to, id);
                }
            }
            foreach (var c in root["classes"]!.AsArray())
            {
                var asc = c!["ascendancies"]!.AsArray().Select(x => ((string)x![0]!, (string)x[1]!)).ToList();
                t.Classes.Add(((string)c["name"]!, asc));
            }
        }
        catch { }
        return t;
    }

    static void Link(Tree t, int a, int b)
    {
        if (!t.Links.TryGetValue(a, out var l)) t.Links[a] = l = new List<int>();
        if (!l.Contains(b)) l.Add(b);
    }

    public static string Source => T.Source;

    /// <summary>Path of Exile 2's classes (the ones the tree has a start for), with their ascendancies.</summary>
    public static List<(string Class, List<string> Ascendancies)> Classes()
    {
        // Only what's in the game: the tree also has classes and ascendancies that aren't out yet.
        var released = BuildGuide.AscendancyNames();
        return T.Classes.Where(c => Start(c.Class) != null)
            .Select(c => (c.Class, c.Ascendancies.Select(a => a.Name).Where(released.Contains).ToList()))
            .Where(c => c.Item2.Count > 0).ToList();
    }

    public static TreeNode Node(int id) => T.Nodes.TryGetValue(id, out var n) ? n : null;

    static int? Start(string cls) => T.Nodes.Values.FirstOrDefault(n => n.ClassStarts.Contains(cls, StringComparer.OrdinalIgnoreCase))?.Id;

    /// <summary>Passives you can aim for on the main tree: keystones, notables and jewel sockets matching the search (name or what it does).</summary>
    public static List<TreeNode> FindPassives(string search, int max = 14)
    {
        var q = (search ?? "").Trim();
        var all = T.Nodes.Values.Where(n => n.Ascendancy.Length == 0 && (n.Notable || n.Keystone || n.Jewel) && n.Name.Length > 0);
        if (q.Length > 0)
            all = all.Where(n => n.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || n.Stats.Contains(q, StringComparison.OrdinalIgnoreCase));
        return all.OrderByDescending(n => q.Length > 0 && n.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(n => n.Keystone).ThenBy(n => n.Name).Take(max).ToList();
    }

    /// <summary>An ascendancy's notables (what you spend ascendancy points on).</summary>
    public static List<TreeNode> AscendancyNotables(string ascendancy) =>
        T.Nodes.Values.Where(n => string.Equals(n.Ascendancy, ascendancy, StringComparison.OrdinalIgnoreCase) && n.Notable).OrderBy(n => n.Name).ToList();

    // ───────── Gems ─────────

    /// <summary>Gems from the game's gem list: kind "active", "support" or "spirit" (buffs that reserve spirit), matching the search.</summary>
    public static List<(string Id, string Name)> FindGems(string kind, string search, int max = 14)
    {
        var q = (search ?? "").Trim();
        return BuildGuide.AllGems()
            .Where(g => g.Type == kind && g.Id.Contains("/Gem/", StringComparison.Ordinal) && !g.Name.Contains('[') && !g.Id.Contains("Ascendancy", StringComparison.Ordinal) && !g.Id.Contains("Unused", StringComparison.OrdinalIgnoreCase))
            .Where(g => q.Length == 0 || g.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .GroupBy(g => g.Name).Select(g => g.First())
            .OrderByDescending(g => q.Length > 0 && g.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase)).ThenBy(g => g.Name)
            .Take(max).Select(g => (g.Id, g.Name)).ToList();
    }

    // ───────── Planning the tree ─────────

    /// <summary>One passive in the plan: the passive, the stage it's taken in, and why (the passive it leads to).</summary>
    public sealed record Step(TreeNode Node, int Stage, TreeNode For);

    /// <summary>
    /// The passive tree, in the order to take it: from the class's start, the shortest way to each passive you chose
    /// (from anything already taken), one after another in your order. Passives it can't reach are listed in
    /// <paramref name="unreachable"/>.
    /// </summary>
    public static List<Step> PlanTree(MakerPlan plan, out List<int> unreachable)
    {
        unreachable = new();
        var steps = new List<Step>();
        if (Start(plan.Class) is not int start) return steps;
        var taken = new HashSet<int> { start };
        foreach (var target in plan.Targets.OrderBy(t => t.Stage))
        {
            if (taken.Contains(target.Node)) continue;
            var path = Path(taken, target.Node, n => n.Ascendancy.Length == 0 && n.ClassStarts.Count == 0);
            if (path == null) { unreachable.Add(target.Node); continue; }
            var goal = Node(target.Node);
            foreach (var id in path) if (taken.Add(id)) steps.Add(new Step(Node(id), target.Stage, goal));
        }
        return steps;
    }

    /// <summary>The ascendancy passives in order: from the ascendancy's start, the way to each one you chose.</summary>
    public static List<Step> PlanAscendancy(MakerPlan plan)
    {
        var steps = new List<Step>();
        var startNode = T.Nodes.Values.FirstOrDefault(n => n.AscendancyStart && string.Equals(n.Ascendancy, plan.Ascendancy, StringComparison.OrdinalIgnoreCase));
        if (startNode == null) return steps;
        var taken = new HashSet<int> { startNode.Id };
        foreach (var id in plan.Ascendancies)
        {
            if (taken.Contains(id)) continue;
            var path = Path(taken, id, n => string.Equals(n.Ascendancy, plan.Ascendancy, StringComparison.OrdinalIgnoreCase));
            if (path == null) continue;
            foreach (var p in path) if (taken.Add(p)) steps.Add(new Step(Node(p), 0, Node(id)));
        }
        return steps;
    }

    /// <summary>
    /// The passives to take to reach a passive from a tree you already have (the class's start when it's empty): the
    /// shortest way on the main tree, ending with the passive itself. Null when it can't be reached.
    /// </summary>
    public static List<int> PathFrom(IEnumerable<int> taken, int target, string className)
    {
        var from = taken.Where(T.Nodes.ContainsKey).ToHashSet();
        if (Start(className) is int s) from.Add(s);
        if (from.Count == 0) return null;
        if (from.Contains(target)) return new List<int>();
        bool asc = Node(target)?.Ascendancy.Length > 0;
        var asc_ = Node(target)?.Ascendancy ?? "";
        // An ascendancy passive is reached from its ascendancy's own start.
        if (asc && T.Nodes.Values.FirstOrDefault(n => n.AscendancyStart && string.Equals(n.Ascendancy, asc_, StringComparison.OrdinalIgnoreCase)) is { } a) from.Add(a.Id);
        return Path(from, target, n => asc ? string.Equals(n.Ascendancy, asc_, StringComparison.OrdinalIgnoreCase) || n.AscendancyStart
                                         : n.Ascendancy.Length == 0 && n.ClassStarts.Count == 0);
    }

    /// <summary>The shortest way from anything taken to the target, through passives allowed (breadth-first). Null when there's none.</summary>
    static List<int> Path(HashSet<int> from, int to, Func<TreeNode, bool> allowed)
    {
        var prev = new Dictionary<int, int>();
        var q = new Queue<int>();
        foreach (var f in from) { prev[f] = -1; q.Enqueue(f); }
        while (q.Count > 0)
        {
            int x = q.Dequeue();
            if (x == to) break;
            if (!T.Links.TryGetValue(x, out var next)) continue;
            foreach (var y in next)
            {
                if (prev.ContainsKey(y) || !T.Nodes.TryGetValue(y, out var n)) continue;
                if (y != to && !allowed(n)) continue;
                if (y == to && n.Ascendancy.Length > 0 && !allowed(n)) continue;
                prev[y] = x; q.Enqueue(y);
            }
        }
        if (!prev.ContainsKey(to)) return null;
        var path = new List<int>();
        for (int c = to; c != -1 && !from.Contains(c); c = prev[c]) path.Add(c);
        path.Reverse();
        return path;
    }

    /// <summary>About the character level a number of passive points takes (a point a level, plus quest points along the campaign).</summary>
    public static int LevelFor(int points)
    {
        for (int level = 1; level <= 100; level++)
            if (level - 1 + Math.Min(24, level / 3) >= points) return level;
        return 100;
    }

    // ───────── Writing the build ─────────

    /// <summary>The plan as a Path of Building build (XML), for the same guide imported builds use.</summary>
    public static string ToXml(MakerPlan plan)
    {
        var tree = PlanTree(plan, out _);
        var asc = PlanAscendancy(plan);
        var root = new XElement("PathOfBuilding2");
        root.Add(new XElement("Build", new XAttribute("level", 90), new XAttribute("className", plan.Class), new XAttribute("ascendClassName", string.IsNullOrEmpty(plan.Ascendancy) ? "None" : plan.Ascendancy),
            new XAttribute("mainSocketGroup", 1), new XAttribute("vantaMaker", "1")));

        var skills = new XElement("Skills", new XAttribute("activeSkillSet", Stages.Length));
        var treeEl = new XElement("Tree", new XAttribute("activeSpec", Stages.Length));
        var items = new XElement("Items", new XAttribute("activeItemSet", Stages.Length));
        int itemId = 1;
        var gearIds = new List<(string Slot, int Id)>();
        foreach (var (slot, stats) in plan.Gear.Where(g => g.Value.Count > 0))
        {
            var text = new StringBuilder();
            text.AppendLine("Rarity: RARE");
            text.AppendLine(slot + " to look for");
            text.AppendLine("Implicits: 0");
            foreach (var st in stats) text.AppendLine(st);
            items.Add(new XElement("Item", new XAttribute("id", itemId), text.ToString()));
            gearIds.Add((slot, itemId++));
        }
        for (int s = 0; s < Stages.Length; s++)
        {
            var (title, from, to) = Stages[s];
            var name = $"{title}: level {from}-{to}";
            var set = new XElement("SkillSet", new XAttribute("id", s + 1), new XAttribute("title", name));
            // The main skill first, so the guide names it.
            foreach (var sk in plan.Skills.Where(x => x.Stage <= s).OrderByDescending(x => x.Main))
            {
                var el = new XElement("Skill", new XAttribute("enabled", "true"), new XAttribute("label", sk.Main ? "Main skill" : ""));
                el.Add(Gem(sk.Gem));
                foreach (var sup in sk.Supports) el.Add(Gem(sup));
                set.Add(el);
            }
            skills.Add(set);
            // Ascendancy points: 4 from the campaign's trials, 6 by early maps, all 8 in the endgame.
            var nodes = tree.Where(x => x.Stage <= s).Select(x => x.Node.Id).Concat(asc.Take(s == 0 ? 4 : s == 1 ? 6 : 8).Select(x => x.Node.Id));
            treeEl.Add(new XElement("Spec", new XAttribute("title", name), new XAttribute("nodes", string.Join(",", nodes))));
            var iset = new XElement("ItemSet", new XAttribute("id", s + 1), new XAttribute("title", name));
            foreach (var (slot, id) in gearIds) iset.Add(new XElement("Slot", new XAttribute("name", slot), new XAttribute("itemId", id)));
            items.Add(iset);
        }
        root.Add(treeEl, skills, items, new XElement("Notes", Notes(plan, tree, asc)));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    static XElement Gem(string id) => new("Gem", new XAttribute("nameSpec", BuildGuide.GemName(id)), new XAttribute("gemId", id), new XAttribute("level", 20), new XAttribute("enabled", "true"));

    /// <summary>The build's notes: what it is, the order of things, and your own notes.</summary>
    static string Notes(MakerPlan plan, List<Step> tree, List<Step> asc)
    {
        var sb = new StringBuilder();
        var main = plan.Skills.FirstOrDefault(s => s.Main);
        sb.AppendLine($"Made in Vanta's build maker: {(string.IsNullOrEmpty(plan.Ascendancy) ? plan.Class : plan.Ascendancy)}{(main != null ? " · " + BuildGuide.GemName(main.Gem) : "")}.");
        if (asc.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Ascendancy, in order (2 points per trial):");
            foreach (var s in asc.Where(x => x.Node.Notable)) sb.AppendLine("- " + s.Node.Name);
        }
        for (int s = 0; s < Stages.Length; s++)
        {
            var goals = plan.Targets.Where(t => t.Stage == s).Select(t => Node(t.Node)?.Name).Where(n => n != null).ToList();
            if (goals.Count == 0) continue;
            sb.AppendLine();
            sb.AppendLine($"{Stages[s].Title} passives to path to: {string.Join(", ", goals)}.");
        }
        if (!string.IsNullOrWhiteSpace(plan.Notes)) { sb.AppendLine(); sb.AppendLine(plan.Notes.Trim()); }
        return sb.ToString().Trim();
    }

    public static string Save(MakerPlan plan) => JsonSerializer.Serialize(plan);
    public static MakerPlan Read(string json) { try { return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<MakerPlan>(json); } catch { return null; } }
}
