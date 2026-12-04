using Pulse.Core;
using Xunit;

namespace PulseOptimizer.Tests;

public class ServerPingTests
{
    [Fact]
    public void Reads_Valves_relay_config()
    {
        const string json = "{\"revision\":1,\"pops\":{" +
            "\"iad\":{\"desc\":\"Sterling (Virginia)\",\"geo\":[-77.4,39],\"relays\":[{\"ipv4\":\"162.254.192.71\",\"port_range\":[27015,27060]}]}," +
            "\"fra\":{\"desc\":\"Frankfurt (Germany)\",\"relays\":[{\"ipv4\":\"155.133.226.68\",\"port_range\":[27015,27060]}]}," +
            "\"sea\":{\"desc\":\"Seattle\",\"relays\":[]}," +
            "\"lax\":{\"desc\":\"Los Angeles\"}}}";
        var sites = ServerPing.Parse(json);
        Assert.Equal(2, sites.Count);
        Assert.Contains(sites, s => s.Code == "iad" && s.City == "Sterling (Virginia)" && s.Relay.ToString() == "162.254.192.71");
    }

    [Fact]
    public void Verdicts()
    {
        PingStats P(double avg, double jitter = 2, int lost = 0) => new("x", 10, 10 - lost, avg, jitter, avg + jitter);
        Assert.StartsWith("No server answered", ServerPing.Verdict(new List<ServerSite>()));
        Assert.StartsWith("Great", ServerPing.Verdict(new[] { new ServerSite("a", "A", P(22)) }));
        Assert.StartsWith("Packets are getting lost", ServerPing.Verdict(new[] { new ServerSite("a", "A", P(22, lost: 2)) }));
        Assert.StartsWith("Your ping jumps", ServerPing.Verdict(new[] { new ServerSite("a", "A", P(30, jitter: 20)) }));
        Assert.StartsWith("Fine for playing", ServerPing.Verdict(new[] { new ServerSite("a", "A", P(65)) }));
    }
}

public class InstantLinksTests
{
    [Fact]
    public void Picks_new_unshared_clips_and_sweeps_stale_ones()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var links = new Dictionary<string, Pulse.Core.Clips.SharedLink>(StringComparer.OrdinalIgnoreCase)
        {
            ["shared.mp4"] = new() { Id = "a", Expires = DateTime.UtcNow.AddDays(5) },   // Expired reads the real clock
            ["old ready.mp4"] = new() { Id = "b", Unshared = true, MadeUtc = now.AddHours(-4), Expires = now.AddDays(6) },
            ["new ready.mp4"] = new() { Id = "c", Unshared = true, MadeUtc = now.AddHours(-1), Expires = now.AddDays(6) },
        };
        Assert.True(Pulse.Ui.InstantLinks.Wanted(@"C:\Clips\fresh.mp4", now.AddMinutes(-5), now, links));
        Assert.False(Pulse.Ui.InstantLinks.Wanted(@"C:\Clips\shared.mp4", now.AddMinutes(-5), now, links));
        Assert.False(Pulse.Ui.InstantLinks.Wanted(@"C:\Clips\fresh.mp4", now.AddHours(-5), now, links));
        Assert.Equal(new[] { "old ready.mp4" }, Pulse.Ui.InstantLinks.Stale(links, now));
    }
}
