using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pulse.Core.Poe2;

/// <summary>One gem in a skill: the skill itself or one of its supports.</summary>
public sealed class PobGem
{
    public string Name { get; set; } = "";
    /// <summary>The game's own id, like "Metadata/Items/Gems/SkillGemSpark".</summary>
    public string Id { get; set; } = "";
    public int Level { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public bool Support => Id.Contains("/SupportGem", StringComparison.OrdinalIgnoreCase) || Name.EndsWith(" Support", StringComparison.Ordinal);
}

/// <summary>A skill and the supports linked to it.</summary>
public sealed class PobSkill
{
    public string Label { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<PobGem> Gems { get; set; } = new();
    public PobGem Main => Gems.FirstOrDefault(g => g.Enabled && !g.Support && g.Id.Length > 0) ?? Gems.FirstOrDefault(g => g.Enabled && g.Id.Length > 0);
    public IEnumerable<PobGem> Supports => Gems.Where(g => g.Enabled && g != Main && g.Id.Length > 0);
}

public sealed class PobSkillSet
{
    public string Title { get; set; } = "";
    public List<PobSkill> Skills { get; set; } = new();
}

/// <summary>A passive tree: the build's tree at one stage (guides keep one per stage, like "Level 30" and "Endgame").</summary>
public sealed class PobSpec
{
    public string Title { get; set; } = "";
    public List<int> Nodes { get; set; } = new();
    public List<int> WeaponSet1 { get; set; } = new();
    public List<int> WeaponSet2 { get; set; } = new();
}

public sealed class PobItem
{
    public int Id { get; set; }
    /// <summary>NORMAL, MAGIC, RARE or UNIQUE.</summary>
    public string Rarity { get; set; } = "";
    public string Name { get; set; } = "";
    public string Base { get; set; } = "";
    public List<string> Mods { get; set; } = new();
    public bool Unique => Rarity == "UNIQUE";
}

public sealed class PobItemSet
{
    public string Title { get; set; } = "";
    /// <summary>Slot name ("Helmet", "Weapon 1") to the item in it.</summary>
    public List<(string Slot, int ItemId)> Slots { get; set; } = new();
}

/// <summary>
/// A Path of Building (PoE2) build, read from its share code: class and ascendancy, the passive tree at each stage,
/// the skills and supports, the gear and the guide writer's notes. Everything is read here; nothing is sent anywhere
/// except to fetch a link the player pasted.
/// </summary>
public sealed class PobBuild
{
    public string Class { get; set; } = "";
    public string Ascendancy { get; set; } = "";
    public int Level { get; set; }
    public List<PobSpec> Specs { get; set; } = new();
    public List<PobSkillSet> SkillSets { get; set; } = new();
    public int ActiveSkillSet { get; set; } = 1;
    public int MainSocketGroup { get; set; } = 1;
    public List<PobItemSet> ItemSets { get; set; } = new();
    public int ActiveItemSet { get; set; } = 1;
    public Dictionary<int, PobItem> Items { get; set; } = new();
    public string Notes { get; set; } = "";

    /// <summary>The build's main skill, as its guide set it ("Comet").</summary>
    public string MainSkill
    {
        get
        {
            var set = SkillSets.Count == 0 ? null : SkillSets[Math.Clamp(ActiveSkillSet - 1, 0, SkillSets.Count - 1)];
            var skills = set?.Skills.Where(s => s.Enabled && s.Main != null).ToList() ?? new();
            if (skills.Count == 0) return "";
            var main = MainSocketGroup >= 1 && MainSocketGroup <= (set!.Skills.Count) ? set.Skills[MainSocketGroup - 1] : null;
            // A "Cast on Critical" setup names the spell it casts.
            var gem = main?.Main ?? skills[0].Main;
            if (main != null && gem != null && gem.Name.StartsWith("Cast on", StringComparison.OrdinalIgnoreCase))
                gem = main.Gems.FirstOrDefault(g => g.Enabled && g != gem && !g.Support) ?? gem;
            return gem?.Name ?? "";
        }
    }

    /// <summary>"Stormweaver" or the class when no ascendancy is picked.</summary>
    public string Title => string.IsNullOrEmpty(Ascendancy) || Ascendancy == "None" ? Class : Ascendancy;

    // ───────── Reading a code ─────────

