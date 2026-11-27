using Pulse.Core.Aim;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The aim coach on made-up runs whose faults are known: each test builds a run with one habit and checks that's what it finds.</summary>
public class AimCoachTests
{
    static readonly DateTime Start = new(2026, 11, 26, 20, 0, 0, DateTimeKind.Local);

    /// <summary>
    /// A clicking run at 1000 reports a second: <paramref name="targets"/> reaches, each a smooth (minimum-jerk) move to a
    /// random spot. <paramref name="overshoot"/> goes that much past and comes back; <paramref name="dwell"/> is the still
    /// pause before the killing click; <paramref name="earlyMiss"/> fires a miss at the fastest point of the flick.
    /// </summary>
    static (RunDetail, MouseTrace) Clicking(int targets = 24, double overshoot = 0, double dwell = 0.03, bool earlyMiss = false, double startDelay = 0.12, int seed = 1)
    {
        var rnd = new Random(seed);
        var tr = new MouseTrace();
        var kills = new List<KillRow>();
        double t = 0.5, x = 0, y = 0;
        void Move(double tx, double ty, double dur)
        {
            double sx = x, sy = y;
            int steps = (int)(dur / 0.001);
            double lx = 0, ly = 0;
            for (int i = 1; i <= steps; i++)
            {
                double tau = i / (double)steps, s = 10 * Math.Pow(tau, 3) - 15 * Math.Pow(tau, 4) + 6 * Math.Pow(tau, 5);
                double nx = (tx - sx) * s, ny = (ty - sy) * s;
                tr.T.Add(t + i * 0.001); tr.Dx.Add((int)Math.Round(nx - lx)); tr.Dy.Add((int)Math.Round(ny - ly));
                lx += Math.Round(nx - lx); ly += Math.Round(ny - ly);
            }
            x = sx + lx; y = sy + ly; t += dur;
        }
        void Click(bool hit) { tr.Clicks.Add(t); tr.Releases.Add(t + 0.04); if (hit) kills.Add(new KillRow(Start.AddSeconds(t), 0, 0, 1, 1, 1)); }
        for (int k = 0; k < targets; k++)
        {
            t += startDelay;
            double ang = rnd.NextDouble() * Math.PI * 2, dist = 900 + rnd.Next(0, 900);
            double tx = x + Math.Cos(ang) * dist, ty = y + Math.Sin(ang) * dist * 0.5;
            int shots = 1;
            if (earlyMiss)
            {
                // A miss fired at the fastest point of the flick.
                tr.Clicks.Add(t + 0.09); tr.Releases.Add(t + 0.12); shots++;
                Move(tx, ty, 0.18);
            }
            else if (overshoot > 0)
            {
                Move(x + (tx - x) * (1 + overshoot), y + (ty - y) * (1 + overshoot), 0.18);
                t += 0.03;
                Move(tx, ty, 0.12);
            }
            else
            {
                Move(x + (tx - x) * 0.93, y + (ty - y) * 0.93, 0.18);
                t += 0.02;
                Move(tx, ty, 0.09);
            }
            t += dwell;
            Click(true);
            kills[^1] = kills[^1] with { Shots = shots };
        }
        var end = Start.AddSeconds(t + 0.5);
        var run = new AimRun("KovaaK's", "k:test", "Test clicking", end.ToUniversalTime(), kills.Count * 100, kills.Count / (double)kills.Sum(k => k.Shots), (end - Start).TotalMinutes);
        return (new RunDetail(run, Start, end, kills, "Quake/Source", 0.5, 800, 103), tr);
    }

    static bool Has(AimReview r, string id) => r.Findings.Any(f => f.Id == id);

    [Fact]
    public void A_clean_run_has_no_flicking_faults()
    {
        var (run, mouse) = Clicking();
        var r = AimCoach.Review(run, mouse);
        Assert.True(r.HadMouse);
        Assert.False(Has(r, "overflick"));
        Assert.False(Has(r, "underflick"));
        Assert.False(Has(r, "early-click"));
        Assert.False(Has(r, "hesitate"));
        Assert.InRange(r.Measures["extent"], 0.85, 1.0);
        Assert.InRange(r.Measures["overshootRate"], 0, 0.1);
    }

