using System.Globalization;

namespace Pulse.Core.Aim;

/// <summary>One kill (or one target) from a KovaaK's stats file.</summary>
public record KillRow(DateTime WhenLocal, double Ttk, int Shots, int Hits, double DamageDone, double DamagePossible);

/// <summary>Everything Pulse reads from one KovaaK's stats file: the run, its kills and its settings.</summary>
public record RunDetail(AimRun Run, DateTime StartLocal, DateTime EndLocal, IReadOnlyList<KillRow> Kills,
    string SensScale, double Sens, double Dpi, double Fov)
{
    /// <summary>Tracking (held fire, damage spread over many shots) rather than clicking.</summary>
    public bool Tracking => Kills.Count > 0 && Kills.Sum(k => k.Shots) / (double)Kills.Count > 12;

    /// <summary>
    /// Centimetres of mouse movement for a full turn, when the sensitivity scale and DPI are ones Pulse knows. Null for
    /// other scales, and for a DPI KovaaK's was never told (it can't read the mouse's DPI; players type it in).
    /// </summary>
    public double? Cm360
    {
        get
        {
            double yaw = SensScale switch { "Quake/Source" or "CS:GO" or "Apex Legends" or "Counter-Strike" => 0.022, "Overwatch" => 0.0066, "Valorant" or "VALORANT" => 0.07, "Fortnite" => 0.5555, _ => 0 };
            if (yaw <= 0 || Sens <= 0 || Dpi is < 100 or > 6400) return null;
            return 360 / (yaw * Sens) / Dpi * 2.54;
        }
    }

    public static RunDetail Parse(string fileName, string text)
    {
        var run = KovaaksStats.Parse(fileName, text);
        if (run == null) return null;
        var kills = new List<KillRow>();
        var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool inKills = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("Kill #,", StringComparison.Ordinal)) { inKills = true; continue; }
            if (inKills)
            {
                if (line.Length == 0) { inKills = false; continue; }
                var c = line.Split(',');
                if (c.Length >= 10 && TimeSpan.TryParse(c[1], CultureInfo.InvariantCulture, out var tod))
                    kills.Add(new KillRow(run.WhenUtc.ToLocalTime().Date + tod, D(c[4].TrimEnd('s')), (int)D(c[5]), (int)D(c[6]), D(c[8]), D(c[9])));
                continue;
            }
            int colon = line.IndexOf(":,", StringComparison.Ordinal);
            if (colon > 0) info.TryAdd(line[..colon].Trim(), line[(colon + 2)..].Trim());
        }
        var end = run.WhenUtc.ToLocalTime();
        var start = end.AddMinutes(-run.Minutes);
        // A kill just before midnight in a run that ended after it.
        kills = kills.Select(k => k.WhenLocal > end.AddMinutes(1) ? k with { WhenLocal = k.WhenLocal.AddDays(-1) } : k).ToList();
        double Num(string key) => info.TryGetValue(key, out var v) ? D(v) : 0;
        return new RunDetail(run, start, end, kills, info.TryGetValue("Sens Scale", out var sc) ? sc : "", Num("Horiz Sens"), Num("DPI"), Num("FOV"));

        static double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
    }
}

/// <summary>Raw mouse during a run: time in seconds from the run's start, counts moved, and left-button presses.</summary>
public sealed class MouseTrace
{
    public List<double> T { get; } = new();
    public List<int> Dx { get; } = new();
    public List<int> Dy { get; } = new();
    /// <summary>When the left button went down (seconds from the run's start).</summary>
    public List<double> Clicks { get; } = new();
    /// <summary>When the left button came up.</summary>
    public List<double> Releases { get; } = new();
}

/// <summary>Something to work on, with the numbers behind it and what to do about it.</summary>
public record AimFinding(string Id, string Title, string Evidence, string Fix, double Weight, string Note = null);

