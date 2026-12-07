using Pulse.Core.Reports;
using Xunit;

namespace PulseOptimizer.Tests;

public class SessionReportTests
{
    [Fact]
    public void Hitches_are_frames_far_slower_than_the_typical_one()
    {
        var t = new FrameTally();
        for (int i = 0; i < 10_000; i++) t.Add(7);   // 140 FPS
        for (int i = 0; i < 12; i++) t.Add(40);      // drops to 25 FPS: hitches
        for (int i = 0; i < 30; i++) t.Add(12);      // a bit slow, not felt as a hitch
        Assert.Equal(12, t.Stutters());

        // A steady 30 FPS game isn't stuttering, just slow.
        var slow = new FrameTally();
        for (int i = 0; i < 5000; i++) slow.Add(33);
        Assert.Equal(0, slow.Stutters());
    }

    [Fact]
    public void Frame_time_line_fits_any_session_in_240_points()
    {
        var t = new FrameTally();
        // One minute at 7 ms, then one at 14 ms: 15 s stretches, so 4 points each.
        for (int i = 0; i < 60_000 / 7; i++) t.Add(7);
        for (int i = 0; i < 60_000 / 14; i++) t.Add(14);
        var line = t.Timeline();
        Assert.InRange(line.Count, 8, 9);
        Assert.Equal(7, line[0], 1);
        Assert.Equal(14, line[^1], 1);

        // Three hours of play still fits, oldest first.
        var longer = new FrameTally();
        for (int i = 0; i < 3 * 3600 * 1000 / 8; i++) longer.Add(8);
        var l2 = longer.Timeline();
        Assert.InRange(l2.Count, 2, FrameTally.TimelinePoints);
        Assert.All(l2, v => Assert.Equal(8, v, 1));

        // Pauses aren't frames, and nothing played means no line.
        var none = new FrameTally();
        none.Add(500);
        Assert.Empty(none.Timeline());
    }

    static PlaySession S(string game, DateTime start, double minutes, double avg, double low, int stutters = 0) => new()
    {
        Game = game, Start = start, End = start.AddMinutes(minutes), Frames = (long)(avg * minutes * 60), FrameSeconds = minutes * 60, AvgFps = avg, Low1 = low, Stutters = stutters,
    };

    static string F(string f, object[] a) => string.Format(f, a);

    [Fact]
    public void The_summary_compares_with_the_last_games()
    {
        var now = new DateTime(2026, 11, 25, 20, 0, 0);
        var earlier = new[] { S("Deadlock", now.AddDays(-2), 20, 130, 40), S("Deadlock", now.AddDays(-1), 25, 135, 42), S("Roblox", now.AddDays(-1), 30, 400, 90) };
        var game = S("Deadlock", now, 32, 140, 52, stutters: 9);
        game.HitchesCounted = true;
        game.Busy.Add("Discord 4%");
        var sum = PlayLog.Summary(game, earlier, x => x, F);
        Assert.NotNull(sum);
        Assert.Equal("Deadlock, 32 min", sum.Value.Title);
        Assert.Contains("140 FPS average, 52 at the 1% low, 9 hitches.", sum.Value.Text);
        Assert.Contains("Smoother than your last games (26% better 1% lows).", sum.Value.Text);
        Assert.Contains("Busy in the background: Discord 4%.", sum.Value.Text);
        // Too short to say anything.
        Assert.Null(PlayLog.Summary(S("Deadlock", now, 3, 140, 52), earlier, x => x, F));
    }

    [Fact]
    public void Tweaks_are_judged_by_the_games_on_either_side()
    {
        var t0 = new DateTime(2026, 11, 20, 12, 0, 0);
        var sessions = new List<PlaySession>
        {
            S("Deadlock", t0.AddDays(-3), 30, 120, 35), S("Deadlock", t0.AddDays(-2), 30, 125, 38),
            S("Deadlock", t0.AddDays(1), 30, 130, 50), S("Deadlock", t0.AddDays(2), 30, 132, 52),
            S("Roblox", t0.AddDays(1), 30, 400, 90), // nothing before the tweaks: no verdict
        };
        // Two tweaks a few minutes apart are one change.
        var fx = PlayLog.TweakEffects(sessions, new[] { t0, t0.AddMinutes(5) });
        var d = Assert.Single(fx);
        Assert.Equal("Deadlock", d.Game);
        Assert.True(d.Better);
        Assert.Equal(2, d.SessionsAfter);
        Assert.Empty(PlayLog.TweakEffects(sessions, Array.Empty<DateTime>()));
    }

    [Fact]
    public void Busy_programs_are_a_share_of_the_whole_processor()
    {
        // 10 minutes on an 8-thread processor: 4,800 processor-seconds.
        var top = BackgroundUse.Top(new Dictionary<string, double> { ["Discord"] = 240, ["chrome"] = 480, ["tiny"] = 20 }, 4800, 3);
        Assert.Equal(new[] { "chrome 10%", "Discord 5%" }, top);
    }
}

