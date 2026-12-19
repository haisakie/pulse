using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pulse.Core.Poe2;

/// <summary>One stage of a build ("Leveling", "Level 60", "Endgame"): its levels, passive tree, skills and gear.</summary>
public sealed class BuildStage
{
    public string Title { get; set; } = "";
    public int From { get; set; } = 1;
    public int To { get; set; } = 100;
    public PobSpec Tree { get; set; }
    public PobSkillSet Skills { get; set; }
    public PobItemSet Gear { get; set; }
}

/// <summary>A passive the build takes, with the game's names for it.</summary>
public sealed record Passive(int PobId, string Id, string Name, bool Notable, bool Keystone, bool Jewel, string Ascendancy);

/// <summary>
/// Turns a Path of Building build into a guide: its stages by level, the passives by name, and the .build file Path
/// of Exile 2's own Build Planner reads (Documents\My Games\Path of Exile 2\BuildPlanner), where the game highlights
/// the passive tree, the skills and the gear for your level. The id tables come from poe2-build-forge (MIT).
/// </summary>
public static class BuildGuide
{
    // ───────── Game data ─────────

    sealed class Data
    {
        public Dictionary<int, Passive> Passives = new();
        public Dictionary<string, string> Ascendancies = new();
        public Dictionary<string, (string Name, string Type)> Gems = new(StringComparer.OrdinalIgnoreCase);
    }

    static Data _data;
    static Data D => _data ??= LoadData();

    static Data LoadData()
    {
        var d = new Data();
        try
        {
            using var s = typeof(BuildGuide).Assembly.GetManifestResourceStream("poe2data.json.gz");
            if (s == null) return d;
            using var z = new GZipStream(s, CompressionMode.Decompress);
            var root = JsonNode.Parse(z)!;
            foreach (var (k, v) in root["passives"]!.AsObject())
            {
                var a = v!.AsArray();
                if (int.TryParse(k, out var pob))
                    d.Passives[pob] = new Passive(pob, (string)a[0]!, (string)a[1]!, (int)a[2]! == 1, (int)a[3]! == 1, (int)a[4]! == 1, (string)a[5]!);
            }
            foreach (var (k, v) in root["ascendancies"]!.AsObject()) d.Ascendancies[k] = (string)v!;
            foreach (var (k, v) in root["gems"]!.AsObject()) { var a = v!.AsArray(); d.Gems[k] = ((string)a[0]!, (string)a[1]!); }
        }
        catch { }
        return d;
    }