/// <summary>What one run showed. Measures are null when the run didn't have what they need.</summary>
public record AimReview(string Scenario, DateTime EndLocal, bool Tracking, bool HadMouse, double Accuracy,
    IReadOnlyList<AimFinding> Findings, IReadOnlyDictionary<string, double> Measures);

/// <summary>
/// Pulse's aim coach. It reads two things: KovaaK's stats file for the run (kills, shots and hits, and when each kill
/// happened) and, when Pulse was listening, the raw mouse during the run. From the mouse it splits each target into the
/// phases aim research uses (a 2023 study in PNAS Nexus on FPS aim, and NVIDIA's work on sensitivity and submovements):
/// the delay before you start moving, the first big movement and how far it gets you, the small corrections after it,
/// and the pause before you click. It never sees the targets, so it works from where your clicks landed: the click that
/// killed a target marks where that target was.
/// </summary>
public static class AimCoach
{
    // Movement detection, after NVIDIA's submovement method (low-pass the speed, start above one threshold, end below a
    // lower one, ignore anything shorter than a reaction). Their thresholds are in degrees per second; Pulse doesn't
    // always know the sensitivity, so it scales them to each run's own fast movements instead.
    const double Bin = 0.004;          // speed is worked out in 4 ms steps
    const double Smooth = 0.03;        // ~30 ms moving average: a gentle low-pass
    const double StartFrac = 0.06, EndFrac = 0.03, MinSub = 0.08;

    /// <summary>
    /// Reviews one run. <paramref name="mouse"/> is null when Pulse wasn't listening; <paramref name="history"/> is your
    /// earlier runs of the same scenario, so accuracy is judged against your own usual (scenarios differ a lot: moving
    /// targets and auto weapons sit far below a static one).
    /// </summary>
    public static AimReview Review(RunDetail run, MouseTrace mouse, IReadOnlyList<AimRun> history = null)
    {
        var m = new Dictionary<string, double>();
        var f = new List<AimFinding>();
        int shots = run.Kills.Sum(k => k.Shots), hits = run.Kills.Sum(k => k.Hits);
        double acc = run.Tracking
            ? (run.Kills.Sum(k => k.DamagePossible) > 0 ? run.Kills.Sum(k => k.DamageDone) / run.Kills.Sum(k => k.DamagePossible) : double.NaN)
            : shots > 0 ? hits / (double)shots : double.NaN;
        m["accuracy"] = acc;

        var earlier = (history ?? Array.Empty<AimRun>()).Where(h => h.WhenUtc < run.Run.WhenUtc.AddSeconds(-1) && !double.IsNaN(h.Accuracy)).Select(h => h.Accuracy).ToList();
        double usual = earlier.Count >= 3 ? Median(earlier.TakeLast(20).ToList()) : double.NaN;
        m["usualAccuracy"] = usual;
        FromStats(run, acc, usual, m, f);
        bool hadMouse = mouse != null && mouse.T.Count > 200;
        if (hadMouse)
        {
            var speed = Speeds(mouse, (run.EndLocal - run.StartLocal).TotalSeconds, out var px, out var py);
            if (run.Tracking) Tracking(run, mouse, speed, px, py, m, f);
            else Clicking(run, mouse, speed, px, py, acc, m, f);
        }
        return new AimReview(run.Run.Scenario, run.EndLocal, run.Tracking, hadMouse, acc, f.OrderByDescending(x => x.Weight).ToList(), m);
    }

    // ───────── from the stats file alone ─────────