public class GameBoostTests
{
    [Theory]
    [InlineData("chrome", false, true)]
    [InlineData("OneDrive", false, true)]
    [InlineData("SomeUpdater", true, true)]     // busy during the game: calmed
    [InlineData("SomeUpdater", false, false)]   // not busy, not known: left alone
    [InlineData("Discord", true, false)]        // voice: never
    [InlineData("Spotify", true, false)]        // music: never
    [InlineData("obs64", true, false)]          // recording: never
    [InlineData("svchost", true, false)]        // Windows: never
    [InlineData("audiodg", true, false)]
    [InlineData("vgc", true, false)]            // anti-cheat: never
    public void Only_background_programs_are_calmed(string name, bool busy, bool expected) =>
        Assert.Equal(expected, Pulse.Core.Games.GameBoost.MayLower(name, busy));

    [Fact]
    public void The_game_itself_is_never_reprioritised()
    {
        // No test shows a gain, and FACEIT/Vanguard can flag programs that open the game.
        var src = File.ReadAllText(Path.Combine(Repo.Root, "src", "PulseOptimizer", "Core", "Games", "GameBoost.cs"));
        Assert.DoesNotContain("ProcessPriorityClass.High;", src);
        Assert.True(Pulse.Core.Games.GameBoost.MayLower("chrome", false));
        Assert.False(Pulse.Core.Games.GameBoost.MayLower("FACEITService", true));
    }

    static PlaySession S(DateTime start, int stutters, bool boosted) => new()
    {
        Game = "Deadlock", Start = start, End = start.AddMinutes(20), Frames = 150 * 1200, FrameSeconds = 1200, AvgFps = 150, Low1 = boosted ? 55 : 45,
        Stutters = stutters, HitchesCounted = true, Boosted = boosted,
    };

    [Fact]
    public void Boost_is_judged_by_hitches_with_and_without_it()
    {
        var t = new DateTime(2026, 11, 20);
        var r = Assert.Single(PlayLog.BoostEffect(new[] { S(t, 40, false), S(t.AddDays(1), 44, false), S(t.AddDays(2), 20, true), S(t.AddDays(3), 24, true) }));
        Assert.Equal(2, r.With);
        Assert.Equal(11, r.HitchesWith, 6);      // 44 hitches over 40 minutes
        Assert.Equal(21, r.HitchesWithout, 6);   // 84 over 40
        Assert.True(r.HitchChange < -0.4);
        // One game with it isn't enough to say.
        Assert.Empty(PlayLog.BoostEffect(new[] { S(t, 40, false), S(t.AddDays(1), 44, false), S(t.AddDays(2), 20, true) }));
    }
}

public class GameBoostOnWindowsTests
{
    /// <summary>
    /// On a real Windows PC (the screenshot workflow sets PULSE_TASK_TEST): a stand-in "chrome" really gets Below normal
    /// while a game runs and Normal again after, and a stand-in "Discord" is never touched.
    /// </summary>
    [Fact]
    public void Background_programs_are_lowered_then_put_back()
    {
        if (Environment.GetEnvironmentVariable("PULSE_TASK_TEST") != "1") return;
        var dir = Path.Combine(Path.GetTempPath(), "pulse-boost-test");
        Directory.CreateDirectory(dir);
        var ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        string Copy(string name) { var p = Path.Combine(dir, name + ".exe"); File.Copy(ping, p, true); return p; }
        var info = (string exe) => new System.Diagnostics.ProcessStartInfo(exe, "-n 120 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var game = System.Diagnostics.Process.Start(info(Copy("deadlock")))!;
        using var chrome = System.Diagnostics.Process.Start(info(Copy("chrome")))!;
        using var discord = System.Diagnostics.Process.Start(info(Copy("Discord")))!;
        try
        {
            // Programs started here inherit the test runner's priority (Below normal on build machines): start from Normal.
            foreach (var p in new[] { game, chrome, discord }) p.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
            Pulse.Core.Games.GameBoost.Start(game.Id);
            chrome.Refresh(); discord.Refresh(); game.Refresh();
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, chrome.PriorityClass);
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, discord.PriorityClass);
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, game.PriorityClass); // the game itself is left alone
            Assert.Contains("chrome", Pulse.Core.Games.GameBoost.LoweredNames());
            Pulse.Core.Games.GameBoost.Stop();
            chrome.Refresh(); game.Refresh();
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, chrome.PriorityClass);
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, game.PriorityClass);
        }
        finally
        {
            Pulse.Core.Games.GameBoost.Stop();
            foreach (var p in new[] { game, chrome, discord }) try { p.Kill(); } catch { }
        }
    }
}
