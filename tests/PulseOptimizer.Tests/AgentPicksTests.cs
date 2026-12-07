using Pulse.Core.Games.Valorant;
using Xunit;

namespace PulseOptimizer.Tests;

public class AgentPicksTests
{
    static VMatch M(string map, string agent, bool won, int score = 4000)
    {
        var m = new VMatch { Id = Guid.NewGuid().ToString(), Map = map, Queue = "competitive", Me = "me", WinningTeam = won ? "Blue" : "Red" };
        m.Players.Add(new VPlayer { Id = "me", Team = "Blue", Agent = agent, Kills = 18, Deaths = 15, Score = score, Rounds = 20 });
        for (int i = 0; i < 20; i++) m.Rounds.Add(new VRound { N = i, Winner = i % 2 == 0 ? "Blue" : "Red", Result = "Elimination" });
        return m;
    }

    [Fact]
    public void The_agent_you_win_with_on_the_map_comes_first()
    {
        var mine = new List<VMatch>();
        for (int i = 0; i < 6; i++) mine.Add(M("Ascent", "Jett", won: i < 5));    // 5 of 6 on Ascent
        for (int i = 0; i < 6; i++) mine.Add(M("Ascent", "Sova", won: i < 2));    // 2 of 6
        for (int i = 0; i < 6; i++) mine.Add(M("Bind", "Sova", won: true));       // Sova wins elsewhere
        var picks = AgentPicks.For(mine, "Ascent");
        Assert.Equal("Jett", picks[0].Agent);
        Assert.Equal(6, picks[0].MapGames);
    }

    [Fact]
    public void One_lucky_game_on_a_map_doesnt_beat_a_steady_record()
    {
        var mine = new List<VMatch> { M("Lotus", "Reyna", won: true), M("Haven", "Reyna", won: false), M("Haven", "Reyna", won: false), M("Haven", "Reyna", won: false) };
        for (int i = 0; i < 8; i++) mine.Add(M("Lotus", "Omen", won: i < 5));    // 5 of 8 on Lotus
        Assert.Equal("Omen", AgentPicks.For(mine, "Lotus")[0].Agent);
    }

    [Fact]
    public void Agents_with_one_game_and_other_modes_are_left_out()
    {
        var dm = M("Ascent", "Neon", won: true); dm.Queue = "deathmatch";
        var mine = new List<VMatch> { M("Ascent", "Yoru", won: true), dm, dm };
        Assert.Empty(AgentPicks.For(mine, "Ascent"));
        Assert.Equal((0, 0.0, 0.0), AgentPicks.OnMap(new List<VMatch>(), "Ascent"));
    }
}
