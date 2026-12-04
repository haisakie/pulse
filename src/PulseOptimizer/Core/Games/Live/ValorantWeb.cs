using System.Net.Http;
using System.Text;
using System.Text.Json;
using Pulse.Core.Games.Valorant;

namespace Pulse.Core.Games.Live;

/// <summary>
/// The tracker without the Riot Client, like tracker sites on the web: a player's rank and recent matches come from
/// the HenrikDev API (api.henrikdev.xyz, a free community VALORANT API; the user pastes their own free key). Its raw
/// endpoint hands back Riot's own match data unchanged, so the same parsers and stats as the in-client tracker are used.
/// Only the Riot ID searched (and that player's account id) is sent; nothing about this PC or its user.
/// Used when the Riot Client isn't signed in. Nothing to set up: Vanta's server holds the key (see Proxy).
/// </summary>
public static class ValorantWeb
{
    const string Api = "https://api.henrikdev.xyz";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    static ValorantWeb() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Vanta/{Pulse.Core.Clips.Ffmpeg.AppVersion}");

    static string Key => TweakEngine.State.Clips?.WebApiKey?.Trim() ?? "";
    /// <summary>
    /// Always: without a key of their own, lookups go through Vanta's own server (AppInfo.ClipLinks), which holds one
    /// key for everyone and caches answers. A user who pasted their own key talks to the API directly.
    /// </summary>
    public static bool Ready => true;
    static bool OwnKey => Key.Length > 0;
    static string Proxy => AppInfo.ClipLinks.TrimEnd('/') + "/api/val";

    /// <summary>Where to get a free key.</summary>
    public const string KeyHelp = "https://docs.henrikdev.xyz";

    sealed class ApiError : Exception { public int Status; public ApiError(int s, string m) : base(m) => Status = s; }

    static string Explain(int status) => status switch
    {
        401 or 403 => "The tracker's web lookups were refused. Try again in a minute.",
        503 => "Web lookups aren't available right now. Open VALORANT to search through the Riot Client.",
        404 => "No player with that Riot ID was found. Check the spelling and the tag.",
        408 or 504 => "The tracker's web service took too long to answer. Try again in a minute.",
        429 => "Too many lookups this minute (a free key allows about 30). Try again in a minute.",
        0 => "The tracker's web service didn't answer. Check your connection and try again.",
        _ => "The tracker's web service couldn't find that right now. Try again in a minute.",
    };