    /// <summary>A gem's name from its id ("Metadata/Items/Gems/SkillGemGlacialCascade" → "Glacial Cascade").</summary>
    public static string GemName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        if (D.Gems.TryGetValue(id, out var g) && g.Name.Length > 0) return g.Name;
        var tail = id[(id.LastIndexOf('/') + 1)..];
        tail = Regex.Replace(tail, @"^(SkillGem|SupportGem)", "");
        tail = Regex.Replace(tail, @"Two$", " II");
        return Regex.Replace(tail, @"(?<=[a-z])(?=[A-Z])", " ");
    }

    /// <summary>The ascendancies in the game's files (the ones that are out).</summary>
    public static HashSet<string> AscendancyNames() => new(D.Ascendancies.Values, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every gem in the game's gem list: its id, name and kind ("active", "support", "spirit").</summary>
    public static IEnumerable<(string Id, string Name, string Type)> AllGems() => D.Gems.Select(g => (g.Key, g.Value.Name, g.Value.Type));

    public static Passive PassiveOf(int pobId) => D.Passives.TryGetValue(pobId, out var p) ? p : null;

    /// <summary>The game's key for an ascendancy ("Sorceress1" for Stormweaver), or null.</summary>
    public static string AscendancyKey(string className, string ascendancy)
    {
        if (string.IsNullOrEmpty(ascendancy)) return null;
        foreach (var (k, v) in D.Ascendancies)
            if (k.StartsWith(className, StringComparison.OrdinalIgnoreCase) && string.Equals(v, ascendancy, StringComparison.OrdinalIgnoreCase)) return k;
        foreach (var (k, v) in D.Ascendancies)
            if (string.Equals(v, ascendancy, StringComparison.OrdinalIgnoreCase)) return k;
        return null;
    }

    // ───────── Stages ─────────

    /// <summary>
    /// The build's stages. Guides keep a tree, a skill set and a gear set per stage; they're matched up by position,
    /// and each stage's levels come from its title ("Level 1-30", "Act 3", "Endgame") or, when it doesn't say, are
    /// spread out in order.
    /// </summary>
    public static List<BuildStage> Stages(PobBuild b)
    {
        int n = Math.Max(1, Math.Max(b.Specs.Count, Math.Max(b.SkillSets.Count, b.ItemSets.Count)));
        T Pick<T>(List<T> list, int i) where T : class => list.Count == 0 ? null : list[list.Count == n ? i : (int)Math.Round((double)i * (list.Count - 1) / Math.Max(1, n - 1))];
        var stages = new List<BuildStage>();
        for (int i = 0; i < n; i++)
        {
            var st = new BuildStage { Tree = Pick(b.Specs, i), Skills = Pick(b.SkillSets, i), Gear = Pick(b.ItemSets, i) };
            st.Title = new[] { st.Tree?.Title, st.Skills?.Title, st.Gear?.Title }.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t) && t != "Default")?.Trim()
                ?? (n == 1 ? "Build" : i == n - 1 ? "Final" : $"Stage {i + 1}");
            stages.Add(st);
        }
        // Levels: from the titles where they say, the rest spread in between.
        var starts = stages.Select(s => LevelsIn(s.Title)).ToList();
        for (int i = 0; i < n; i++)
        {
            int from = starts[i]?.From ?? (i == 0 ? 1 : (int)Math.Round(1 + 89.0 * i / n));
            stages[i].From = Math.Max(i == 0 ? 1 : stages[i - 1].From + 1, from);
        }
        stages[0].From = 1;
        for (int i = 0; i < n; i++) stages[i].To = i == n - 1 ? 100 : Math.Max(stages[i].From, stages[i + 1].From - 1);
        return stages;
    }

    /// <summary>"Level 1-30" → 1..30, "lvl 45" → 45.., "Act 3" → 28.., "Endgame" / "Maps" → 65.., "Leveling" → 1..</summary>
    internal static (int From, int? To)? LevelsIn(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var t = title.ToLowerInvariant();
        var m = Regex.Match(t, @"(\d{1,3})\s*(?:-|–|to)\s*(\d{1,3})");
        if (m.Success) return (Math.Clamp(int.Parse(m.Groups[1].Value), 1, 100), Math.Clamp(int.Parse(m.Groups[2].Value), 1, 100));
        m = Regex.Match(t, @"(?:level|lvl|lv)\.?\s*(\d{1,3})");
        if (m.Success) return (Math.Clamp(int.Parse(m.Groups[1].Value), 1, 100), null);
        m = Regex.Match(t, @"\bact\s*(\d)");
        if (m.Success) return (new[] { 1, 1, 16, 28, 40, 52, 58 }[Math.Clamp(int.Parse(m.Groups[1].Value), 1, 6)], null);
        if (Regex.IsMatch(t, @"interlude")) return (55, null);
        // "Early / mid / late" inside the campaign or the endgame (guides name stages like "Late Campaign", "Early Atlas").
        int Phase(int start, int early, int mid, int late) =>
            Regex.IsMatch(t, @"\bstart") ? start : Regex.IsMatch(t, @"\bearly") ? early : Regex.IsMatch(t, @"\blate|\bfinal|\bend\b") ? late
            : Regex.IsMatch(t, @"\bmid|progress") ? mid : start;
        if (Regex.IsMatch(t, @"end ?game|maps?\b|mapping|atlas|t1[5-7]|pinnacle|uber")) return (Phase(65, 65, 75, 85), null);
        if (Regex.IsMatch(t, @"level(l)?ing|campaign|acts?\b")) return (Phase(1, 8, 25, 45), null);
        if (Regex.IsMatch(t, @"\bstart|\bearly")) return (1, null);
        if (Regex.IsMatch(t, @"\bfinal|\blate")) return (75, null);
        return null;
    }

    /// <summary>The stage for a character level.</summary>
    public static BuildStage StageFor(List<BuildStage> stages, int level) =>
        stages.LastOrDefault(s => s.From <= Math.Max(1, level)) ?? stages.FirstOrDefault();

    /// <summary>The stage's passives by name: keystones, then notables, then the rest; unknown ids are left out.</summary>
    public static List<Passive> PassivesOf(PobSpec spec) =>
        spec == null ? new() : spec.Nodes.Select(PassiveOf).Where(p => p != null).OrderByDescending(p => p.Keystone).ThenByDescending(p => p.Notable).ToList();

    /// <summary>Passives new in this stage (not in the one before).</summary>
    public static List<Passive> NewIn(List<BuildStage> stages, int index)
    {
        var now = PassivesOf(stages[index].Tree);
        if (index == 0 || stages[index - 1].Tree == null) return now;
        var before = stages[index - 1].Tree.Nodes.ToHashSet();
        return now.Where(p => !before.Contains(p.PobId)).ToList();
    }

    // ───────── The game's .build file ─────────

    public sealed record Export(string FileName, string Json, int Passives, int Unmapped);

    /// <summary>
    /// The .build file for the game's Build Planner. Every passive of the final tree comes in at the level of the
    /// first stage that takes it; skills and gear show for their stage's levels. Checked against files the game
    /// accepted (Mobalytics' and Maxroll's).
    /// </summary>
    public static Export ToBuildFile(PobBuild b, string name, string link = null, List<BuildStage> stages = null)
    {
        // The stages as shown (with your changes, like a stage starting at another level), else read from the build.
        stages ??= Stages(b);
        var o = new JsonObject { ["name"] = name };
        var asc = AscendancyKey(b.Class, b.Ascendancy);
        if (asc != null) o["ascendancy"] = asc;
        if (!string.IsNullOrEmpty(link)) o["link"] = link;
        o["author"] = "Vanta";
        var notes = b.Notes.Length > 3500 ? b.Notes[..3500] + "…" : b.Notes;
        o["description"] = (notes.Length > 0 ? notes + "\n\n" : "") + "<grey>{Imported with Vanta. Stages: " + string.Join(", ", stages.Select(s => $"{s.Title} ({s.From}–{s.To})")) + "}";

        // Passives: the last tree has them all; each comes in at the first stage that has it.
        var final = stages.LastOrDefault(s => s.Tree != null)?.Tree;
        var passives = new JsonArray();
        int unmapped = 0;
        if (final != null)
        {
            var ws = new Dictionary<int, int>();
            foreach (var id in final.WeaponSet1) ws[id] = 1;
            foreach (var id in final.WeaponSet2) ws[id] = 2;
            foreach (var node in final.Nodes)
            {
                var p = PassiveOf(node);
                if (p == null) { unmapped++; continue; }
                var first = stages.FirstOrDefault(s => s.Tree != null && s.Tree.Nodes.Contains(node)) ?? stages[^1];
                bool set = ws.TryGetValue(node, out var w);
                if (first.From <= 1 && !set) { passives.Add((JsonNode)p.Id); continue; }
                var po = new JsonObject { ["id"] = p.Id };
                if (first.From > 1) po["level_interval"] = new JsonArray(first.From, 100);
                if (set) po["weapon_set"] = w;
                passives.Add(po);
            }
        }
        if (passives.Count > 0) o["passives"] = passives;

        // Skills: each stage's, for its levels; a setup kept across stages shows once, over all of them.
        var skills = new List<(string Key, JsonObject Node, int From, int To)>();
        foreach (var st in stages)
        {
            foreach (var sk in st.Skills?.Skills ?? new())
            {
                var main = sk.Main;
                if (!sk.Enabled || main == null) continue;
                var sup = sk.Supports.Where(g => g.Support).Select(g => g.Id).Distinct().ToList();
                var key = main.Id + "|" + string.Join(",", sup);
                var had = skills.FindIndex(x => x.Key == key && x.To >= st.From - 1);
                if (had >= 0) { var x = skills[had]; skills[had] = (x.Key, x.Node, x.From, st.To); continue; }
                var so = new JsonObject { ["id"] = main.Id };
                if (sup.Count > 0) so["support_skills"] = new JsonArray(sup.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["level_interval"] = new JsonArray(1, 100) }).ToArray());
                skills.Add((key, so, st.From, st.To));
            }
        }
        if (skills.Count > 0)
            o["skills"] = new JsonArray(skills.Select(x => { x.Node["level_interval"] = new JsonArray(x.From, x.To); return (JsonNode)x.Node; }).ToArray());

        // Gear: each stage's, for its levels.
        var gear = new List<(string Key, JsonObject Node, int From, int To)>();
        foreach (var st in stages)
            foreach (var (slot, itemId) in st.Gear?.Slots ?? new())
            {
                var inv = SlotId(slot);
                if (inv == null || !b.Items.TryGetValue(itemId, out var item)) continue;
                var key = inv + "|" + item.Name + "|" + item.Base;
                var had = gear.FindIndex(x => x.Key == key && x.To >= st.From - 1);
                if (had >= 0) { var x = gear[had]; gear[had] = (x.Key, x.Node, x.From, st.To); continue; }
                var io = new JsonObject { ["inventory_id"] = inv, ["slot_x"] = 0, ["slot_y"] = 0 };
                if (item.Unique && item.Name.Length > 0) io["unique_name"] = item.Name;
                else
                {
                    var head = item.Base.Length > 0 ? item.Base : item.Name;
                    var mods = item.Mods.Take(6).Select((m, i) => $"{i + 1}. {m}");
                    io["additional_text"] = string.Join("\n", new[] { head }.Concat(mods));
                }
                gear.Add((key, io, st.From, st.To));
            }
        if (gear.Count > 0)
            o["inventory_slots"] = new JsonArray(gear.Select(x => { x.Node["level_interval"] = new JsonArray(x.From, x.To); return (JsonNode)x.Node; }).ToArray());

        string json;
        using (var ms = new MemoryStream())
        {
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) o.WriteTo(w);
            json = System.Text.Encoding.UTF8.GetString(ms.ToArray()) + "\n";
        }
        return new Export(SafeFileName(name) + ".build", json, passives.Count, unmapped);
    }

    /// <summary>Path of Building's slot names to the game's ("Body Armour" → "BodyArmour1"); null for slots the game doesn't plan.</summary>
    internal static string SlotId(string slot) => slot switch
    {
        "Weapon 1" => "Weapon1",
        "Weapon 2" or "Weapon 1 Swap" or "Weapon 2 Swap" => "Weapon2",
        "Body Armour" => "BodyArmour1",
        "Helmet" => "Helm1",
        "Gloves" => "Gloves1",
        "Boots" => "Boots1",
        "Belt" => "Belt1",
        "Amulet" => "Amulet1",
        "Ring 1" => "Ring1",
        "Ring 2" => "Ring2",
        "Charm 1" or "Charm 2" or "Charm 3" => "Charm1",
        "Flask 1" or "Flask 2" => "Flask1",
        _ => null,
    };

    static string SafeFileName(string name)
    {
        var s = Regex.Replace(name, @"[<>:""/\\|?*\x00-\x1F]", "").Trim();
        s = Regex.Replace(s, @"\s+", " ");
        return s.Length == 0 ? "Vanta build" : s.Length > 60 ? s[..60].Trim() : s;
    }

    /// <summary>The game's Build Planner folder (Documents\My Games\Path of Exile 2\BuildPlanner).</summary>
    public static string PlannerFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "BuildPlanner");

    /// <summary>Writes the .build into the game's Build Planner folder; returns its path.</summary>
    public static string SendToGame(Export e)
    {
        Directory.CreateDirectory(PlannerFolder);
        var path = Path.Combine(PlannerFolder, e.FileName);
        File.WriteAllText(path, e.Json);
        return path;
    }
}