    static void FromStats(RunDetail run, double acc, double usual, Dictionary<string, double> m, List<AimFinding> f)
    {
        if (run.Kills.Count < 6) return;
        // Speed against accuracy. Aimer7's KovaaK's routines (a long-standing community guide) set the band at 85 to 95% for
        // clicking. Moving targets and auto weapons sit lower for everyone, so once Pulse knows your usual accuracy on a
        // scenario it goes by that; before then only a really low one counts.
        if (!run.Tracking && !double.IsNaN(acc))
        {
            if (!double.IsNaN(usual) ? acc < 0.85 && acc < usual - 0.06 : acc < 0.7)
                f.Add(new("rushing", "You're rushing", !double.IsNaN(usual)
                        ? P("{0} accuracy, against your usual {1} on this scenario.", Pct(acc), Pct(usual))
                        : P("{0} accuracy: well below the 85% most coaches aim for on clicking scenarios.", Pct(acc)),
                    "Slow down until your accuracy is back up, then build speed again. Misses cost more time than a slightly slower, cleaner shot.", 0.2 + Math.Max(0, (double.IsNaN(usual) ? 0.85 : usual) - acc)));
            else if (acc > 0.96 && run.Kills.Count >= 10)
                f.Add(new("too-careful", "You can go faster", P("{0} accuracy: above 95%, so you're playing it safe.", Pct(acc)),
                    "Push your pace until accuracy drops to about 90%. Speed is what's holding your score back, and it only grows if you practise at the edge.", 0.25));
        }

        // Fading: compare the first and last third of the run.
        if (Thirds(run) is (double early, double late) && early > 0)
        {
            double drop = (early - late) / early;
            m["fade"] = drop;
            if (drop > 0.18)
                f.Add(new("fading", "You fade near the end", P("You scored about {0} less per second in the last third than in the first.", Pct(drop)),
                    "Usually tension or tiredness. Check your grip mid-run and let your hand go loose; take a short break between runs, and don't play the same scenario too many times in a row.", drop));
        }

        // Slow start: the first few kills against the rest.
        var gaps = Gaps(run);
        if (gaps.Count >= 10)
        {
            double first = gaps.Take(3).Average(), rest = Median(gaps.Skip(3).ToList());
            m["startPenalty"] = rest > 0 ? first / rest - 1 : 0;
            if (rest > 0 && first > rest * 2)
                f.Add(new("cold-start", "Slow first targets", P("Your first 3 targets took {0} longer than the rest of the run.", Pct(first / rest - 1)),
                    "Warm up with an easy scenario first, and start each run already moving toward where the first target appears.", Math.Min(0.4, first / rest - 1) * 0.6));
            // Steadiness between targets.
            double mad = Median(gaps.Select(g => Math.Abs(g - rest)).ToList());
            m["gapVariation"] = rest > 0 ? mad / rest : 0;
        }

        // Misses per target on one-shot targets.
        if (!run.Tracking)
        {
            var oneShot = run.Kills.Where(k => k.Hits == 1).ToList();
            if (oneShot.Count >= 6)
            {
                double extra = oneShot.Average(k => Math.Max(0, k.Shots - 1));
                m["missesPerTarget"] = extra;
                int multi = oneShot.Count(k => k.Shots >= 3);
                if (multi >= Math.Max(3, oneShot.Count * 0.15))
                    f.Add(new("spray", "Several misses on the same target", P("{0} of {1} targets needed 3 or more shots.", multi, oneShot.Count),
                        "After a miss, stop and correct before firing again instead of clicking again straight away. One deliberate correction beats two rushed shots.", 0.3 + multi / (double)oneShot.Count));
            }
        }
    }

    static (double Early, double Late)? Thirds(RunDetail run)
    {
        double len = (run.EndLocal - run.StartLocal).TotalSeconds;
        if (len < 20 || run.Kills.Count < 9) return null;
        double Rate(double a, double b)
        {
            var ks = run.Kills.Where(k => { var t = (k.WhenLocal - run.StartLocal).TotalSeconds; return t >= a && t < b; }).ToList();
            return run.Tracking ? ks.Sum(k => k.DamageDone) / (b - a) : ks.Count / (b - a);
        }
        return (Rate(0, len / 3), Rate(len * 2 / 3, len + 1));
    }

    static List<double> Gaps(RunDetail run)
    {
        var g = new List<double>();
        var t = run.StartLocal;
        foreach (var k in run.Kills) { g.Add((k.WhenLocal - t).TotalSeconds); t = k.WhenLocal; }
        return g.Where(x => x > 0 && x < 10).ToList();
    }