    static async Task<JsonDocument> Send(HttpMethod method, string path, string body, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            // "/valorant/v2/account/…" on the API is "/v2/account/…" on Vanta's server.
            using var req = new HttpRequestMessage(method, OwnKey ? Api + path : Proxy + path.Replace("/valorant", ""));
            if (OwnKey) req.Headers.TryAddWithoutValidation("Authorization", Key);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            HttpResponseMessage res;
            try { res = await Http.SendAsync(req, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { throw new ApiError(0, Explain(0)); }
            using (res)
            {
                int code = (int)res.StatusCode;
                // Rate limited: wait out the window once (the free key resets every minute), then give up.
                if (code == 429 && attempt == 0)
                {
                    var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(8);
                    await Task.Delay(wait > TimeSpan.FromSeconds(20) ? TimeSpan.FromSeconds(20) : wait, ct);
                    continue;
                }
                if (!res.IsSuccessStatusCode) throw new ApiError(code, Explain(code));
                var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                return doc;
            }
        }
    }

    /// <summary>The API wraps answers as {"status":200,"data":…}; the raw endpoint may not. Returns the payload either way.</summary>
    internal static JsonElement Payload(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) && root.TryGetProperty("status", out _) ? d : root;

    /// <summary>Riot's own answer, through the raw endpoint ("matchhistory", "matchdetails", "mmr", "competitiveupdates").</summary>
    static async Task<JsonDocument> Raw(string type, string value, string region, string queries, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = type, ["value"] = value, ["region"] = region, ["queries"] = queries ?? "",
        });
        return await Send(HttpMethod.Post, "/valorant/v1/raw", body, ct);
    }

    public sealed record Account(string Puuid, string Region, int Level, string Name);

    /// <summary>Riot ID → account id, region and level.</summary>
    static async Task<Account> FindAccount(string name, string tag, CancellationToken ct)
    {
        using var doc = await Send(HttpMethod.Get, $"/valorant/v2/account/{Uri.EscapeDataString(name)}/{Uri.EscapeDataString(tag)}", null, ct);
        var d = Payload(doc.RootElement);
        var puuid = d.Str("puuid");
        if (string.IsNullOrEmpty(puuid)) throw new ApiError(404, Explain(404));
        var region = (d.Str("region") ?? "na").ToLowerInvariant();
        var shown = $"{d.Str("name") ?? name}#{d.Str("tag") ?? tag}";
        return new Account(puuid, region, d.Int("account_level"), shown);
    }

    /// <summary>Riot's shard for a region (LATAM and Brazil play on NA's).</summary>
    internal static string Shard(string region) => region switch { "latam" or "br" => "na", "eu" or "ap" or "kr" => region, _ => "na" };

    /// <summary>Looks a player up by Riot ID without the Riot Client: rank, smurf signs and their last 10 matches.</summary>
    public static async Task<ValorantSearch.Result> Search(string name, string tag, IProgress<string> progress, CancellationToken ct)
    {
        try
        {
            progress?.Report("Finding the player…");
            var acc = await FindAccount(name, tag, ct);
            progress?.Report("Reading rank and matches…");
            var historyTask = Raw("matchhistory", acc.Puuid, acc.Region, "?startIndex=0&endIndex=20", ct);
            var mmrTask = Raw("mmr", acc.Puuid, acc.Region, null, ct);
            var gainsTask = Raw("competitiveupdates", acc.Puuid, acc.Region, "?startIndex=0&endIndex=10&queue=competitive", ct);

            var ids = new List<string>();
            int listed = 0;
            using (var hist = await historyTask)
            {
                var h = Payload(hist.RootElement);
                if (h.Get("History") is { ValueKind: JsonValueKind.Array } list)
                {
                    listed = list.GetArrayLength();
                    ids = list.EnumerateArray()
                        .Where(x => VMatch.Counts(x.Str("QueueID")) && !VMatch.IsConsole(x.Str("QueueID")))
                        .OrderByDescending(x => x.Get("GameStartTime") is { ValueKind: JsonValueKind.Number } st ? st.GetInt64() : 0L)
                        .Select(x => x.Str("MatchID")).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
                }
            }
            var matches = await Fetch(acc, ids.Take(10).ToList(), progress, ct);

            int tier = 0, rr = 0, peak = 0, win = -1, games = 0;
            string peakAct = "";
            try { using var mmr = await mmrTask; (tier, rr, peak, peakAct, win, games) = ReadMmr(Payload(mmr.RootElement)); } catch (ApiError) { }
            var gains = new List<int>();
            try
            {
                using var g = await gainsTask;
                if (Payload(g.RootElement).Get("Matches") is { ValueKind: JsonValueKind.Array } m)
                    foreach (var x in m.EnumerateArray())
                        if (x.Get("RankedRatingEarned") is { ValueKind: JsonValueKind.Number } e) gains.Add(e.GetInt32());
            }
            catch (ApiError) { }

            var p = Tracker.FromTheirMatches(acc.Puuid, matches);
            p.Name = acc.Name;
            p.Web = true;
            p.Region = acc.Region;
            p.Level = acc.Level;
            p.PendingIds = ids.Skip(10).ToList();
            p.HistoryNext = 20;
            p.HistoryEnd = listed < 20;
            p.Tier = tier; p.Rr = rr; p.Peak = Math.Max(peak, tier); p.PeakAct = ValorantLobby.ActName(peakAct); p.ActWinPct = win; p.ActGames = games;
            p.Account = ValorantLobby.SmurfSigns(acc.Level, tier, peak, win, games, gains);
            Tracker.Finish(p, p.Account);
            p.Private = matches.Count == 0 && listed == 0 && tier == 0 && peak == 0;
            if (p.Private) return new ValorantSearch.Result(p, null);
            if (matches.Count == 0 && tier == 0) return new ValorantSearch.Result(p, "Found the player, but they have no recent matches or rank.");
            return new ValorantSearch.Result(p, null);
        }
        catch (ApiError e) { return new ValorantSearch.Result(null, e.Message); }
        catch (JsonException) { return new ValorantSearch.Result(null, Explain(500)); }
    }

    /// <summary>
    /// Rank from Riot's rank record: the tier and RR after their latest ranked game, that act's games and win rate,
    /// and the highest tier they've won a game at.
    /// </summary>
    internal static (int Tier, int Rr, int Peak, string PeakAct, int Win, int Games) ReadMmr(JsonElement root)
    {
        var latest = root.Get("LatestCompetitiveUpdate") ?? default;
        var season = latest.ValueKind == JsonValueKind.Object ? latest.Str("SeasonID") : null;
        var seasons = new List<(string Id, DateTime Start, bool Act, bool Active)>();
        if (!string.IsNullOrEmpty(season)) seasons.Add((season, default, true, true));
        var r = ValorantLobby.ReadMmr(root, seasons);
        // No games this act in the record: the latest update still says where they are.
        if (r.Tier == 0 && latest.ValueKind == JsonValueKind.Object)
            r = (latest.Int("TierAfterUpdate"), latest.Int("RankedRatingAfterUpdate"), Math.Max(r.Peak, latest.Int("TierAfterUpdate")), r.PeakAct, r.Win, r.Games);
        return r;
    }

    /// <summary>Riot's match data for these matches, two at a time (a free key allows about 30 lookups a minute).</summary>
    static async Task<List<VMatch>> Fetch(Account acc, List<string> ids, IProgress<string> progress, CancellationToken ct)
    {
        var have = ids.Count > 0 ? VStore.All.Where(m => ids.Contains(m.Id) && m.Version >= VMatch.CurrentVersion).ToDictionary(m => m.Id) : new();
        var found = new VMatch[ids.Count];
        int done = 0;
        using var gate = new SemaphoreSlim(2);
        async Task One(int i)
        {
            if (have.TryGetValue(ids[i], out var known)) { found[i] = known; progress?.Report($"match:{Interlocked.Increment(ref done)}:{ids.Count}"); return; }
            await gate.WaitAsync(ct);
            try
            {
                using var d = await Raw("matchdetails", ids[i], acc.Region, null, ct);
                found[i] = VMatch.Parse(Payload(d.RootElement), acc.Puuid, null, null);
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            finally
            {
                gate.Release();
                progress?.Report($"match:{Interlocked.Increment(ref done)}:{ids.Count}");
            }
        }
        await Task.WhenAll(Enumerable.Range(0, ids.Count).Select(One));
        var matches = found.Where(m => m != null).ToList();
        foreach (var m in matches) RankSamples.Add(m, Tracker.ScaleValues);
        _ = Task.Run(RankSamples.Save);
        return matches;
    }

    /// <summary>The next 10 matches of a player looked up on the web.</summary>
    public static async Task<string> More(Profile p, IProgress<string> progress, CancellationToken ct)
    {
        try
        {
            var acc = new Account(p.Puuid, p.Region ?? "na", p.Level, p.Name);
            while (p.PendingIds.Count < 10 && !p.HistoryEnd && p.HistoryNext < 200)
            {
                using var hist = await Raw("matchhistory", p.Puuid, acc.Region, $"?startIndex={p.HistoryNext}&endIndex={p.HistoryNext + 20}", ct);
                if (Payload(hist.RootElement).Get("History") is not { ValueKind: JsonValueKind.Array } h) { p.HistoryEnd = true; break; }
                int got = h.GetArrayLength();
                var known = p.Matches.Select(m => m.Id).ToHashSet();
                p.PendingIds.AddRange(h.EnumerateArray().Where(x => VMatch.Counts(x.Str("QueueID")) && !VMatch.IsConsole(x.Str("QueueID")))
                    .Select(x => x.Str("MatchID")).Where(x => !string.IsNullOrEmpty(x) && !known.Contains(x) && !p.PendingIds.Contains(x)));
                p.HistoryNext += 20;
                if (got < 20) p.HistoryEnd = true;
            }
            var ids = p.PendingIds.Take(10).ToList();
            if (ids.Count == 0) return "That's every match Riot keeps for this player.";
            p.PendingIds.RemoveRange(0, ids.Count);
            var more = await Fetch(acc, ids, progress, ct);
            p.Matches = p.Matches.Concat(more).GroupBy(m => m.Id).Select(g => g.First()).OrderByDescending(m => m.StartUtc).ToList();
            p.Totals = Analysis.For(p.Matches, p.Puuid);
            Tracker.Finish(p, p.Account);
            return null;
        }
        catch (ApiError e) { return e.Message; }
    }
}