    /// <summary>A share code (URL-safe base64 of zlib-compressed XML) to the XML.</summary>
    public static string Decode(string code)
    {
        var s = Regex.Replace(code.Trim(), @"\s+", "").Replace('-', '+').Replace('_', '/');
        s += new string('=', (4 - s.Length % 4) % 4);
        var bytes = Convert.FromBase64String(s);
        using var input = new MemoryStream(bytes);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var r = new StreamReader(z, Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>Reads a code or the XML itself (or a PoE Vault planner build, kept as "vault:" and its data).</summary>
    public static PobBuild FromCode(string code)
    {
        var t = code.Trim();
        if (t.StartsWith(VaultPrefix, StringComparison.Ordinal)) return VaultBuild.Read(t[VaultPrefix.Length..]);
        return Parse(t.StartsWith("<", StringComparison.Ordinal) ? t : Decode(t));
    }

    public static PobBuild Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new FormatException("Empty build");
        if (!root.Name.LocalName.StartsWith("PathOfBuilding", StringComparison.Ordinal)) throw new FormatException("Not a Path of Building build");
        var b = new PobBuild();
        var build = root.Element("Build");
        b.Class = (string)build?.Attribute("className") ?? "";
        b.Ascendancy = (string)build?.Attribute("ascendClassName") ?? "";
        if (b.Ascendancy == "None") b.Ascendancy = "";
        b.Level = Int((string)build?.Attribute("level"));
        b.MainSocketGroup = Math.Max(1, Int((string)build?.Attribute("mainSocketGroup"), 1));

        foreach (var spec in root.Element("Tree")?.Elements("Spec") ?? Enumerable.Empty<XElement>())
            b.Specs.Add(new PobSpec
            {
                Title = (string)spec.Attribute("title") ?? "",
                Nodes = Ids((string)spec.Attribute("nodes")),
                WeaponSet1 = Ids((string)spec.Element("WeaponSet1")?.Attribute("nodes")),
                WeaponSet2 = Ids((string)spec.Element("WeaponSet2")?.Attribute("nodes")),
            });

        var skills = root.Element("Skills");
        b.ActiveSkillSet = Math.Max(1, Int((string)skills?.Attribute("activeSkillSet"), 1));
        var sets = skills?.Elements("SkillSet").ToList() ?? new();
        // Older codes keep the skills straight under <Skills>.
        if (sets.Count == 0 && skills != null) sets.Add(skills);
        foreach (var set in sets)
        {
            var ps = new PobSkillSet { Title = (string)set.Attribute("title") ?? "" };
            foreach (var sk in set.Elements("Skill"))
            {
                var skill = new PobSkill { Label = (string)sk.Attribute("label") ?? "", Enabled = Bool((string)sk.Attribute("enabled"), true) };
                foreach (var g in sk.Elements("Gem"))
                    skill.Gems.Add(new PobGem
                    {
                        Name = (string)g.Attribute("nameSpec") ?? "",
                        Id = (string)g.Attribute("gemId") ?? "",
                        Level = Int((string)g.Attribute("level"), 1),
                        Enabled = Bool((string)g.Attribute("enabled"), true),
                    });
                if (skill.Gems.Count > 0) ps.Skills.Add(skill);
            }
            b.SkillSets.Add(ps);
        }

        var items = root.Element("Items");
        b.ActiveItemSet = Math.Max(1, Int((string)items?.Attribute("activeItemSet"), 1));
        foreach (var it in items?.Elements("Item") ?? Enumerable.Empty<XElement>())
        {
            var item = ParseItem(it.Value);
            item.Id = Int((string)it.Attribute("id"));
            if (item.Id > 0) b.Items[item.Id] = item;
        }
        foreach (var set in items?.Elements("ItemSet") ?? Enumerable.Empty<XElement>())
        {
            var s = new PobItemSet { Title = (string)set.Attribute("title") ?? "" };
            foreach (var slot in set.Elements("Slot"))
            {
                int id = Int((string)slot.Attribute("itemId"));
                if (id > 0) s.Slots.Add(((string)slot.Attribute("name") ?? "", id));
            }
            b.ItemSets.Add(s);
        }
        // Builds without item sets keep their gear in <Slot>s straight under <Items>.
        if (b.ItemSets.Count == 0 && items != null)
        {
            var s = new PobItemSet();
            foreach (var slot in items.Elements("Slot"))
            {
                int id = Int((string)slot.Attribute("itemId"));
                if (id > 0) s.Slots.Add(((string)slot.Attribute("name") ?? "", id));
            }
            if (s.Slots.Count > 0) b.ItemSets.Add(s);
        }
        b.Notes = CleanNotes(root.Element("Notes")?.Value ?? "");
        return b;
    }

    /// <summary>An item's text: "Rarity: RARE", its name, its base, then its stats.</summary>
    internal static PobItem ParseItem(string text)
    {
        var item = new PobItem();
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        int i = lines.FindIndex(l => l.StartsWith("Rarity:", StringComparison.Ordinal));
        if (i < 0) return item;
        item.Rarity = lines[i]["Rarity:".Length..].Trim().ToUpperInvariant();
        if (i + 1 < lines.Count) item.Name = lines[i + 1];
        if ((item.Rarity is "RARE" or "UNIQUE") && i + 2 < lines.Count && LooksLikeBase(lines[i + 2])) item.Base = lines[i + 2];
        // Stats: what's after the last metadata line ("Implicits: 1", "Item Level: 80", "LevelReq: 50" ...).
        int start = lines.FindLastIndex(l => l.StartsWith("Implicits:", StringComparison.Ordinal));
        if (start < 0) start = i + (item.Base.Length > 0 ? 2 : 1);
        for (int k = start + 1; k < lines.Count; k++)
        {
            var l = Regex.Replace(lines[k], @"\{[^}]*\}", "").Trim(); // {crafted}, {range:0.5} ...
            if (l.Length == 0 || l.StartsWith("---", StringComparison.Ordinal) || Regex.IsMatch(l, @"^[A-Za-z ]+:\s") || l.Contains("Unique ID", StringComparison.Ordinal)) continue;
            item.Mods.Add(l);
        }
        return item;
    }

    static bool LooksLikeBase(string line) => !line.StartsWith("-", StringComparison.Ordinal) && !line.Contains(": ", StringComparison.Ordinal);

    /// <summary>PoB colour codes (^7, ^xFFAA00) and odd spacing out of the notes.</summary>
    internal static string CleanNotes(string notes)
    {
        var s = Regex.Replace(notes, @"\^x[0-9A-Fa-f]{6}|\^\d", "");
        s = Regex.Replace(s.Replace("\r", ""), @"[ \t]+\n", "\n");
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }

    static List<int> Ids(string csv) =>
        string.IsNullOrWhiteSpace(csv) ? new() : csv.Split(',').Select(p => int.TryParse(p.Trim(), out var n) ? n : -1).Where(n => n >= 0).ToList();
    static int Int(string s, int fallback = 0) => int.TryParse(s, out var n) ? n : fallback;
    static bool Bool(string s, bool fallback) => s == null ? fallback : s == "true";

    // ───────── Links ─────────

    /// <summary>
    /// Reads what the player pasted: a code, or a link to one on pobb.in, poe.ninja, poe2db or Maxroll (fetched as the
    /// site's raw code). Returns the code.
    /// </summary>
    public static async Task<string> CodeFrom(string pasted, CancellationToken ct = default)
    {
        var t = pasted.Trim();
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return t;
        // PoE Vault's planner keeps the whole build in the link (?hash=...): read straight from it, nothing is fetched.
        if (u.Host.ToLowerInvariant().EndsWith("poe-vault.com", StringComparison.Ordinal))
        {
            var hash = System.Web.HttpUtility.ParseQueryString(u.Query)["hash"];
            if (string.IsNullOrEmpty(hash)) throw new InvalidOperationException("Open the build in PoE Vault's planner and copy its link (it ends in ?hash=...).");
            return VaultPrefix + hash;
        }
        // Only the build sites guides use; any other link is never fetched.
        var host = u.Host.ToLowerInvariant().Replace("www.", "");
        if (!BuildSites.Contains(host))
            throw new InvalidOperationException("Vanta reads links from PoE Vault's planner, pobb.in, poe.ninja, poe2db, Maxroll and Mobalytics. For other sites, copy the Path of Building code and paste that.");
        var candidates = new List<string>();
        var path = u.AbsolutePath.TrimEnd('/');
        var id = path.Split('/').LastOrDefault() ?? "";
        switch (host)
        {
            case "pobb.in": candidates.Add($"https://pobb.in/{Uri.EscapeDataString(id)}/raw"); break;
            case "poe2db.tw": candidates.Add($"https://poe2db.tw/pob/{Uri.EscapeDataString(id)}/raw"); break;
            case "poe.ninja": candidates.Add($"https://poe.ninja/poe2/pob/raw/{Uri.EscapeDataString(id)}"); break;
        }
        candidates.Add(t.TrimEnd('/') + "/raw");
        candidates.Add(t);
        foreach (var c in candidates.Distinct())
        {
            try
            {
                var body = (await Http.GetStringAsync(c, ct)).Trim();
                if (LooksLikeCode(body)) return body;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        throw new InvalidOperationException("That page didn't give a Path of Building code. Copy the code from the page (its \"Copy\" or \"Export PoB\" button) and paste that instead.");
    }

    public const string VaultPrefix = "vault:";

    /// <summary>The sites build guides share Path of Building codes on: the only ones a pasted link is read from.</summary>
    internal static readonly HashSet<string> BuildSites = new() { "pobb.in", "poe.ninja", "poe2db.tw", "maxroll.gg", "mobalytics.gg" };

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    internal static bool LooksLikeCode(string s) => s.Length > 100 && Regex.IsMatch(s, @"^[A-Za-z0-9+/=_\-\s]+$");
}
