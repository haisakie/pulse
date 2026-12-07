using System.Text;
using Pulse.Core.Games.Live;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The VALORANT recap shows up as soon as the presence says you left the match, in either presence layout.</summary>
public class ValorantPresenceTests
{
    static string B64(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Reads_the_match_state_from_both_presence_layouts()
    {
        Assert.Equal("INGAME", ValorantMatches.StateFromPresence(B64("{\"isValid\":true,\"sessionLoopState\":\"INGAME\",\"matchMap\":\"/Game/Maps/Ascent/Ascent\"}")));
        Assert.Equal("MENUS", ValorantMatches.StateFromPresence(B64("{\"isValid\":true,\"matchPresenceData\":{\"sessionLoopState\":\"MENUS\",\"provisioningFlow\":\"Invalid\"},\"partyPresenceData\":{}}")));
        Assert.Null(ValorantMatches.StateFromPresence(""));
        Assert.Null(ValorantMatches.StateFromPresence("not base64!"));
    }
}

/// <summary>Kills and deaths land where they happened in the clip: the match is lined up with VALORANT's round log.</summary>
public class ValorantTimingTests
{
    static readonly DateTime T0 = new(2026, 11, 8, 5, 0, 0, DateTimeKind.Utc);

    /// <summary>A log with rounds starting every 100 s: buy phase at 0.0x, barriers at 30 (45 on round 1).</summary>
    static string Log(DateTime first, int rounds, int hourShift = 0)
    {
        var sb = new System.Text.StringBuilder();
        for (int r = 0; r < rounds; r++)
        {
            var buy = first.AddSeconds(100 * r).AddHours(hourShift);
            var drop = buy.AddSeconds(r == 0 ? 45 : 30);
            sb.AppendLine($"[{buy:yyyy.MM.dd-HH.mm.ss}:{buy:fff}][123]LogShooterGameState: Display: Gameplay started at local time 0.03");
            sb.AppendLine($"[{drop:yyyy.MM.dd-HH.mm.ss}:{drop:fff}][124]LogShooterGameState: Display: Gameplay started at local time {(r == 0 ? "45.00" : "30.00")}");
        }
        return sb.ToString();
    }

    [Fact]
    public void Lines_the_match_up_with_the_round_log()
    {
        // Riot's game time starts 20 s before the first buy phase; its start time is 25 s off from the truth.
        var firstBuy = T0.AddSeconds(20);
        var marks = ValorantMatches.ParseRoundMarks(Log(firstBuy, 5), firstBuy.AddSeconds(600));
        var kills = new List<(long, long)>();
        for (int r = 0; r < 5; r++) kills.Add((20_000 + 100_000L * r + 52_000, 52_000));   // a kill 52 s into each round
        var zero = ValorantMatches.Align(kills, marks, T0.AddSeconds(-25));
        Assert.NotNull(zero);
        Assert.InRange(Math.Abs((zero.Value - T0).TotalMilliseconds), 0, 50);
    }

    [Fact]
    public void Works_when_round_time_counts_from_the_barriers_and_when_the_log_is_in_local_time()
    {
        var firstBuy = T0.AddSeconds(20);
        // Log written in UTC−5: the file's last-write time (UTC) puts it right.
        var marks = ValorantMatches.ParseRoundMarks(Log(firstBuy, 6, hourShift: -5), firstBuy.AddSeconds(700));
        Assert.Equal(firstBuy, marks.BuyStarts[0]);
        // Round time from the barrier drop: round 1's barriers drop 45 s in, the rest 30 s in.
        var kills = new List<(long, long)>();
        for (int r = 0; r < 6; r++)
        {
            long drop = 20_000 + 100_000L * r + (r == 0 ? 45_000 : 30_000);
            kills.Add((drop + 10_000, 10_000));
        }
        var zero = ValorantMatches.Align(kills, marks, T0.AddSeconds(40));
        Assert.NotNull(zero);
        Assert.InRange(Math.Abs((zero.Value - T0).TotalMilliseconds), 0, 50);
    }

    [Fact]
    public void Kills_early_in_a_round_never_line_up_a_whole_buy_phase_off()
    {
        // Round time from the barriers, kills 8 s in. Lining these up with the buy phases instead would put every
        // marker 30 s off; with kills that early that can't be right, so only the barrier drops are used.
        var firstBuy = T0.AddSeconds(20);
        var marks = ValorantMatches.ParseRoundMarks(Log(firstBuy, 4), firstBuy.AddSeconds(500));
        var kills = new List<(long, long)>();
        for (int r = 1; r < 4; r++) kills.Add((20_000 + 100_000L * r + 30_000 + 8_000, 8_000));
        var zero = ValorantMatches.Align(kills, marks, T0.AddSeconds(10));
        Assert.NotNull(zero);
        Assert.InRange(Math.Abs((zero.Value - T0).TotalMilliseconds), 0, 50);
    }

    [Fact]
    public void One_late_log_line_does_not_pull_the_markers_off()
    {
        var firstBuy = T0.AddSeconds(20);
        var log = Log(firstBuy, 5);
        // Round 3's buy line was written 400 ms late.
        var late = firstBuy.AddSeconds(200);
        log = log.Replace($"[{late:yyyy.MM.dd-HH.mm.ss}:{late:fff}]", $"[{late.AddMilliseconds(400):yyyy.MM.dd-HH.mm.ss}:{late.AddMilliseconds(400):fff}]");
        var marks = ValorantMatches.ParseRoundMarks(log, firstBuy.AddSeconds(600));
        var kills = new List<(long, long)>();
        for (int r = 0; r < 5; r++) kills.Add((20_000 + 100_000L * r + 52_000, 52_000));
        var zero = ValorantMatches.Align(kills, marks, T0);
        Assert.NotNull(zero);
        Assert.InRange(Math.Abs((zero.Value - T0).TotalMilliseconds), 0, 20);
    }

