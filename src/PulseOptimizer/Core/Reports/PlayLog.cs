using System.Text.Json;
using Microsoft.Win32;

namespace Pulse.Core.Reports;

/// <summary>One time you played a game: how long, how smooth, and on which driver and Windows build.</summary>
public sealed class PlaySession
{
    public string Game { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    /// <summary>Frames counted while FPS tracking was on (0 when it was off or PresentMon wasn't available).</summary>
    public long Frames { get; set; }
    /// <summary>Seconds the frames cover.</summary>
    public double FrameSeconds { get; set; }
    public double AvgFps { get; set; }
    /// <summary>The average of the slowest 1% of frames, as FPS.</summary>
    public double Low1 { get; set; }
    public string Driver { get; set; } = "";
    public string Windows { get; set; } = "";

    /// <summary>Hitches: frames that took far longer than the ones around them (see <see cref="FrameTally.Stutters"/>).</summary>
    public int Stutters { get; set; }
    /// <summary>Hitches were counted (sessions from before Pulse counted them have none to show).</summary>
    public bool HitchesCounted { get; set; }
    /// <summary>Programs besides the game that used the most processor while it ran, like "Discord 6%" (share of the whole processor).</summary>
    public List<string> Busy { get; set; } = new();
    /// <summary>Boost while you play was on for this game.</summary>
    public bool Boosted { get; set; }

    /// <summary>
    /// How long frames took through the session: one average (ms) per stretch of play, at most 240 points, oldest
    /// first. Drawn as the frame-time line on Home. Empty for sessions recorded before 0.8.7.
    /// </summary>
    public List<float> FrameTimeline { get; set; } = new();
    public double Minutes => (End - Start).TotalMinutes;
    public bool HasFps => Frames > 600 && FrameSeconds > 60;
    /// <summary>Hitches per 10 minutes of play.</summary>
    public double StuttersPer10 => FrameSeconds > 0 ? Stutters / (FrameSeconds / 600) : 0;
}

public sealed class ReportState
{
    /// <summary>Count play time (on by default; only which game and for how long).</summary>
    public bool TrackPlay { get; set; } = true;
    /// <summary>Also count FPS while you play, for the report (uses the same frame counter as the overlay).</summary>
    public bool TrackFps { get; set; } = true;
    public List<PlaySession> Sessions { get; set; } = new();
    /// <summary>Tell me when a new graphics driver is out.</summary>
    public bool DriverAlerts { get; set; } = true;
    public string SkippedDriver { get; set; } = "";
    public DateTime LastDriverCheck { get; set; }
    public string LatestDriver { get; set; } = "";
    public DateTime LatestDriverDate { get; set; }
    /// <summary>The Monday of the last week whose report was announced.</summary>
    public DateTime AnnouncedWeek { get; set; }
    /// <summary>A short summary (FPS, hitches, against your last games) when a game closes.</summary>
    public bool SummaryAfterGame { get; set; } = true;
}

/// <summary>
/// Counts frames as they come in and keeps a histogram (half-millisecond steps), so a whole session's average and
/// 1% low can be worked out without keeping every frame.
/// </summary>
public sealed class FrameTally
{
    readonly object _gate = new();
    readonly int[] _bins = new int[2001];
    long _count;
    double _sumMs;

    /// <summary>
    /// Frames over this long are pauses, not stutter: loading screens, alt-tabbing out, a match ending, the game's
    /// window minimized. Counting them made the 1% low tiny (7 FPS in a game that ran at 130) and every session "Choppy".
    /// </summary>
    public const double PauseMs = 250;

    // The timeline: frames are averaged over a stretch of play (15 s at first); when 240 points are full, pairs are
    // merged and the stretch doubles, so a session of any length fits in 240 points.
    public const int TimelinePoints = 240;
    readonly List<float> _timeline = new();
    double _stretchMs = 15000, _bucketMs;
    long _bucketFrames;

    public void Add(double ms)
    {
        if (ms <= 0 || ms >= PauseMs) return;
        lock (_gate)
        {
            _count++;
            _sumMs += ms;
            _bins[Math.Min(_bins.Length - 1, (int)(ms * 2))]++;
            _bucketMs += ms;
            _bucketFrames++;
            if (_bucketMs >= _stretchMs) CloseBucket();
        }
    }

    void CloseBucket()
    {
        if (_bucketFrames == 0) return;
        _timeline.Add((float)Math.Round(_bucketMs / _bucketFrames, 2));
        _bucketMs = 0; _bucketFrames = 0;
        if (_timeline.Count >= TimelinePoints)
        {
            var merged = new List<float>(TimelinePoints / 2);
            for (int i = 0; i + 1 < _timeline.Count; i += 2) merged.Add((float)Math.Round((_timeline[i] + _timeline[i + 1]) / 2, 2));
            _timeline.Clear();
            _timeline.AddRange(merged);
            _stretchMs *= 2;
        }
    }