    [Fact]
    public void Finds_overflicking()
    {
        var (run, mouse) = Clicking(overshoot: 0.3);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "overflick"));
        Assert.True(r.Measures["overshootRate"] > 0.8);
    }

    [Fact]
    public void Finds_hesitating_before_the_click()
    {
        var (run, mouse) = Clicking(dwell: 0.26);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "hesitate"));
        Assert.InRange(r.Measures["dwellMs"], 200, 320);
    }

    [Fact]
    public void Finds_clicking_mid_flick()
    {
        var (run, mouse) = Clicking(earlyMiss: true);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "early-click"));
        Assert.True(Has(r, "rushing")); // half the shots missed
    }

    [Fact]
    public void Finds_a_slow_start_toward_each_target()
    {
        var (run, mouse) = Clicking(startDelay: 0.4);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "slow-start"));
        Assert.InRange(r.Measures["startDelayMs"], 330, 470);
    }

    /// <summary>A tracking run: follow a target sweeping back and forth once a second, with optional shake at 10 Hz and stops.</summary>
    static (RunDetail, MouseTrace) Tracking(double shake, bool stopGo)
    {
        var tr = new MouseTrace();
        var kills = new List<KillRow>();
        double lx = 0;
        tr.Clicks.Add(0.2);
        for (int i = 0; i < 30000; i++)
        {
            double t = 0.2 + i * 0.001;
            double x = 600 * Math.Sin(2 * Math.PI * 0.5 * t) + shake * Math.Sin(2 * Math.PI * 10 * t);
            if (stopGo && (i / 120) % 3 == 0) x = lx; // stalls for 120 ms every 360 ms
            int d = (int)Math.Round(x - lx);
            lx += d;
            tr.T.Add(t); tr.Dx.Add(d); tr.Dy.Add(0);
        }
        tr.Releases.Add(30.3);
        for (int k = 1; k <= 10; k++) kills.Add(new KillRow(Start.AddSeconds(k * 3), 2.9, 180, 120, 120, 180));
        var end = Start.AddSeconds(31);
        var run = new AimRun("KovaaK's", "k:track", "Test tracking", end.ToUniversalTime(), 3000, 0.66, 31 / 60.0);
        return (new RunDetail(run, Start, end, kills, "Quake/Source", 0.5, 800, 103), tr);
    }

    [Fact]
    public void Smooth_tracking_is_left_alone()
    {
        var (run, mouse) = Tracking(0, false);
        var r = AimCoach.Review(run, mouse);
        Assert.True(r.Tracking);
        Assert.False(Has(r, "tension"));
        Assert.False(Has(r, "stop-go"));
    }

    [Fact]
    public void Finds_shaky_tracking()
    {
        var (run, mouse) = Tracking(14, false);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "tension"));
    }

    [Fact]
    public void Finds_stop_and_go_tracking()
    {
        var (run, mouse) = Tracking(0, true);
        var r = AimCoach.Review(run, mouse);
        Assert.True(Has(r, "stop-go"));
    }

    [Fact]
    public void Reads_kills_and_settings_from_a_stats_file()
    {
        const string csv = "Kill #,Timestamp,Bot,Weapon,TTK,Shots,Hits,Accuracy,Damage Done,Damage Possible,Efficiency,Cheated,OverShots\n" +
            "1,19:17:43.748,Pasu Bot,pistol,1.068000s,4,1,0.250000,1.000000,4.000000,0.250000,0,0\n" +
            "2,19:17:44.960,Pasu Bot,pistol,0.000000s,1,1,1.000000,1.000000,1.000000,1.000000,0,0\n\n" +
            "Weapon,Shots,Hits,Damage Done,Damage Possible,,Sens Scale\npistol,5,2,2.0,5.0,\n\n" +
            "Hit Count:,2\nMiss Count:,3\nScore:,820.7\nScenario:,VT Pasu Novice S5\nChallenge Start:,19:17:41.453\nAvg Target Scale:,1.0\nAvg Time Dilation:,1.0\n\n" +
            "Sens Scale:,Quake/Source\nHoriz Sens:,0.5\nDPI:,1600\nFOV:,103.0\n";
        var d = RunDetail.Parse("VT Pasu Novice S5 - Challenge - 2026.08.22-19.18.41 Stats.csv", csv);
        Assert.Equal(2, d.Kills.Count);
        Assert.Equal(4, d.Kills[0].Shots);
        Assert.Equal(new DateTime(2026, 8, 22, 19, 17, 43, 748), d.Kills[0].WhenLocal);
        Assert.False(d.Tracking);
        Assert.Equal(1600, d.Dpi);
        Assert.Equal(360 / (0.022 * 0.5) / 1600 * 2.54, d.Cm360!.Value, 3); // about 52 cm
        Assert.Null((d with { Dpi = 15000 }).Cm360);                          // a DPI nobody really uses: not trusted
    }

    [Fact]
    public void Stats_alone_find_rushing_and_fading()
    {
        var kills = new List<KillRow>();
        for (int i = 0; i < 40; i++)
        {
            double t = i < 20 ? i * 0.75 : 15 + (i - 20) * 2.2; // twice as slow in the second half
            kills.Add(new KillRow(Start.AddSeconds(1 + t), 0, i % 3 == 0 ? 3 : 1, 1, 1, 1));
        }
        var end = Start.AddSeconds(60);
        var run = new AimRun("KovaaK's", "k:x", "x", end.ToUniversalTime(), 1, 0.6, 1);
        var r = AimCoach.Review(new RunDetail(run, Start, end, kills, "", 0, 0, 0), null);
        Assert.False(r.HadMouse);
        Assert.True(Has(r, "rushing"));   // 40 hits from 68 shots, and no history yet: under 70%
        // Against a scenario you usually hit 62% on, 59% isn't rushing.
        var usual = Enumerable.Range(0, 5).Select(i => new AimRun("KovaaK's", "k:x", "x", end.AddDays(-i - 1).ToUniversalTime(), 1, 0.62, 1)).ToList();
        Assert.False(Has(AimCoach.Review(new RunDetail(run, Start, end, kills, "", 0, 0, 0), null, usual), "rushing"));
        // Against a usual of 80%, it is.
        usual = usual.Select(u => u with { Accuracy = 0.8 }).ToList();
        Assert.True(Has(AimCoach.Review(new RunDetail(run, Start, end, kills, "", 0, 0, 0), null, usual), "rushing"));
        Assert.True(Has(r, "fading"));
        Assert.True(Has(r, "spray"));     // every third target took 3 shots
    }

    [Fact]
    public void Patterns_are_findings_in_at_least_half_the_runs()
    {
        AimReview R(params string[] ids) => new("s", Start, false, true, 0.9, ids.Select(i => new AimFinding(i, i, "", "", 1)).ToList(), new Dictionary<string, double>());
        var p = AimCoach.Patterns(new[] { R("overflick"), R("overflick", "hesitate"), R("overflick"), R("hesitate"), R() });
        Assert.Single(p);
        Assert.Equal("overflick", p[0].Finding.Id);
        Assert.Equal(3, p[0].Runs);
    }
}
