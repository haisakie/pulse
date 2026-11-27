using System.Net.Http;
using System.Text.Json;

namespace Pulse.Core.Games.Deadlock;

public record DlHero(int Id, string Name, string IconUrl);

/// <summary>One community build and how it did in recent matches.</summary>
public record DlBuild(long Id, int Matches, int Wins, int Players)
{
    public double WinRate => Matches == 0 ? 0 : Wins / (double)Matches;
    /// <summary>How sure the win rate is: the low end of its 95% range (Wilson). Builds with few games rank lower.</summary>
    public double Score => DeadlockBuilds.WilsonLow(Wins, Matches);
}

/// <summary>
/// The builds players actually win with, per hero, from deadlock-api.com: a community project that reads match results
/// from Valve's servers. Pulse only reads its public numbers (heroes, build results, build names); nothing is sent.
/// </summary>
public static class DeadlockBuilds
{
    const string Api = "https://api.deadlock-api.com";
    static readonly HttpClient Http = MakeClient();
    static List<DlHero> _heroes;
    static readonly Dictionary<long, string> Names = new();

    static HttpClient MakeClient()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("PulseOptimizer");
        return h;
    }

    public static async Task<List<DlHero>> Heroes(CancellationToken ct = default)
    {
        if (_heroes != null) return _heroes;
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(Api + "/v1/assets/heroes?only_active=true", ct));
        return _heroes = ParseHeroes(doc.RootElement);
    }

    public static List<DlHero> ParseHeroes(JsonElement root)
    {
        var list = new List<DlHero>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var h in root.EnumerateArray())
        {
            if (h.TryGetProperty("disabled", out var d) && d.ValueKind == JsonValueKind.True) continue;
            if (h.TryGetProperty("in_development", out var dev) && dev.ValueKind == JsonValueKind.True) continue;
            if (!h.TryGetProperty("id", out var id) || !id.TryGetInt32(out var hid)) continue;
            var name = h.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name)) continue;
            string icon = null;
            if (h.TryGetProperty("images", out var img) && img.ValueKind == JsonValueKind.Object)
                foreach (var k in new[] { "icon_image_small", "icon_hero_card", "minimap_image" })
                    if (img.TryGetProperty(k, out var u) && u.ValueKind == JsonValueKind.String && u.GetString().EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { icon = u.GetString(); break; }
            list.Add(new DlHero(hid, name, icon));
        }
        return list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The hero's builds from the last <paramref name="days"/> days, best first (see <see cref="Rank"/>).</summary>
    public static async Task<List<DlBuild>> Best(int heroId, int days = 7, CancellationToken ct = default)
    {
        long since = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{Api}/v1/analytics/hero-build-stats/{heroId}?min_unix_timestamp={since}&min_matches=30", ct));
        return Rank(ParseStats(doc.RootElement));
    }

    public static List<DlBuild> ParseStats(JsonElement root)
    {
        var list = new List<DlBuild>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in root.EnumerateArray())
        {
            long id = r.TryGetProperty("hero_build_id", out var b) && b.TryGetInt64(out var bi) ? bi : 0;
            int m = Int(r, "matches"), w = Int(r, "wins"), p = Int(r, "players");
            if (id > 0 && m > 0 && w <= m) list.Add(new DlBuild(id, m, w, p));
        }
        return list;
    }

    /// <summary>
    /// Best first: by the low end of each build's win rate range, so a build that wins 55% over 2,000 games beats one
    /// that won 70% of 20. Builds with fewer than 100 games are left out: their numbers are mostly luck.
    /// </summary>
    public static List<DlBuild> Rank(IEnumerable<DlBuild> builds) =>
        builds.Where(b => b.Matches >= 100).OrderByDescending(b => b.Score).ThenByDescending(b => b.Matches).ToList();

    public static double WilsonLow(int wins, int n, double z = 1.96)
    {
        if (n <= 0) return 0;
        double p = wins / (double)n, z2 = z * z;
        return (p + z2 / (2 * n) - z * Math.Sqrt((p * (1 - p) + z2 / (4 * n)) / n)) / (1 + z2 / n);
    }

    /// <summary>The build's name as its author wrote it (the latest version), or null.</summary>
    public static async Task<string> Name(long buildId, CancellationToken ct = default)
    {
        lock (Names) if (Names.TryGetValue(buildId, out var known)) return known;
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{Api}/v1/builds?only_latest=true&limit=1&build_id={buildId}", ct));
        string name = null;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var r in doc.RootElement.EnumerateArray())
                if (r.TryGetProperty("hero_build", out var hb) && hb.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) { name = n.GetString()?.Trim(); break; }
        lock (Names) Names[buildId] = name;
        return name;
    }

    /// <summary>A hero's icon, kept in Pulse's folder. Only from deadlock-api.com's own servers.</summary>
    public static async Task<string> Icon(DlHero h, CancellationToken ct = default)
    {
        if (h.IconUrl == null || !Uri.TryCreate(h.IconUrl, UriKind.Absolute, out var u) || u.Scheme != "https"
            || !(u.Host == "deadlock-api.com" || u.Host.EndsWith(".deadlock-api.com", StringComparison.Ordinal))) return null;
        var file = Path.Combine(DeadlockMods.Root, "heroes", h.Id + ".png");
        if (File.Exists(file)) return file;
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var bytes = await Http.GetByteArrayAsync(u, ct);
        if (bytes.Length > 2_000_000) return null;
        await File.WriteAllBytesAsync(file, bytes, ct);
        return file;
    }

    static int Int(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
}
