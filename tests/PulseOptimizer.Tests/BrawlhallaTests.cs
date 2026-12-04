using Pulse.Core.Games.Brawlhalla;
using Xunit;

namespace PulseOptimizer.Tests;

public class BrawlhallaTests
{
    [Theory]
    [InlineData(0, "")]
    [InlineData(500, "Tin 0")]
    [InlineData(720, "Tin 1")]
    [InlineData(909, "Tin 5")]
    [InlineData(910, "Bronze 1")]
    [InlineData(1129, "Bronze 5")]
    [InlineData(1130, "Silver 1")]
    [InlineData(1390, "Gold 1")]
    [InlineData(1679, "Gold 5")]
    [InlineData(1680, "Platinum 1")]
    [InlineData(1999, "Platinum 5")]
    [InlineData(2000, "Diamond")]
    [InlineData(2800, "Diamond")]
    public void Ratings_map_to_the_games_tiers(int rating, string tier) => Assert.Equal(tier, Brawlhalla.TierOf(rating));

    static BrawlhallaMatches.Snap Snap(int games, int wins, params BrawlhallaMatches.SnapLegend[] legends) =>
        new() { Time = DateTime.Now, Games = games, Wins = wins, Legends = legends.ToList() };

    [Fact]
    public void A_ranked_win_becomes_one_match_with_its_rating_change()
    {
        var before = Snap(100, 50, new() { Id = 3, Games = 60, Wins = 30, Kos = 100, Damage = 50000, Time = 9000, RankedGames = 10, Rating = 1200 }, new() { Id = 4, Games = 40, Wins = 20 });
        before.One = new() { Games = 10, Wins = 5, Rating = 1200 };
        var after = Snap(101, 51, new() { Id = 3, Games = 61, Wins = 31, Kos = 104, Falls = 2, Damage = 51200, Time = 9180, RankedGames = 11, Rating = 1225 }, new() { Id = 4, Games = 40, Wins = 20 });
        after.One = new() { Games = 11, Wins = 6, Rating = 1225 };
        var m = Assert.Single(BrawlhallaMatches.Diff(before, after));
        Assert.Equal(3, m.LegendId);
        Assert.Equal((1, 1, 4, 2, 1200L, 180L), (m.Games, m.Wins, m.Kos, m.Falls, m.Damage, m.Seconds));
        Assert.Equal("1v1", m.Mode);
        Assert.Equal(25, m.RatingChange);
    }

    [Fact]
    public void Two_legends_played_are_two_entries_and_a_2v2_team_goes_to_one()
    {
        var before = Snap(10, 5, new() { Id = 1, Games = 5, Wins = 2 }, new() { Id = 2, Games = 5, Wins = 3 });
        before.Teams = new() { new() { Partner = 9, Name = "Mate", Games = 4, Wins = 2, Rating = 1000 } };
        var after = Snap(13, 6, new() { Id = 1, Games = 7, Wins = 2 }, new() { Id = 2, Games = 6, Wins = 4 });
        after.Teams = new() { new() { Partner = 9, Name = "Mate", Games = 5, Wins = 3, Rating = 1020 } };
        var list = BrawlhallaMatches.Diff(before, after);
        Assert.Equal(2, list.Count);
        Assert.Equal(3, list.Sum(m => m.Games));
        var team = Assert.Single(list, m => m.Mode == "2v2");
        Assert.Equal("Mate", team.Partner);
        Assert.Equal(20, team.RatingChange);
    }

    [Fact]
    public void Nothing_new_or_totals_that_went_down_log_nothing()
    {
        var a = Snap(10, 5, new BrawlhallaMatches.SnapLegend { Id = 1, Games = 10, Wins = 5 });
        Assert.Empty(BrawlhallaMatches.Diff(a, a));
        Assert.Empty(BrawlhallaMatches.Diff(null, a));
        Assert.Empty(BrawlhallaMatches.Diff(a, Snap(12, 4, new BrawlhallaMatches.SnapLegend { Id = 1, Games = 12, Wins = 4 })));
    }

    [Fact]
    public void Sessions_split_after_an_hour()
    {
        var t = new DateTime(2026, 11, 9, 20, 0, 0);
        var ms = new[] { 0, 10, 20, 150, 160 }.Select(min => new BhMatch { Time = t.AddMinutes(min), Games = 1, Wins = min % 20 == 0 ? 1 : 0 }).ToList();
        var s = BrawlhallaMatches.Sessions(ms);
        Assert.Equal(2, s.Count);
        Assert.Equal(2, s[0].Games);   // newest first
        Assert.Equal(3, s[1].Games);
        Assert.Equal(t, s[1].Start);
    }

