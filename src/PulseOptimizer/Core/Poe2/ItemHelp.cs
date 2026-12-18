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
    public sealed record Help(string Title, string Rarity, string BaseLine, List<string> AimFor, List<string> Ways, string Search);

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
        string baseLine = b == null ? it.Base
            : string.Join(" · ", new[] { it.Base, b.Type, kind.Length > 0 && kind != b.Type ? kind.Replace("/", " and ") : null, b.Level > 1 ? Loc.F("drops from area level {0}", b.Level) : Loc.T("drops anywhere") }.Where(x => !string.IsNullOrEmpty(x)));
        var ways = new List<string>();
        var aim = new List<string>();
        switch (it.Rarity)
        {
            case "UNIQUE":
                ways.Add(Loc.T("Uniques drop at random from monsters and chests once areas are high enough. No place or boss guarantees one."));
                ways.Add(Loc.T("Quickest: buy it from another player on the trade site. Search its name."));
                if (b != null) ways.Add(Loc.F("It's a {0} {1}, so it can't drop before area level {2}.", it.Base, Lower(type), b.Level));
                return new Help(it.Name, "UNIQUE", baseLine, aim, ways, it.Name);
            case "RARE":
                aim.AddRange(it.Mods);
                ways.Add(Loc.F("Check every rare {0} you pick up: the mods matter more than the exact base.", Lower(type)));
                if (kind.Contains("Armour") || kind.Contains("Evasion") || kind.Contains("Energy Shield")) ways.Add(Loc.F("No {0}? Any {1} {2} works the same way.", it.Base, kind.Replace("/", " and ").ToLowerInvariant(), Lower(type)));
                ways.Add(Loc.F("Craft it: on a normal {0}, use an Orb of Transmutation, then an Orb of Augmentation, then a Regal Orb. Add more mods with Exalted Orbs.", it.Base));
                ways.Add(Loc.T("Or buy one on the trade site: search the base and the mods you need most."));
                return new Help(it.Base, "RARE", baseLine, aim, ways, it.Base);
            case "MAGIC":
                aim.AddRange(it.Mods);
                ways.Add(Loc.F("Craft it: on a normal {0}, use an Orb of Transmutation, then an Orb of Augmentation.", it.Base));
                ways.Add(Loc.F("Or keep magic {0}s you pick up that have these mods.", Lower(type)));
                return new Help(it.Base, "MAGIC", baseLine, aim, ways, it.Base);
            default:
                ways.Add(Loc.F("Any {0} you pick up or see at a vendor.", it.Base.Length > 0 ? it.Base : it.Name));
                return new Help(it.Base.Length > 0 ? it.Base : it.Name, it.Rarity, baseLine, aim, ways, it.Base.Length > 0 ? it.Base : it.Name);
        }
    }
}
