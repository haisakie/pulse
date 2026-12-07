using Pulse.Core.Games;
using Pulse.Core.Roblox;
using Xunit;

public class NvidiaLatencyTests
{
    static KnownGame G(string id, bool reflex, params string[] exes) =>
        new(id, id, id, exes, new[] { id }, reflex, false, "", "", Array.Empty<string>(), Array.Empty<string>());

    [Fact]
    public void Only_games_without_Reflex_that_have_an_exe()
    {
        Assert.True(NvidiaLatency.Fits(G("rust", false, "RustClient.exe")));
        Assert.False(NvidiaLatency.Fits(G("valorant", true, "VALORANT-Win64-Shipping.exe")));   // Reflex overrides it anyway
        Assert.False(NvidiaLatency.Fits(G("roblox", false, "RobloxPlayerBeta.exe")));           // its own page
        Assert.False(NvidiaLatency.Fits(G("other", false)));
        Assert.False(NvidiaLatency.Fits(G("custom:x", false)));                                   // no .exe known
        Assert.True(NvidiaLatency.Fits(G("custom:y", false, "game.exe")));
    }

    [Fact]
    public void Ultra_matches_what_NVIDIA_Control_Panel_writes()
    {
        var s = NvidiaLatency.Ultra().ToDictionary(x => x.Id, x => x.Value);
        Assert.Equal(2u, s[NvidiaCatalog.ULL_CPL_STATE]);
        Assert.Equal(1u, s[NvidiaCatalog.ULL_ENABLED]);
        Assert.Equal(1u, s[NvidiaCatalog.PRERENDERLIMIT]);
    }
}