    [Fact]
    public void Never_uses_a_log_that_does_not_line_up()
    {
        var marks = ValorantMatches.ParseRoundMarks(Log(T0.AddHours(-2), 5), T0.AddHours(-2).AddSeconds(600));
        var kills = new List<(long, long)> { (72_000, 52_000), (172_000, 52_000), (272_000, 52_000) };
        Assert.Null(ValorantMatches.Align(kills, marks, T0));
    }
}

public class ValorantLobbyTests
{
    [Fact]
    public void Reads_current_rank_peak_and_win_rate()
    {
        var json = """
        {"QueueSkills":{"competitive":{"SeasonalInfoBySeasonID":{
          "old":{"CompetitiveTier":21,"RankedRating":10,"NumberOfGames":40,"NumberOfWins":22,"WinsByTier":{"20":3,"21":5}},
          "now":{"CompetitiveTier":16,"RankedRating":42,"NumberOfGames":20,"NumberOfWins":11,"WinsByTier":{"15":4,"16":7}}
        }}}}
        """;
        var seasons = new List<(string, DateTime, bool, bool)>
        {
            ("old", new DateTime(2021, 6, 1), true, false),   // before Ascendant: tier 21 was Immortal 1 (now 24)
            ("now", new DateTime(2026, 10, 1), true, true),
        };
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var (tier, rr, peak, peakAct, win, games) = ValorantLobby.ReadMmr(doc.RootElement, seasons);
        Assert.Equal(16, tier);
        Assert.Equal(42, rr);
        Assert.Equal(24, peak);
        Assert.Equal("old", peakAct);
        Assert.Equal(55, win);
        Assert.Equal(20, games);
        Assert.Equal("Immortal 1", ValorantMatches.RankName(peak));
    }
}

public class SmurfSignsTests
{
    [Fact]
    public void A_regular_player_gets_no_tag()
    {
        var s = ValorantLobby.SmurfSigns(level: 180, tier: 12, peak: 13, winPercent: 52, games: 40, gains: new[] { 18, -15, 21, 17, -19, 20 });
        Assert.Null(s.Label);
    }

    [Fact]
    public void A_high_win_rate_and_a_new_account_say_likely()
    {
        var s = ValorantLobby.SmurfSigns(level: 22, tier: 9, peak: 9, winPercent: 80, games: 15, gains: new[] { 30, 29, -8, 31, 28 });
        Assert.Equal("Likely smurf", s.Label);
        Assert.Equal(2, s.Signs.Count);
    }

    [Fact]
    public void Big_rr_gains_are_not_a_smurf_sign()
    {
        var s = ValorantLobby.SmurfSigns(level: 200, tier: 15, peak: 15, winPercent: 50, games: 30, gains: new[] { 32, 31, 30, -10 });
        Assert.Empty(s.Signs);
        Assert.Null(s.Label);
    }

    [Fact]
    public void One_sign_alone_is_never_likely()
    {
        var s = ValorantLobby.SmurfSigns(level: 200, tier: 15, peak: 15, winPercent: 80, games: 30, gains: new int[0]);
        Assert.NotEqual("Likely smurf", s.Label);
        Assert.Single(s.Signs);
    }
}

public class NameServiceTests
{
    [Fact]
    public void Reads_riot_ids_and_skips_hidden_names()
    {
        var json = """
        [ { "DisplayName": "", "Subject": "a1", "GameName": "dilan", "TagLine": "fps" },
          { "DisplayName": "", "Subject": "b2", "GameName": "", "TagLine": "" },
          { "DisplayName": "", "Subject": "c3", "GameName": "NoTag", "TagLine": "" } ]
        """;
        var map = Pulse.Core.Games.Live.ValorantLobby.ReadNames(json);
        Assert.Equal("dilan#fps", map["a1"]);
        Assert.False(map.ContainsKey("b2"));
        Assert.Equal("NoTag", map["c3"]);
        Assert.Empty(Pulse.Core.Games.Live.ValorantLobby.ReadNames("not json"));
    }
}

public class SmurfMatchSignsTests
{
    static Pulse.Core.Games.Valorant.PlayerTotals T(int kills, int deaths, int score, int head, int body, int rounds = 20) =>
        new() { Kills = kills, Deaths = deaths, Score = score, Head = head, Body = body, Rounds = rounds };

    [Fact]
    public void Kd_headshots_and_win_rate_together_say_likely()
    {
        var account = Pulse.Core.Games.Live.ValorantLobby.SmurfSigns(level: 200, tier: 9, peak: 9, winPercent: 78, games: 20, gains: new int[0]);
        var s = Pulse.Core.Games.Live.ValorantLobby.WithMatch(account, 200, T(30, 12, 6200, 40, 60), tier: 9);
        Assert.True(s.Score >= 60, $"score {s.Score}");
        Assert.True(s.Signs.Count >= 3);
    }

    [Fact]
    public void One_great_game_alone_is_never_likely()
    {
        var s = Pulse.Core.Games.Live.ValorantLobby.WithMatch(Pulse.Core.Games.Live.Smurf.None, 200, T(28, 13, 4800, 10, 90), tier: 15);
        Assert.True(s.Score <= 40);
    }

    [Fact]
    public void An_even_game_adds_nothing()
    {
        var s = Pulse.Core.Games.Live.ValorantLobby.WithMatch(Pulse.Core.Games.Live.Smurf.None, 150, T(15, 15, 4000, 20, 80), tier: 12);
        Assert.Equal(0, s.Score);
    }
}