    static BhProfile Player(int level, int games, int wins, int rating, int rankedGames, int rankedWins, long hours) => new()
    {
        Level = level, Games = games, Wins = wins,
        OneVsOne = rating > 0 ? new BhRanked { Mode = "1v1", Rating = rating, PeakRating = rating, Games = rankedGames, Wins = rankedWins } : null,
        Legends = { new BhLegendStats { LegendId = 1, Games = games, Wins = wins, MatchTime = hours * 3600 } },
    };

    [Fact]
    public void A_fresh_account_at_diamond_looks_like_a_smurf()
    {
        var s = BrawlhallaMatches.Smurf(Player(level: 22, games: 300, wins: 230, rating: 2050, rankedGames: 45, rankedWins: 38, hours: 30));
        Assert.True(s.Score >= 60, $"score {s.Score}");
        Assert.Equal("Likely smurf", s.Label);
        Assert.True(s.Signs.Count >= 3);
    }

    [Fact]
    public void A_long_standing_account_is_not_a_smurf_however_good()
    {
        var s = BrawlhallaMatches.Smurf(Player(level: 100, games: 9000, wins: 7000, rating: 2700, rankedGames: 600, rankedWins: 500, hours: 2000));
        Assert.True(s.Score <= 10);
    }

    [Fact]
    public void An_ordinary_account_scores_low_and_one_sign_alone_is_capped()
    {
        Assert.Equal(0, BrawlhallaMatches.Smurf(Player(level: 60, games: 2000, wins: 1000, rating: 1300, rankedGames: 200, rankedWins: 100, hours: 400)).Score);
        // Only a high ranked win rate.
        Assert.True(BrawlhallaMatches.Smurf(Player(level: 60, games: 2000, wins: 1000, rating: 1300, rankedGames: 100, rankedWins: 80, hours: 400)).Score <= 40);
    }

    [Fact]
    public void Win_chance_follows_the_ratings()
    {
        Assert.Equal(0.5, BrawlhallaMatchup.Elo(1500, 1500), 3);
        Assert.Equal(0.909, BrawlhallaMatchup.Elo(1900, 1500), 3);   // 400 apart: 10 to 1
        Assert.Equal(0.091, BrawlhallaMatchup.Elo(1500, 1900), 3);
        Assert.Equal(0.5, BrawlhallaMatchup.Log5(0.6, 0.6), 3);
        Assert.True(BrawlhallaMatchup.Log5(0.6, 0.4) > 0.65);
    }

    [Fact]
    public void Odds_use_ranked_when_both_have_it_otherwise_win_rates()
    {
        var a = Player(level: 60, games: 1000, wins: 600, rating: 1800, rankedGames: 100, rankedWins: 60, hours: 300);
        var b = Player(level: 60, games: 1000, wins: 500, rating: 1600, rankedGames: 100, rankedWins: 50, hours: 300);
        var o = BrawlhallaMatchup.Odds(a, b);
        Assert.Equal("ranked", o.Basis);
        Assert.True(o.Chance > 0.7);
        b.OneVsOne = null;
        Assert.Equal("winrate", BrawlhallaMatchup.Odds(a, b).Basis);
        Assert.Null(BrawlhallaMatchup.Odds(a, Player(1, 5, 2, 0, 0, 0, 1)));
    }

    [Theory]
    [InlineData("Sir Roland", "sirroland")]
    [InlineData("Bödvar", "bodvar")]
    [InlineData("Qinghua & Baobao", "qinghuabaobao")]
    public void Legend_names_map_to_their_pictures(string name, string key) => Assert.Equal(key, BrawlhallaArt.Key(name));

    [Fact]
    public void Every_picture_is_built_in()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PulseOptimizer", "Assets", "Brawlhalla");
        if (!Directory.Exists(dir)) return;
        foreach (var w in new[] { "sword", "spear", "grapplehammer", "battleboots", "gauntlets", "blasters", "rocketlance", "katars" })
            Assert.True(File.Exists(Path.Combine(dir, $"weapon-{w}.png")), w);
        Assert.True(Directory.GetFiles(dir, "legend-*.png").Length >= 65);
    }
}