    /// <summary>The frame-time line so far (average ms per stretch of play), including the stretch in progress.</summary>
    public List<float> Timeline()
    {
        lock (_gate)
        {
            var list = new List<float>(_timeline);
            if (_bucketFrames > 0 && _bucketMs >= _stretchMs / 4) list.Add((float)Math.Round(_bucketMs / _bucketFrames, 2));
            return list;
        }
    }

    public (long Frames, double Seconds, double AvgFps, double Low1) Result()
    {
        lock (_gate)
        {
            if (_count == 0) return (0, 0, 0, 0);
            // 1% low as reviewers (and PresentMon, CapFrameX) report it: the frame rate of the 99th-percentile frame
            // time, so a handful of one-off spikes can't drag it to single digits.
            long want = Math.Max(1, _count / 100), seen = 0;
            int bin = 0;
            for (int i = _bins.Length - 1; i >= 0; i--) { seen += _bins[i]; if (seen >= want) { bin = i; break; } }
            double p99 = Math.Max((bin + 0.5) / 2.0, 0.25);
            return (_count, _sumMs / 1000, 1000.0 * _count / _sumMs, 1000.0 / p99);
        }
    }

    /// <summary>
    /// Hitches: frames over 2.5 times the typical (median) frame and at least 25 ms, so a game at 140 FPS counts a
    /// frame that dropped to 40 FPS or worse. Those are what you feel as stutter; a steady low frame rate isn't counted.
    /// </summary>
    public int Stutters()
    {
        lock (_gate)
        {
            if (_count == 0) return 0;
            long half = _count / 2, seen = 0;
            int medianBin = 0;
            for (int i = 0; i < _bins.Length; i++) { seen += _bins[i]; if (seen > half) { medianBin = i; break; } }
            double median = (medianBin + 0.5) / 2.0;
            double limit = Math.Max(2.5 * median, 25);
            long n = 0;
            for (int i = (int)Math.Ceiling(limit * 2); i < _bins.Length; i++) n += _bins[i];
            return (int)Math.Min(n, int.MaxValue);
        }
    }
}

/// <summary>
/// Which other programs used the processor while a game ran: a reading every minute of each program's processor time
/// (Windows' own counters, the same as Task Manager), added up for the session.
/// </summary>
public sealed class BackgroundUse
{
    readonly int _gamePid;
    readonly Dictionary<int, (string Name, TimeSpan Cpu)> _last = new();
    readonly Dictionary<string, double> _seconds = new(StringComparer.OrdinalIgnoreCase);
    double _wall;
    DateTime _at = DateTime.MinValue;

    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System", "Registry", "Memory Compression", "Secure System", "PulseOptimizer", "Pulse", "Vanta", "PresentMon" };

    public BackgroundUse(int gamePid) => _gamePid = gamePid;

    /// <summary>Takes a reading (call about once a minute, off the UI thread).</summary>
    public void Sample()
    {
        var now = DateTime.UtcNow;
        var seen = new Dictionary<int, (string, TimeSpan)>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == _gamePid || p.Id == Environment.ProcessId || Skip.Contains(p.ProcessName) || p.ProcessName.StartsWith("PresentMon", StringComparison.OrdinalIgnoreCase)) continue;
                    seen[p.Id] = (p.ProcessName, p.TotalProcessorTime);
                }
                catch { } // protected processes can't be read; that's fine
            }
        }
        if (_at != DateTime.MinValue)
        {
            _wall += (now - _at).TotalSeconds;
            foreach (var (pid, (name, cpu)) in seen)
                if (_last.TryGetValue(pid, out var before) && before.Name == name && cpu > before.Cpu)
                    _seconds[name] = _seconds.GetValueOrDefault(name) + (cpu - before.Cpu).TotalSeconds;
        }
        _last.Clear();
        foreach (var kv in seen) _last[kv.Key] = kv.Value;
        _at = now;
    }

    /// <summary>Programs that used at least <paramref name="share"/> of the whole processor so far (names only).</summary>
    public List<string> BusyNames(double share = 0.01)
    {
        if (_wall <= 0) return new();
        double capacity = _wall * Environment.ProcessorCount;
        return _seconds.Where(kv => kv.Value / capacity >= share).Select(kv => kv.Key).ToList();
    }

    /// <summary>The busiest programs as "Name 6%" (share of the whole processor), only those over 2%.</summary>
    public List<string> Top(int n = 3)
    {
        if (_wall <= 0) return new();
        double capacity = _wall * Environment.ProcessorCount;
        return Top(_seconds, capacity, n);
    }

    public static List<string> Top(Dictionary<string, double> seconds, double capacity, int n) =>
        seconds.Select(kv => (kv.Key, Share: kv.Value / capacity)).Where(x => x.Share >= 0.02)
            .OrderByDescending(x => x.Share).Take(n).Select(x => $"{x.Key} {Math.Round(x.Share * 100)}%").ToList();
}

