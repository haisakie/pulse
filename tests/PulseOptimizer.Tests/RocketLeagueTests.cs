using Pulse.Core.Games;
using Pulse.Core.Games.Live;
using Xunit;

namespace PulseOptimizer.Tests;

public class RocketLeagueTests
{
    static string State(string target, bool replay = false) =>
        """{"Event":"UpdateState","Data":{"MatchGuid":"M1","Players":[{"Name":"x_x","TeamNum":0,"Goals":2,"Assists":1,"Saves":3,"Shots":4,"Demos":1,"Score":540},{"Name":"Bot","TeamNum":1,"Goals":1}],"Game":{"Arena":"Stadium_P","bReplay":REPLAY,"bHasTarget":true,"Target":{"Name":"TARGET","Shortcut":1,"TeamNum":0},"Teams":[{"Name":"Blue","TeamNum":0,"Score":3},{"Name":"Orange","TeamNum":1,"Score":1}]}}}"""
            .Replace("REPLAY", replay ? "true" : "false").Replace("TARGET", target);

    [Fact]
    public void Your_goals_demos_and_epic_saves_are_clipped_and_the_match_gets_a_recap()
    {
        var clips = new List<string>();
        MatchRecord recap = null;
        void H(string g, string l, int s) { if (g == RocketLeagueLive.Game) clips.Add(l); }
        void F(MatchRecord m) { if (m.Game == RocketLeagueLive.Game) recap = m; }
        MatchEvents.Highlight += H;
        MatchEvents.Finished += F;
        try
        {
            var rl = new RocketLeagueLive();
            rl.Handle("""{"Event":"MatchCreated","Data":{"MatchGuid":"M1"}}""");
            for (int i = 0; i < 5; i++) rl.Handle(State("x_x"));
            rl.Handle(State("Bot", replay: true));   // a replay follows someone else: not counted
            Assert.Equal("x_x", rl.Me);
            rl.Handle("""{"Event":"GoalScored","Data":{"Scorer":{"Name":"x_x","TeamNum":0},"GoalSpeed":90}}""");
            rl.Handle("""{"Event":"GoalScored","Data":{"Scorer":{"Name":"Bot","TeamNum":1},"Assister":{"Name":"x_x","TeamNum":0}}}""");
            rl.Handle("""{"Event":"GoalScored","Data":{"Scorer":{"Name":"Bot","TeamNum":1}}}""");
            rl.Handle("""{"Event":"StatfeedEvent","Data":{"EventName":"Demolish","Type":"Demolition","MainTarget":{"Name":"x_x"},"SecondaryTarget":{"Name":"Bot"}}}""");
            rl.Handle("""{"Event":"StatfeedEvent","Data":"{\"EventName\":\"EpicSave\",\"MainTarget\":{\"Name\":\"x_x\"}}"}""");   // Data as a string
            rl.Handle("""{"Event":"StatfeedEvent","Data":{"EventName":"Save","MainTarget":{"Name":"x_x"}}}""");
            rl.Handle("""{"Event":"MatchEnded","Data":{"WinnerTeamNum":0}}""");
            Assert.Equal(new[] { "Goal", "Assist", "Demo", "Epic save" }, clips);
            Assert.NotNull(recap);
            Assert.Equal("Win", recap.Result);
            Assert.Equal("3 : 1", recap.Score);
            Assert.Equal(2, recap.Kills);
            Assert.Equal("Stadium", recap.Map);
            Assert.Contains("3 saves", recap.Extras);
        }
        finally { MatchEvents.Highlight -= H; MatchEvents.Finished -= F; }
    }

    [Fact]
    public void The_stats_api_is_switched_on_and_the_rest_of_the_ini_kept()
    {
        var fresh = RocketLeagueLive.WithStatsOn("");
        Assert.Contains("[TAGame.MatchStatsExporter_TA]", fresh);
        Assert.Contains("PacketSendRate=10", fresh);
        Assert.Contains("WebPort=49124", fresh);

        var theirs = "[Other]\r\nA=1\r\n\r\n[TAGame.MatchStatsExporter_TA]\r\nPacketSendRate=0\r\nPort=49123\r\n";
        var on = RocketLeagueLive.WithStatsOn(theirs);
        Assert.Contains("[Other]\r\nA=1", on);
        Assert.Contains("PacketSendRate=10", on);
        Assert.DoesNotContain("PacketSendRate=0", on);
        Assert.Contains("Port=49123", on);
        Assert.Equal(on, RocketLeagueLive.WithStatsOn(on));   // already on: nothing to change

        var custom = "[TAGame.MatchStatsExporter_TA]\r\nPacketSendRate=60\r\nWebPort=49124\r\n";
        Assert.Equal(custom, RocketLeagueLive.WithStatsOn(custom));   // a rate someone set is kept
    }
}
