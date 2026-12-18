using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulse.Core.Poe2;

/// <summary>
/// PoE Vault's build planner (poe-vault.com/poe2/tools/build-planner?hash=...): the link holds the whole build as
/// Brotli-compressed JSON. Each of its stages ("End of Act 1" ... "Start of Atlas") has a passive tree (the same node
/// numbers Path of Building uses, with the weapon set), skills as the game's gem ids, and gear with its stats.
/// Read into the same build Vanta reads from Path of Building codes.
/// </summary>
public static class VaultBuild
{
    public static PobBuild Read(string hash)
    {
        var s = Uri.UnescapeDataString(hash.Trim()).Replace(' ', '+').Replace('-', '+').Replace('_', '/');
        s += new string('=', (4 - s.Length % 4) % 4);
        using var input = new MemoryStream(Convert.FromBase64String(s));
        using var br = new BrotliStream(input, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(br);
        return FromJson(doc.RootElement);
    }

    static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static string Words(string slug) => string.Join(" ", slug.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    static readonly Dictionary<string, string> Slots = new()
    {
        ["helmet"] = "Helmet", ["body"] = "Body Armour", ["gloves"] = "Gloves", ["boots"] = "Boots", ["amulet"] = "Amulet",
        ["ring1"] = "Ring 1", ["ring2"] = "Ring 2", ["belt"] = "Belt", ["flask_life"] = "Flask 1", ["flask_mana"] = "Flask 2",
        ["charm1"] = "Charm 1", ["charm2"] = "Charm 2", ["charm3"] = "Charm 3",
    };

    internal static PobBuild FromJson(JsonElement root)
    {
        var b = new PobBuild { Class = Words(Str(root, "cls")), Ascendancy = Words(Str(root, "asc")) };
        // "martial-artist" → "Martial Artist"; names like "Acolyte of Chayula" keep their small words.
        b.Ascendancy = Regex.Replace(b.Ascendancy, @"\b(Of|The)\b", m => m.Value.ToLowerInvariant());
        var notes = new StringBuilder();
        if (Str(root, "yt") is { Length: > 0 } yt) notes.Append("Video guide: ").Append(yt);
        b.Notes = notes.ToString();

        int itemId = 0;
        JsonElement lastWeapons = default;
        if (!root.TryGetProperty("vs", out var stages) || stages.ValueKind != JsonValueKind.Array) throw new FormatException("No build in that link");
        foreach (var st in stages.EnumerateArray())
        {
            var title = Str(st, "n");

            // Passive tree: the stage's chosen tree; each node with its weapon set (0 both, 1, 2).
            var spec = new PobSpec { Title = title };
            if (st.TryGetProperty("t", out var t) && t.TryGetProperty("ts", out var trees) && trees.GetArrayLength() > 0)
            {
                int pick = t.TryGetProperty("i", out var i) && i.ValueKind == JsonValueKind.Number ? Math.Clamp(i.GetInt32(), 0, trees.GetArrayLength() - 1) : 0;
                if (trees[pick].TryGetProperty("an", out var an))
                    foreach (var n in an.EnumerateArray())
                    {
                        int id = n.ValueKind == JsonValueKind.Array ? n[0].GetInt32() : n.GetInt32();
                        int set = n.ValueKind == JsonValueKind.Array && n.GetArrayLength() > 1 ? n[1].GetInt32() : 0;
                        spec.Nodes.Add(id);
                        if (set == 1) spec.WeaponSet1.Add(id);
                        if (set == 2) spec.WeaponSet2.Add(id);
                    }
            }
            b.Specs.Add(spec);

            // Skills: each group is a skill then its supports, as the game's gem ids.
            var skills = new PobSkillSet { Title = title };
            if (st.TryGetProperty("s", out var sets) && sets.ValueKind == JsonValueKind.Array && sets.GetArrayLength() > 0 && sets[0].TryGetProperty("slots", out var groups))
                foreach (var g in groups.EnumerateArray())
                {
                    var skill = new PobSkill();
                    foreach (var gem in g.EnumerateArray())
                        if (gem.ValueKind == JsonValueKind.String && gem.GetString() is { Length: > 0 } gid)
                            skill.Gems.Add(new PobGem { Id = gid, Name = BuildGuide.GemName(gid) });
                    if (skill.Gems.Count > 0) skills.Skills.Add(skill);
                }
            b.SkillSets.Add(skills);

            // Gear: armour and jewellery per stage; weapons are given once and kept until they change.
            var gear = new PobItemSet { Title = title };
            if (st.TryGetProperty("g", out var g2))
            {
                if (g2.TryGetProperty("s", out var slots))
                    foreach (var p in slots.EnumerateObject())
                        if (Slots.TryGetValue(p.Name, out var slot) && Item(p.Value, ++itemId) is { } it) { b.Items[it.Id] = it; gear.Slots.Add((slot, it.Id)); }
                if (g2.TryGetProperty("ws", out var ws)) lastWeapons = ws.Clone();
            }
            if (lastWeapons.ValueKind == JsonValueKind.Object)
                foreach (var set in lastWeapons.EnumerateObject())
                    foreach (var w in set.Value.EnumerateObject())
                    {
                        var slot = (set.Name, w.Name) switch
                        {
                            ("set1", "weapon1") => "Weapon 1", ("set1", "weapon2") => "Weapon 2",
                            ("set2", "weapon1") => "Weapon 1 Swap", ("set2", "weapon2") => "Weapon 2 Swap", _ => null,
                        };
                        if (slot != null && Item(w.Value, ++itemId) is { } it) { b.Items[it.Id] = it; gear.Slots.Add((slot, it.Id)); }
                    }
            b.ItemSets.Add(gear);
        }
        b.MainSocketGroup = 1;
        b.ActiveSkillSet = b.SkillSets.Count;
        return b;
    }

    /// <summary>One item: rarity, name, base, and its stats with the guide's numbers ("+85 to maximum Life").</summary>
    static PobItem Item(JsonElement e, int id)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var item = new PobItem { Id = id, Rarity = Str(e, "r").ToUpperInvariant(), Base = Str(e, "b") };
        item.Name = Str(e, "n") is { Length: > 0 } n ? n : item.Base;
        if (item.Name.Length == 0 && item.Base.Length == 0) return null;
        if (item.Rarity == "UNIQUE" && item.Name.Length == 0) item.Name = item.Base;
        if (e.TryGetProperty("m", out var m) && m.ValueKind == JsonValueKind.Object)
            foreach (var kind in new[] { "explicit", "implicit" })
                if (m.TryGetProperty(kind, out var mods) && mods.ValueKind == JsonValueKind.Array)
                    foreach (var mod in mods.EnumerateArray())
                        if (Mod(mod) is { Length: > 0 } text) item.Mods.Add(text);
        return item;
    }

    static string Mod(JsonElement mod)
    {
        if (mod.ValueKind == JsonValueKind.String) return mod.GetString();
        var k = Str(mod, "k");
        if (k.Length == 0) return "";
        var rolled = mod.TryGetProperty("ro", out var ro) && ro.ValueKind == JsonValueKind.Array ? ro.EnumerateArray().ToList() : new();
        var ranges = mod.TryGetProperty("rg", out var rg) && rg.ValueKind == JsonValueKind.Array ? rg.EnumerateArray().ToList() : new();
        int i = 0;
        return Regex.Replace(k, "#", _ =>
        {
            int at = i++;
            if (at < rolled.Count && rolled[at].ValueKind == JsonValueKind.Number) return rolled[at].GetRawText();
            if (at < ranges.Count && ranges[at].ValueKind == JsonValueKind.Array && ranges[at].GetArrayLength() == 2)
            {
                var lo = ranges[at][0].GetRawText(); var hi = ranges[at][1].GetRawText();
                return lo == hi ? lo : $"({lo}–{hi})";
            }
            return "#";
        });
    }
}