/// <summary>Play sessions for the weekly report (kept in Pulse's settings, 13 weeks back).</summary>
public static class PlayLog
{
    static ReportState S => TweakEngine.State.Report ??= new ReportState();

    public static void Add(PlaySession p)
    {
        if (p == null || p.Minutes < 2) return;
        lock (S)
        {
            // A game that restarted within two minutes is the same sitting.
            var last = S.Sessions.LastOrDefault(x => x.Game == p.Game);
            if (last != null && (p.Start - last.End).TotalMinutes is >= 0 and < 2 && last.Driver == p.Driver)
            {
                long frames = last.Frames + p.Frames;
                double secs = last.FrameSeconds + p.FrameSeconds;
                if (frames > 0 && secs > 0)
                {
                    last.Low1 = (last.Low1 * last.FrameSeconds + p.Low1 * p.FrameSeconds) / secs;
                    last.AvgFps = frames / secs;
                }
                last.Frames = frames; last.FrameSeconds = secs; last.End = p.End;
                last.Stutters += p.Stutters;
                last.HitchesCounted |= p.HitchesCounted;
                foreach (var b in p.Busy) if (!last.Busy.Any(x => x.Split(' ')[0] == b.Split(' ')[0])) last.Busy.Add(b);
            }
            else S.Sessions.Add(p);
            S.Sessions.RemoveAll(x => x.End < DateTime.Now.AddDays(-91));
        }
        TweakEngine.Save();
    }

    // ───────── what driver and Windows a session ran on ─────────

    static (string Name, string Version, DateTime Date, string Vendor)? _gpu;
    static DateTime _gpuAt;

