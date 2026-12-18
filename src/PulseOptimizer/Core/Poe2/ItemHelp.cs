using System.IO.Compression;
using System.Text.Json.Nodes;
using Pulse.Ui;

namespace Pulse.Core.Poe2;

/// <summary>
/// "How do I get this?" for a piece of gear in a build: what the base is and when it can drop, what to aim for, and
/// the usual ways to get it (pick it up, craft it with the basic orbs, or buy it on the official trade site). The
/// base table (item type, defence kind, level needed) comes from Path of Building's data (MIT), shipped with Vanta.
/// </summary>
public static class ItemHelp
{
    public sealed record BaseInfo(string Type, string Kind, int Level);
    public sealed record Way(string Title, string Text);
    public sealed record Help(string Title, string Rarity, List<string> Facts, List<string> AimFor, List<Way> Ways, string Search);

    public const string TradeSite = "https://www.pathofexile.com/trade2";

    static Dictionary<string, BaseInfo> _bases;
    public static Dictionary<string, BaseInfo> Bases => _bases ??= Load();

    static Dictionary<string, BaseInfo> Load()
    {
        var d = new Dictionary<string, BaseInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = typeof(ItemHelp).Assembly.GetManifestResourceStream("poe2bases.json.gz");
            if (s == null) return d;
            using var z = new GZipStream(s, CompressionMode.Decompress);
            foreach (var (k, v) in JsonNode.Parse(z)!["bases"]!.AsObject())
            {
                var a = v!.AsArray();
                d[k] = new BaseInfo((string)a[0]!, (string)a[1]!, (int)a[2]!);
            }
        }
        catch { }
        return d;
    }

    public static BaseInfo BaseOf(string name) => !string.IsNullOrEmpty(name) && Bases.TryGetValue(name, out var b) ? b : null;

    static string Lower(string type) => type.Length > 1 && !type.All(char.IsUpper) ? char.ToLowerInvariant(type[0]) + type[1..] : type;

    public static Help For(PobItem it)
    {
        var b = BaseOf(it.Base);
        string type = b?.Type ?? "item", kind = b?.Kind ?? "";
        var facts = new List<string>();
        if (b != null)
        {
            facts.Add(b.Type);
            if (kind.Length > 0 && kind != b.Type) facts.Add(kind.Replace("/", " + "));
            facts.Add(b.Level > 1 ? Loc.F("Area level {0}+", b.Level) : Loc.T("Drops anywhere"));
        }
        bool armour = kind.Contains("Armour") || kind.Contains("Evasion") || kind.Contains("Energy Shield");
        var ways = new List<Way>();
        var aim = new List<string>();
        string baseName = it.Base.Length > 0 ? it.Base : it.Name;
        switch (it.Rarity)
        {
            case "UNIQUE":
                ways.Add(new Way(Loc.T("Find"), b != null && b.Level > 1 ? Loc.F("Drops at random from area level {0} on. No set place drops it.", b.Level) : Loc.T("Drops at random. No set place drops it.")));
                ways.Add(new Way(Loc.T("Buy"), Loc.T("Usually quickest: search its name on the trade site.")));
                return new Help(it.Name, "UNIQUE", facts, aim, ways, it.Name);
            case "RARE":
                aim.AddRange(it.Mods);
                ways.Add(new Way(Loc.T("Find"), Loc.F("Check rare {0}s you pick up for these mods.", Lower(type))
                    + (armour ? " " + Loc.F("Any {0} {1} works.", kind.Replace("/", " and ").ToLowerInvariant(), Lower(type)) : "")));
                ways.Add(new Way(Loc.T("Craft"), Loc.F("Normal {0}: Transmutation, Augmentation, then Regal. Exalted Orbs add more mods.", baseName)));
                ways.Add(new Way(Loc.T("Buy"), Loc.T("Search the trade site for the base and your top mods.")));
                return new Help(baseName, "RARE", facts, aim, ways, baseName);
            case "MAGIC":
                aim.AddRange(it.Mods);
                ways.Add(new Way(Loc.T("Find"), Loc.F("Keep magic {0}s with these mods.", Lower(type))));
                ways.Add(new Way(Loc.T("Craft"), Loc.F("Normal {0}: Transmutation, then Augmentation.", baseName)));
                return new Help(baseName, "MAGIC", facts, aim, ways, baseName);
            default:
                ways.Add(new Way(Loc.T("Find"), Loc.F("Any {0} you pick up or see at a vendor.", baseName)));
                return new Help(baseName, it.Rarity, facts, aim, ways, baseName);
        }
    }
}
