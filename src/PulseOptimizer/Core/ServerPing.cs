using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Pulse.Core;

/// <summary>One Valve server location: its code, city and the ping to it.</summary>
public record ServerSite(string Code, string City, PingStats Ping);

/// <summary>
/// Ping to each of Valve's server locations, the ones Counter-Strike 2 and Deadlock connect through (Steam Datagram
/// Relay). The list of locations and their relay addresses comes from Steam's public relay config (the same one the
/// games download); Pulse then sends a few small pings to one relay in each. Nothing else is sent.
/// </summary>
public static class ServerPing
{
    const string Config = "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=";
    public const int Cs2 = 730, Deadlock = 1422450;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Location code, city and one relay address for each location that has relays.</summary>
    public static List<(string Code, string City, IPAddress Relay)> Parse(string json)
    {
        var list = new List<(string, string, IPAddress)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("pops", out var pops)) return list;
        foreach (var pop in pops.EnumerateObject())
        {
            if (!pop.Value.TryGetProperty("relays", out var relays) || relays.GetArrayLength() == 0) continue;
            var ip = relays[0].TryGetProperty("ipv4", out var v) ? v.GetString() : null;
            if (ip == null || !IPAddress.TryParse(ip, out var addr)) continue;
            var desc = pop.Value.TryGetProperty("desc", out var d) ? d.GetString() : pop.Name;
            list.Add((pop.Name, desc, addr));
        }
        return list;
    }

    /// <summary>Pings every location (8 pings each, several at a time) and returns them fastest first.</summary>
    public static async Task<List<ServerSite>> Check(int appId, IProgress<int> done = null, CancellationToken ct = default)
    {
        var sites = Parse(await Http.GetStringAsync(Config + appId, ct));
        var results = new List<ServerSite>();
        using var gate = new SemaphoreSlim(8);
        int count = 0;
        await Task.WhenAll(sites.Select(async s =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var p = await NetworkCheck.PingMany(s.Relay, 8, 120);
                lock (results) results.Add(new ServerSite(s.Code, s.City, p));
            }
            catch { }
            finally { gate.Release(); done?.Report(Interlocked.Increment(ref count) * 100 / Math.Max(1, sites.Count)); }
        }));
        return results.Where(r => r.Ping?.Answered == true).OrderBy(r => r.Ping.AvgMs).ToList();
    }

    /// <summary>A plain verdict on the best locations: good, playable, or a sign something's wrong with the connection.</summary>
    public static string Verdict(IReadOnlyList<ServerSite> best)
    {
        if (best.Count == 0) return "No server answered. A firewall or VPN may be blocking pings; the games can still connect.";
        var top = best[0].Ping;
        if (top.LossPercent >= 10) return "Packets are getting lost even to your closest server. Check Wi-Fi and cables first, then the Lag check above.";
        if (top.JitterMs >= 15) return "Your ping jumps around a lot. That usually comes from Wi-Fi or something else using the connection.";
        if (top.AvgMs <= 40) return "Great: your closest servers are fast and steady.";
        if (top.AvgMs <= 80) return "Fine for playing: your closest servers are a little far away.";
        return "Your closest Valve server is far. Matches will feel delayed; nothing on this PC can shorten the distance.";
    }
}