    // ───────── mouse: speeds ─────────

    /// <summary>Speed in counts per second in 4 ms steps, smoothed; also the position (counts) at each step.</summary>
    internal static double[] Speeds(MouseTrace t, double length, out double[] px, out double[] py)
    {
        int n = Math.Max(1, (int)Math.Ceiling(length / Bin) + 1);
        var bx = new double[n];
        var by = new double[n];
        for (int i = 0; i < t.T.Count; i++)
        {
            int b = (int)(t.T[i] / Bin);
            if (b < 0 || b >= n) continue;
            bx[b] += t.Dx[i];
            by[b] += t.Dy[i];
        }
        px = new double[n]; py = new double[n];
        double x = 0, y = 0;
        for (int i = 0; i < n; i++) { x += bx[i]; y += by[i]; px[i] = x; py[i] = y; }
        int w = Math.Max(1, (int)Math.Round(Smooth / Bin));
        var speed = new double[n];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - w / 2), b = Math.Min(n - 1, i + w / 2);
            double dx = px[b] - px[a], dy = py[b] - py[a];
            speed[i] = b > a ? Math.Sqrt(dx * dx + dy * dy) / ((b - a) * Bin) : 0;
        }
        return speed;
    }

    internal static int Step(double seconds, int n) => Math.Clamp((int)(seconds / Bin), 0, n - 1);

    // ───────── mouse: clicking ─────────

    /// <summary>One target: the phases from leaving the last one to killing this one.</summary>
    internal record Reach(double StartDelay, double Extent, int Submovements, double Correction, double Dwell, double PeakSpeed, bool Overshot);

    static void Clicking(RunDetail run, MouseTrace mouse, double[] speed, double[] px, double[] py, double acc, Dictionary<string, double> m, List<AimFinding> f)
    {
        int n = speed.Length;
        double fast = Percentile(speed, 0.95);
        if (fast <= 0) return;
        double vStart = fast * StartFrac, vEnd = fast * EndFrac;
        var reaches = new List<Reach>();
        var clickSpeedHit = new List<double>();
        var clickSpeedMiss = new List<double>();

        double prev = 0;
        foreach (var k in run.Kills)
        {
            double killT = (k.WhenLocal - run.StartLocal).TotalSeconds;
            // The click that killed: the last press at or just before the kill time (the game logs the kill on the hit).
            var clicks = mouse.Clicks.Where(c => c > prev + 0.01 && c <= killT + 0.03).ToList();
            if (clicks.Count == 0) { prev = killT; continue; }
            double hitT = clicks[^1];
            int hi = Step(hitT, n);
            foreach (var c in clicks)
            {
                int ci = Step(c, n);
                double peakNear = Max(speed, Step(c - 0.4, n), ci);
                double rel = peakNear > 0 ? speed[ci] / peakNear : 0;
                if (c == hitT) clickSpeedHit.Add(rel); else clickSpeedMiss.Add(rel);
            }
            var r = OneReach(speed, px, py, Step(prev, n), hi, vStart, vEnd);
            if (r != null) reaches.Add(r);
            prev = killT;
        }
        if (reaches.Count < 6) return;

        double overshoot = reaches.Count(r => r.Overshot) / (double)reaches.Count;
        double extent = Median(reaches.Select(r => r.Extent).ToList());
        double extentVar = Median(reaches.Select(r => Math.Abs(r.Extent - extent)).ToList());
        double subs = reaches.Average(r => r.Submovements);
        double dwell = Median(reaches.Select(r => r.Dwell).ToList());
        double startDelay = Median(reaches.Select(r => r.StartDelay).ToList());
        double correction = Median(reaches.Select(r => r.Correction).ToList());
        m["overshootRate"] = overshoot; m["extent"] = extent; m["extentVariation"] = extentVar; m["corrections"] = subs;
        m["dwellMs"] = dwell * 1000; m["startDelayMs"] = startDelay * 1000; m["correctionMs"] = correction * 1000;

        // Overflicking. Skilled aimers mostly land a little short and finish with a small correction: a flick that goes
        // past needs a correction back against its own momentum. Overshoots grow when movements are fast and rushed.
        if (overshoot >= 0.35)
            f.Add(new("overflick", "You overflick", P("{0} of your flicks went past the target and had to come back.", Pct(overshoot)),
                "Aim to land just short of the target and finish with a small correction in the same direction. Ease off the speed of the flick a little; if it keeps happening at every pace, your sensitivity may be on the high side.",
                overshoot, Cm(run)));
        // Short first movement, many corrections.
        else if (extent < 0.8 || subs >= 3.2)
            f.Add(new("underflick", "Your first move is too short", P("Your first movement covers about {0} of the distance, then you need {1} corrections on average.", Pct(extent), subs.ToString("0.#", CultureInfo.CurrentCulture)),
                "Look straight at the next target, not at your crosshair, and commit to the first move so it carries you most of the way. In the research, how far that first move gets you is one of the clearest signs of skill.",
                0.8 - Math.Min(extent, 0.8) + Math.Max(0, subs - 2.5) * 0.15 + 0.2));

        // Inconsistent flicks: the same distance, very different results.
        if (extentVar > 0.18)
            f.Add(new("inconsistent", "Your flicks are inconsistent", P("How far your first move gets you varies by about {0} from target to target.", Pct(extentVar)),
                "Slow down and repeat the same scenario until the motion feels the same every time. In the research, this kind of variation cost players more time than slow flicks did.",
                extentVar));

        // Clicking before the crosshair settles: compare where misses and hits were fired.
        if (clickSpeedMiss.Count >= 4 && clickSpeedHit.Count >= 6)
        {
            double missMoving = clickSpeedMiss.Count(x => x > 0.3) / (double)clickSpeedMiss.Count;
            double hitMoving = clickSpeedHit.Count(x => x > 0.3) / (double)clickSpeedHit.Count;
            m["missWhileMoving"] = missMoving; m["hitWhileMoving"] = hitMoving;
            if (missMoving >= 0.45 && missMoving > hitMoving + 0.15)
                f.Add(new("early-click", "You click before you've stopped", P("{0} of your misses were fired while the crosshair was still moving fast.", Pct(missMoving)),
                    "Let the shot be the end of the motion: get on the target, then click. Timing your shot beats firing mid-flick and hoping.", missMoving));
        }

        // Hesitating once on target.
        if (dwell > 0.12 && acc >= 0.8)
            f.Add(new("hesitate", "You wait too long to click", P("You stay still on the target for about {0} ms before clicking.", Math.Round(dwell * 1000)),
                "Trust your aim: click as soon as the crosshair is on. That pause was one of the strongest links to slower aim in the research, and it shrinks quickly with practice.",
                Math.Min(0.6, dwell)));

        // Slow to get going toward the next target.
        if (startDelay > 0.24)
            f.Add(new("slow-start", "You're slow to move to the next target", P("About {0} ms pass after each kill before your mouse starts moving.", Math.Round(startDelay * 1000)),
                "Spot the next target with your peripheral vision while you finish the current one, so you can move the moment it dies.",
                Math.Min(0.6, startDelay)));
    }

    /// <summary>The phases of one target, from the previous kill (<paramref name="a"/>) to the killing click (<paramref name="b"/>).</summary>
    internal static Reach OneReach(double[] speed, double[] px, double[] py, int a, int b, double vStart, double vEnd)
    {
        if (b - a < 10) return null;
        // Movement onset: first step over the start threshold.
        int on = -1;
        for (int i = a; i < b; i++) if (speed[i] > vStart) { on = i; break; }
        if (on < 0) return null;
        // Submovements: start above vStart, end below vEnd, each at least MinSub long.
        int subs = 0, primaryEnd = -1, minLen = (int)(MinSub / Bin);
        bool moving = false; int began = 0;
        for (int i = on; i <= b; i++)
        {
            if (!moving && speed[i] > vStart) { moving = true; began = i; subs++; }
            else if (moving && speed[i] < vEnd && i - began >= minLen)
            {
                moving = false;
                if (primaryEnd < 0) primaryEnd = i;
            }
        }
        if (primaryEnd < 0) primaryEnd = b;
        double dx = px[b] - px[on], dy = py[b] - py[on];
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 1) return null;
        // How far along the line to the target the first movement got (1 = all the way).
        double ex = px[primaryEnd] - px[on], ey = py[primaryEnd] - py[on];
        double extent = (ex * dx + ey * dy) / (dist * dist);
        // Overshoot: at some point the crosshair went past the target along that line before coming back.
        double furthest = 0;
        for (int i = on; i <= b; i++) furthest = Math.Max(furthest, ((px[i] - px[on]) * dx + (py[i] - py[on]) * dy) / (dist * dist));
        bool overshot = furthest > 1.08;
        // Last time it was moving before the click.
        int still = b;
        while (still > on && speed[still] < vEnd) still--;
        return new Reach((on - a) * Bin, extent, Math.Max(1, subs), (b - primaryEnd) * Bin, (b - still) * Bin, Max(speed, on, b), overshot);
    }

    // ───────── mouse: tracking ─────────

    static void Tracking(RunDetail run, MouseTrace mouse, double[] speed, double[] mouseX, double[] mouseY, Dictionary<string, double> m, List<AimFinding> f)
    {
        int n = speed.Length;
        // Only while firing: that's when you're actually tracking.
        var firing = new bool[n];
        int ri = 0;
        foreach (var c in mouse.Clicks)
        {
            while (ri < mouse.Releases.Count && mouse.Releases[ri] < c) ri++;
            double up = ri < mouse.Releases.Count ? mouse.Releases[ri] : n * Bin;
            for (int i = Step(c, n); i <= Step(up, n); i++) firing[i] = true;
        }
        var on = Enumerable.Range(0, n).Where(i => firing[i]).ToList();
        if (on.Count * Bin < 10) return;
        double typical = Median(on.Select(i => speed[i]).ToList());
        if (typical <= 0) return;

        // Stop-and-go: the crosshair stalls (under 15% of your usual tracking speed for at least 40 ms) and then carries on
        // the same way. Stopping to turn with a target that changed direction isn't counted: that's reading the strafe.
        int stops = 0, entered = 0;
        bool low = false;
        int minStall = (int)(0.04 / Bin), look = (int)(0.04 / Bin);
        foreach (var i in on)
        {
            bool now = speed[i] < typical * 0.15;
            if (now && !low) entered = i;
            if (!now && low && i - entered >= minStall)
            {
                double bx = mouseX[entered] - mouseX[Math.Max(0, entered - look)], by = mouseY[entered] - mouseY[Math.Max(0, entered - look)];
                double ax = mouseX[Math.Min(n - 1, i + look)] - mouseX[i], ay = mouseY[Math.Min(n - 1, i + look)] - mouseY[i];
                if (bx * ax + by * ay > 0) stops++;
            }
            low = now;
        }
        double stopsPerSec = stops / (on.Count * Bin);
        m["stopsPerSecond"] = stopsPerSec;

        // Shakiness: how much of the movement is fast back-and-forth (6 to 14 times a second, where a tense hand's
        // tremor sits) rather than the smooth following of a target (a few times a second at most).
        double jitter = Jitter(mouse, on.Select(i => i * Bin).ToList());
        m["jitter"] = jitter;

        // Stalls also look like shaking to the frequency count, so shaking only stands on its own when stalls don't explain it.
        if (jitter > 0.22 && stopsPerSec <= 1.4)
            f.Add(new("tension", "Your tracking is shaky", P("About {0} of your movement while tracking is fast back-and-forth shaking.", Pct(jitter)),
                "Usually too much grip. Bind shoot to the spacebar for one run to feel how light the mouse should be, and spend 5 to 10 minutes a day playing only to stay relaxed.", jitter + 0.1));
        if (stopsPerSec > 1.4)
            f.Add(new("stop-go", "You track in stops and starts", P("Your crosshair nearly stops about {0} times a second while you track.", stopsPerSec.ToString("0.#", CultureInfo.CurrentCulture)),
                "Follow the target in one smooth motion and match its speed instead of catching up in steps. A good drill: in free play, set Timescale to 0.5, hold your accuracy, then raise it a little at a time.", Math.Min(0.8, stopsPerSec / 3)));
    }

    /// <summary>Share of horizontal velocity power between 6 and 14 Hz, against 0.5 to 14 Hz, over 1-second windows while firing.</summary>
    internal static double Jitter(MouseTrace t, List<double> firingTimes)
    {
        const double step = 0.002; // 500 samples a second
        if (firingTimes.Count == 0) return 0;
        double end = firingTimes[^1] + Bin;
        int n = (int)(end / step) + 1;
        var v = new double[n];
        for (int i = 0; i < t.T.Count; i++)
        {
            int b = (int)(t.T[i] / step);
            if (b >= 0 && b < n) v[b] += t.Dx[i];
        }
        var firing = new bool[n];
        foreach (var ft in firingTimes) for (int b = (int)(ft / step); b < Math.Min(n, (int)((ft + Bin) / step) + 1); b++) firing[b] = true;
        double high = 0, all = 0;
        int win = 500;
        for (int s = 0; s + win <= n; s += win)
        {
            int count = 0;
            for (int i = s; i < s + win; i++) if (firing[i]) count++;
            if (count < win * 0.9) continue;
            double mean = 0;
            for (int i = s; i < s + win; i++) mean += v[i];
            mean /= win;
            for (int k = 1; k <= 14; k++) // 1 Hz steps (a 1-second window)
            {
                double re = 0, im = 0;
                for (int i = 0; i < win; i++)
                {
                    double x = v[s + i] - mean, a = 2 * Math.PI * k * i / win;
                    re += x * Math.Cos(a); im -= x * Math.Sin(a);
                }
                double p = re * re + im * im;
                all += p;
                if (k >= 6) high += p;
            }
        }
        return all > 0 ? high / all : 0;
    }

    // ───────── patterns across runs ─────────

    /// <summary>Findings that come up in at least half of the recent reviews (3 or more), most common first.</summary>
    public static List<(AimFinding Finding, int Runs, int Of)> Patterns(IReadOnlyList<AimReview> recent)
    {
        var list = new List<(AimFinding, int, int)>();
        if (recent.Count < 3) return list;
        foreach (var g in recent.SelectMany(r => r.Findings).GroupBy(x => x.Id))
        {
            int runs = recent.Count(r => r.Findings.Any(x => x.Id == g.Key));
            if (runs >= 3 && runs * 2 >= recent.Count) list.Add((g.First(), runs, recent.Count));
        }
        return list.OrderByDescending(x => x.Item2).ToList();
    }

    // ───────── helpers ─────────

    static string Cm(RunDetail run) => run.Cm360 is double cm && cm < 20
        ? P("Yours is about {0} cm for a full turn, faster than the 25 to 35 cm most aimers use.", Math.Round(cm))
        : null;

    static string Pct(double v) => v.ToString("0%", CultureInfo.CurrentCulture);
    static string P(string format, params object[] args) => Pulse.Ui.Loc.F(format, args);

    static double Max(double[] a, int from, int to)
    {
        double m = 0;
        for (int i = Math.Max(0, from); i <= Math.Min(a.Length - 1, to); i++) m = Math.Max(m, a[i]);
        return m;
    }

    internal static double Median(List<double> v)
    {
        if (v.Count == 0) return 0;
        var s = v.OrderBy(x => x).ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    static double Percentile(double[] v, double p)
    {
        var s = v.Where(x => x > 0).OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s[Math.Min(s.Count - 1, (int)(p * s.Count))];
    }
}
