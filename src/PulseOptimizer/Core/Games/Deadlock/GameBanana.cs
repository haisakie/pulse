using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Pulse.Core.Games.Deadlock;

/// <summary>One mod in GameBanana's Deadlock section.</summary>
public record BananaMod(int Id, string Name, string Category, string SubCategory, string Author, string PictureUrl,
    long Modified, int Views, int Likes, bool Rated, string ProfileUrl);

public record BananaFile(int Id, string Name, long Bytes, long Added, string Url, string Md5);

/// <summary>
/// Reads GameBanana's public Deadlock mod list (gamebanana.com, the site every Deadlock mod manager uses) and downloads
/// the mod the user picks. Nothing is sent but the page, sort and search words.
/// </summary>
public static class GameBanana
{
    const int Game = 20948;
    const string Api = "https://gamebanana.com/apiv11/";
    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("PulseOptimizer");
        return h;
    }

    public static readonly (string Key, string Label)[] Sorts =
    {
        ("Generic_MostDownloaded", "Most downloaded"),
        ("Generic_MostLiked", "Most liked"),
        ("Generic_Newest", "Newest"),
        ("Generic_LatestModified", "Recently updated"),
    };

    /// <summary>One page of mods (newest, most liked…), or the results for search words.</summary>
    public static async Task<(List<BananaMod> Mods, int Total)> List(string sort, int page, string search = null, CancellationToken ct = default)
    {
        string url = string.IsNullOrWhiteSpace(search)
            ? $"{Api}Mod/Index?_nPerpage=24&_aFilters%5BGeneric_Game%5D={Game}&_nPage={page}&_sSort={Uri.EscapeDataString(sort)}"
            : $"{Api}Util/Search/Results?_sModelName=Mod&_sOrder=best_match&_idGameRow={Game}&_sSearchString={Uri.EscapeDataString(search.Trim())}&_nPage={page}";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
        return Parse(doc.RootElement);
    }

    public static (List<BananaMod> Mods, int Total) Parse(JsonElement root)
    {
        var list = new List<BananaMod>();
        int total = root.TryGetProperty("_aMetadata", out var meta) && meta.TryGetProperty("_nRecordCount", out var n) && n.TryGetInt32(out var t) ? t : 0;
        if (!root.TryGetProperty("_aRecords", out var recs) || recs.ValueKind != JsonValueKind.Array) return (list, total);
        foreach (var r in recs.EnumerateArray())
        {
            if (Str(r, "_sModelName") is string model && model != "Mod") continue;
            if (r.TryGetProperty("_aGame", out var g) && g.TryGetProperty("_idRow", out var gid) && gid.TryGetInt32(out var gi) && gi != Game) continue;
            if (Str(r, "_sInitialVisibility") is "hide") continue;
            if (r.TryGetProperty("_bIsObsolete", out var ob) && ob.ValueKind == JsonValueKind.True) continue;
            string pic = null;
            if (r.TryGetProperty("_aPreviewMedia", out var media) && media.TryGetProperty("_aImages", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                foreach (var im in imgs.EnumerateArray())
                {
                    var b = Str(im, "_sBaseUrl");
                    var f = Str(im, "_sFile530") ?? Str(im, "_sFile220") ?? Str(im, "_sFile");
                    if (b != null && f != null) { pic = b + "/" + f; break; }
                }
            list.Add(new BananaMod(
                Int(r, "_idRow"), Str(r, "_sName") ?? "", Name(r, "_aRootCategory"), Name(r, "_aSubCategory"), Name(r, "_aSubmitter"),
                pic, Long(r, "_tsDateModified"), Int(r, "_nViewCount"), Int(r, "_nLikeCount"),
                r.TryGetProperty("_bHasContentRatings", out var cr) && cr.ValueKind == JsonValueKind.True,
                Str(r, "_sProfileUrl") ?? $"https://gamebanana.com/mods/{Int(r, "_idRow")}"));
        }
        return (list, total);
    }

    /// <summary>The downloads a mod offers (usually one).</summary>
    public static async Task<List<BananaFile>> Files(int modId, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{Api}Mod/{modId}/DownloadPage", ct));
        return ParseFiles(doc.RootElement);
    }

    public static List<BananaFile> ParseFiles(JsonElement root)
    {
        var list = new List<BananaFile>();
        if (root.TryGetProperty("_bIsTrashed", out var tr) && tr.ValueKind == JsonValueKind.True) return list;
        if (root.TryGetProperty("_bIsWithheld", out var wh) && wh.ValueKind == JsonValueKind.True) return list;
        if (!root.TryGetProperty("_aFiles", out var files) || files.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in files.EnumerateArray())
        {
            var url = Str(f, "_sDownloadUrl");
            if (url == null || !url.StartsWith("https://gamebanana.com/dl/", StringComparison.Ordinal)) continue;
            list.Add(new BananaFile(Int(f, "_idRow"), Str(f, "_sFile") ?? "", Long(f, "_nFilesize"), Long(f, "_tsDateAdded"), url, Str(f, "_sMd5Checksum")));
        }
        return list;
    }

    /// <summary>Downloads one file to <paramref name="path"/>, checking its MD5 when GameBanana lists one.</summary>
    public static async Task Download(BananaFile file, string path, IProgress<double> progress, CancellationToken ct)
    {
        using var res = await Http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var host = res.RequestMessage?.RequestUri?.Host ?? "";
        if (!(host == "gamebanana.com" || host.EndsWith(".gamebanana.com", StringComparison.Ordinal)))
            throw new InvalidOperationException("The download came from somewhere other than GameBanana, so Pulse stopped.");
        long total = res.Content.Headers.ContentLength ?? file.Bytes;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var src = await res.Content.ReadAsStreamAsync(ct))
        using (var dst = File.Create(path))
        {
            var buf = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report(Math.Min(1, done / (double)total));
            }
        }
        if (!string.IsNullOrEmpty(file.Md5))
        {
            using var s = File.OpenRead(path);
            var md5 = Convert.ToHexString(MD5.HashData(s)).ToLowerInvariant();
            if (md5 != file.Md5.ToLowerInvariant()) throw new InvalidOperationException("The download didn't match GameBanana's checksum. Try again.");
        }
    }

    /// <summary>A preview picture, kept in Pulse's own folder so each is only downloaded once.</summary>
    public static async Task<string> Picture(string url, CancellationToken ct = default)
    {
        if (url == null || !url.StartsWith("https://images.gamebanana.com/", StringComparison.Ordinal)) return null;
        var dir = Path.Combine(DeadlockMods.Root, "pictures");
        var file = Path.Combine(dir, Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16] + Path.GetExtension(new Uri(url).AbsolutePath));
        if (File.Exists(file)) return file;
        Directory.CreateDirectory(dir);
        var bytes = await Http.GetByteArrayAsync(url, ct);
        if (bytes.Length > 8_000_000) return null;
        await File.WriteAllBytesAsync(file, bytes, ct);
        return file;
    }

    static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int Int(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
    static long Long(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : 0;
    static string Name(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object ? Str(v, "_sName") ?? "" : "";
}