    /// <summary>
    /// The graphics card that games run on and its driver, from Windows' own device list. When a PC has a built-in
    /// and a separate card, the separate (NVIDIA or AMD) one is the one that counts.
    /// </summary>
    public static (string Name, string Version, DateTime Date, string Vendor)? Gpu()
    {
        if (_gpu != null && DateTime.UtcNow - _gpuAt < TimeSpan.FromMinutes(30)) return _gpu;
        var found = new List<(string Name, string Version, DateTime Date, string Vendor)>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null)
                foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
                {
                    using var k = cls.OpenSubKey(sub);
                    var name = k?.GetValue("DriverDesc") as string ?? "";
                    var ver = k?.GetValue("DriverVersion") as string ?? "";
                    if (name.Length == 0 || ver.Length == 0 || name.Contains("Basic", StringComparison.OrdinalIgnoreCase) || name.Contains("Remote", StringComparison.OrdinalIgnoreCase)) continue;
                    DateTime.TryParseExact(k.GetValue("DriverDate") as string ?? "", new[] { "M-d-yyyy", "MM-dd-yyyy" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date);
                    found.Add((name, ver, date, VendorOf(name)));
                }
        }
        catch { }
        _gpu = found.OrderBy(g => g.Vendor switch { "NVIDIA" => 0, "AMD" => 1, "Intel" => 2, _ => 3 }).Select(g => ((string, string, DateTime, string)?)g).FirstOrDefault();
        _gpuAt = DateTime.UtcNow;
        return _gpu;
    }

    public static string VendorOf(string name) =>
        name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" :
        name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD" :
        name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "";

    /// <summary>
    /// The driver version as its maker writes it. NVIDIA's Windows version "32.0.15.8157" is driver 581.57 (the
    /// last five digits); AMD and Intel are shown as Windows lists them.
    /// </summary>
    public static string FriendlyVersion(string windowsVersion, string vendor)
    {
        if (vendor != "NVIDIA") return windowsVersion ?? "";
        var parts = (windowsVersion ?? "").Split('.');
        if (parts.Length < 4) return windowsVersion ?? "";
        var digits = parts[2] + parts[3].PadLeft(4, '0');
        if (digits.Length < 5 || !digits.All(char.IsDigit)) return windowsVersion;
        digits = digits[^5..];
        return $"{digits[..3]}.{digits[3..]}";
    }

    /// <summary>"NVIDIA 581.57", or "" when there's no card to report.</summary>
    public static string DriverLabel()
    {
        var g = Gpu();
        return g is { } x ? $"{(x.Vendor.Length > 0 ? x.Vendor : x.Name)} {FriendlyVersion(x.Version, x.Vendor)}".Trim() : "";
    }

    /// <summary>"Windows 11 24H2 (26100.4351)" style: the build and its update number.</summary>
    public static string WindowsLabel()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = k?.GetValue("CurrentBuild") as string ?? "";
            var ubr = k?.GetValue("UBR") is int u ? u : 0;
            var disp = k?.GetValue("DisplayVersion") as string ?? "";
            return $"{(int.TryParse(build, out var b) && b >= 22000 ? "Windows 11" : "Windows 10")} {disp} ({build}.{ubr})".Replace("  ", " ");
        }
        catch { return ""; }
    }

    // ───────── the weekly report ─────────

    public sealed record GameWeek(string Game, double Hours, int Sessions, double AvgFps, double Low1, double PrevAvgFps, double PrevLow1);

    public sealed record Change(string Game, string What, string From, string To, double FpsBefore, double FpsAfter, double LowBefore, double LowAfter, int SessionsAfter)
    {
        public double FpsChange => FpsBefore > 0 ? (FpsAfter - FpsBefore) / FpsBefore : 0;
        public double LowChange => LowBefore > 0 ? (LowAfter - LowBefore) / LowBefore : 0;
        /// <summary>Worse by 8% or more on average, or 12% or more on 1% lows.</summary>
        public bool Worse => FpsChange <= -0.08 || LowChange <= -0.12;
        public bool Better => FpsChange >= 0.08 || LowChange >= 0.12;
    }

    public static DateTime WeekStart(DateTime d)
    {
        int diff = ((int)d.DayOfWeek + 6) % 7; // Monday
        return d.Date.AddDays(-diff);
    }

    static (double Avg, double Low) Fps(IEnumerable<PlaySession> s)
    {
        var l = s.Where(x => x.HasFps).ToList();
        double secs = l.Sum(x => x.FrameSeconds);
        if (secs <= 0) return (0, 0);
        return (l.Sum(x => x.Frames) / secs, l.Sum(x => x.Low1 * x.FrameSeconds) / secs);
    }

    /// <summary>Each game you played in the week starting <paramref name="monday"/>, most played first, against the week before.</summary>
    public static List<GameWeek> Week(IEnumerable<PlaySession> all, DateTime monday)
    {
        var list = all.ToList();
        var week = list.Where(s => s.Start >= monday && s.Start < monday.AddDays(7)).ToList();
        var prev = list.Where(s => s.Start >= monday.AddDays(-7) && s.Start < monday).ToList();
        return week.GroupBy(s => s.Game).Select(g =>
        {
            var (a, l) = Fps(g);
            var (pa, pl) = Fps(prev.Where(p => p.Game == g.Key));
            return new GameWeek(g.Key, g.Sum(s => s.Minutes) / 60, g.Count(), a, l, pa, pl);
        }).OrderByDescending(g => g.Hours).ToList();
    }

    /// <summary>
    /// For each game: the newest driver or Windows change, and how FPS compares in the sessions on either side of
    /// it (at least two with FPS on each side, 10 minutes or longer).
    /// </summary>
    public static List<Change> Changes(IEnumerable<PlaySession> all)
    {
        var result = new List<Change>();
        foreach (var g in all.Where(s => s.HasFps && s.Minutes >= 10).GroupBy(s => s.Game))
        {
            var s = g.OrderBy(x => x.Start).ToList();
            for (int i = s.Count - 1; i >= 1; i--)
            {
                bool drv = s[i].Driver != s[i - 1].Driver, win = s[i].Windows != s[i - 1].Windows;
                if (!drv && !win) continue;
                var after = s.Skip(i).TakeWhile(x => x.Driver == s[i].Driver && x.Windows == s[i].Windows).ToList();
                var before = s.Take(i).Reverse().TakeWhile(x => x.Driver == s[i - 1].Driver && x.Windows == s[i - 1].Windows).Take(5).ToList();
                if (after.Count >= 2 && before.Count >= 2)
                {
                    var (ba, bl) = Fps(before);
                    var (aa, al) = Fps(after);
                    result.Add(new Change(g.Key, drv ? "driver" : "Windows", drv ? s[i - 1].Driver : s[i - 1].Windows, drv ? s[i].Driver : s[i].Windows, ba, aa, bl, al, after.Count));
                }
                break;
            }
        }
        return result;
    }

    /// <summary>
    /// For each game: the sessions right before you last applied tweaks in Pulse against the ones after, so you can see
    /// whether they helped in your real games. Needs at least two sessions on each side (10 minutes or longer).
    /// </summary>
    public static List<Change> TweakEffects(IEnumerable<PlaySession> all, IEnumerable<DateTime> applied)
    {
        var times = applied.OrderBy(t => t).ToList();
        var result = new List<Change>();
        if (times.Count == 0) return result;
        foreach (var g in all.Where(s => s.HasFps && s.Minutes >= 10).GroupBy(s => s.Game))
        {
            var s = g.OrderBy(x => x.Start).ToList();
            // Tweaks applied within 12 hours of each other are one change, dated by the first of them.
            var changes = new List<DateTime>();
            for (int k = 0; k < times.Count; k++) if (k == 0 || (times[k] - times[k - 1]).TotalHours >= 12) changes.Add(times[k]);
            // The newest change with games on both sides of it (the games after it stop at the next change).
            for (int c = changes.Count - 1; c >= 0; c--)
            {
                var when = changes[c];
                var until = c + 1 < changes.Count ? changes[c + 1] : DateTime.MaxValue;
                var after = s.Where(x => x.Start >= when && x.End <= until).ToList();
                var before = s.Where(x => x.End <= when).Reverse().Take(5).ToList();
                if (after.Count < 2 || before.Count < 2) continue;
                var (ba, bl) = Fps(before);
                var (aa, al) = Fps(after.Take(10));
                result.Add(new Change(g.Key, "tweaks", when.ToString("d", System.Globalization.CultureInfo.CurrentCulture), "", ba, aa, bl, al, after.Count));
                break;
            }
        }
        return result;
    }

    /// <summary>The notification when a game closes: a title and one or two lines, or null when there's too little to say.</summary>
    public static (string Title, string Text)? Summary(PlaySession s, IEnumerable<PlaySession> earlier, Func<string, string> t, Func<string, object[], string> f)
    {
        if (!s.HasFps || s.Minutes < 5) return null;
        var title = f("{0}, {1} min", new object[] { s.Game, Math.Round(s.Minutes) });
        var line = s.HitchesCounted
            ? f("{0} FPS average, {1} at the 1% low, {2} hitches.", new object[] { Math.Round(s.AvgFps), Math.Round(s.Low1), s.Stutters })
            : f("{0} FPS average, {1} at the 1% low.", new object[] { Math.Round(s.AvgFps), Math.Round(s.Low1) });
        var prev = earlier.Where(x => x.Game == s.Game && x.HasFps && x.Minutes >= 5 && x.Start < s.Start).OrderByDescending(x => x.Start).Take(5).ToList();
        if (prev.Count >= 2)
        {
            var (_, pl) = Fps(prev);
            double change = pl > 0 ? (s.Low1 - pl) / pl : 0;
            line += " " + (change >= 0.10 ? f("Smoother than your last games ({0}% better 1% lows).", new object[] { Math.Round(change * 100) })
                : change <= -0.10 ? f("Rougher than your last games ({0}% lower 1% lows).", new object[] { Math.Round(-change * 100) })
                : t("About the same as your last games."));
        }
        if (s.Busy.Count > 0) line += " " + f("Busy in the background: {0}.", new object[] { string.Join(", ", s.Busy) });
        return (title, line);
    }

    public sealed record BoostResult(string Game, int With, int Without, double HitchesWith, double HitchesWithout, double LowWith, double LowWithout)
    {
        public double HitchChange => HitchesWithout > 0 ? (HitchesWith - HitchesWithout) / HitchesWithout : 0;
    }

    /// <summary>
    /// For each game: hitches per 10 minutes and 1% lows in games with Boost on against games without it (the last
    /// 10 of each, 10 minutes or longer, with hitches counted). Needs two of each.
    /// </summary>
    public static List<BoostResult> BoostEffect(IEnumerable<PlaySession> all)
    {
        var list = new List<BoostResult>();
        foreach (var g in all.Where(s => s.HasFps && s.HitchesCounted && s.Minutes >= 10).GroupBy(s => s.Game))
        {
            var on = g.Where(s => s.Boosted).OrderByDescending(s => s.Start).Take(10).ToList();
            var off = g.Where(s => !s.Boosted).OrderByDescending(s => s.Start).Take(10).ToList();
            if (on.Count < 2 || off.Count < 2) continue;
            static double Per10(List<PlaySession> l) => l.Sum(s => (double)s.Stutters) / (l.Sum(s => s.FrameSeconds) / 600);
            list.Add(new BoostResult(g.Key, on.Count, off.Count, Per10(on), Per10(off), Fps(on).Low, Fps(off).Low));
        }
        return list;
    }
}
