using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Pulse.Core.Aim;

/// <summary>One finished run in an aim trainer.</summary>
public record AimRun(string Trainer, string Key, string Scenario, DateTime WhenUtc, double Score, double Accuracy, double Minutes, double ShotsPerKill = 0);

public class AimSettings
{
    /// <summary>KovaaK's stats folder, when it isn't in a Steam library Pulse can find.</summary>
    public string KovaaksStats { get; set; }
    /// <summary>Read the mouse while KovaaK's is in front, so the coach can see how you move (on by default; stays on this PC).</summary>
    public bool ReadMouse { get; set; } = true;
    /// <summary>Offer a KovaaK's warm-up when a shooter starts (at most every 3 hours, and not if you just trained).</summary>
    public bool WarmupPrompt { get; set; } = true;
    /// <summary>The playlist the warm-up offers (a KovaaK's share code) and its name.</summary>
    public string WarmupCode { get; set; } = "KovaaKsRevolvingFlyDoor";
    public string WarmupName { get; set; } = "kaajak's warm-up";
    public DateTime LastWarmupPromptUtc { get; set; }
}

/// <summary>
/// KovaaK's writes one CSV per finished challenge to FPSAimTrainer\stats, named
/// "&lt;scenario&gt; - Challenge - yyyy.MM.dd-HH.mm.ss Stats.csv" (the time it ended, local). Pulse only reads them.
/// </summary>
public static class KovaaksStats
{
    public const string Trainer = "KovaaK's";
    static readonly Regex FileName = new(@"^(?<name>.+) - Challenge - (?<date>\d{4}\.\d\d\.\d\d-\d\d\.\d\d\.\d\d) Stats\.csv$", RegexOptions.Compiled);

    /// <summary>The stats folder: the one picked in Pulse, or KovaaK's in any Steam library.</summary>
    public static string Folder(AimSettings s)
    {
        if (!string.IsNullOrEmpty(s?.KovaaksStats) && Directory.Exists(s.KovaaksStats)) return s.KovaaksStats;
        foreach (var lib in SteamLibraries())
        {
            var dir = Path.Combine(lib, "common", "FPSAimTrainer", "FPSAimTrainer", "stats");
            if (Directory.Exists(dir)) return dir;
        }
        return null;
    }

    internal static IEnumerable<string> SteamLibraries()
    {
        var libs = new List<string>();
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
            {
                var root = steam.Replace('/', '\\');
                libs.Add(Path.Combine(root, "steamapps"));
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
            }
        }
        catch { }
        libs.Add(@"C:\Program Files (x86)\Steam\steamapps");
        return libs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }

    /// <summary>
    /// One run from its file name and text, or null for anything that isn't a fair challenge run: free play, a slowed-down
    /// or bigger-target practice run (Avg Time Dilation or Avg Target Scale not 1), or a file Pulse can't read.
    /// </summary>
    public static AimRun Parse(string fileName, string text)
    {
        var m = FileName.Match(Path.GetFileName(fileName));
        if (!m.Success) return null;
        if (!DateTime.TryParseExact(m.Groups["date"].Value, "yyyy.MM.dd-HH.mm.ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var end)) return null;
        var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            int colon = line.IndexOf(":,", StringComparison.Ordinal);
            if (colon > 0) info.TryAdd(line[..colon].Trim(), line[(colon + 2)..].Trim());
        }
        double Num(string key, double fallback = double.NaN) =>
            info.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;
        double score = Num("Score");
        if (double.IsNaN(score)) return null;
        if (Math.Abs(Num("Avg Time Dilation", 1) - 1) > 0.001 || Math.Abs(Num("Avg Target Scale", 1) - 1) > 0.001) return null;
        double hits = Num("Hit Count", 0), misses = Num("Miss Count", 0);
        double acc = hits + misses > 0 ? hits / (hits + misses) : double.NaN;
        double minutes = 1;
        if (info.TryGetValue("Challenge Start", out var st) && TimeSpan.TryParse(st.Split('.')[0], CultureInfo.InvariantCulture, out var start))
        {
            var began = end.Date + start;
            if (began > end) began = began.AddDays(-1); // started before midnight
            minutes = Math.Clamp((end - began).TotalMinutes, 0.1, 30);
        }
        var name = info.TryGetValue("Scenario", out var sc) && sc.Length > 0 ? sc : m.Groups["name"].Value.Trim();
        double kills = Num("Kills", 0);
        return new AimRun(Trainer, "k:" + name.ToLowerInvariant(), name, end.ToUniversalTime(), score, acc, minutes, kills > 0 ? (hits + misses) / kills : 0);
    }

    static readonly Dictionary<string, AimRun> Cache = new(StringComparer.OrdinalIgnoreCase); // a run's file never changes
    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase);

    public static List<AimRun> Load(string folder)
    {
        var runs = new List<AimRun>();
        if (folder == null || !Directory.Exists(folder)) return runs;
        foreach (var f in Directory.EnumerateFiles(folder, "* Stats.csv"))
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(f, out var had)) { runs.Add(had); continue; }
                if (Skipped.Contains(f)) continue;
            }
            AimRun run = null;
            try { run = Parse(f, File.ReadAllText(f)); } catch { }
            lock (Cache) { if (run != null) Cache[f] = run; else Skipped.Add(f); }
            if (run != null) runs.Add(run);
        }
        return runs;
    }
}

/// <summary>
/// Aim Lab keeps every play in a SQLite database (Klutch.bytes) under AppData\LocalLow\Statespace\aimlab_tb. Pulse copies it
/// and reads the copy with Windows' own SQLite (winsqlite3.dll), so nothing is installed and Aim Lab's file is never opened for writing.
/// </summary>
public static class AimLabStats
{
    public const string Trainer = "Aim Lab";

    public static string Database()
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Statespace", "aimlab_tb");
            if (!Directory.Exists(root)) return null;
            var files = new List<string>();
            var users = Path.Combine(root, "Users");
            if (Directory.Exists(users))
                foreach (var u in Directory.GetDirectories(users))
                {
                    var f = Path.Combine(u, "LocalDB", "Klutch.bytes");
                    if (File.Exists(f)) files.Add(f);
                }
            var old = Path.Combine(root, "UserDefault", "LocalDB", "klutch.bytes");
            if (File.Exists(old)) files.Add(old);
            // The signed-in player's file is the big one that changes; the default profile's stays nearly empty.
            return files.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>"CsLevel.VT Empyrean.VT 1w4ts.R1WXON" (custom task: creator, first 8 letters of the name, id) to "VT 1w4ts"; "gridshot" to "Gridshot".</summary>
    public static string Name(string taskName)
    {
        if (string.IsNullOrWhiteSpace(taskName)) return "?";
        var parts = taskName.Split('.');
        if (parts.Length >= 4 && parts[0] == "CsLevel") return string.Join(".", parts[2..^1]).Trim();
        return char.ToUpperInvariant(taskName[0]) + taskName[1..];
    }

    public static List<AimRun> Load(string db)
    {
        var runs = new List<AimRun>();
        if (db == null || !File.Exists(db)) return runs;
        var copy = Path.Combine(Path.GetTempPath(), "pulse-aimlab-" + Environment.ProcessId + ".db");
        try
        {
            File.Copy(db, copy, overwrite: true);
            foreach (var row in Sqlite.Rows(copy, "SELECT createDate, taskName, score, mode, performance, startedAt, endedAt FROM TaskData"))
            {
                if (!DateTime.TryParse(row[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when)) continue;
                if (!double.TryParse(row[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var score)) continue;
                double acc = double.NaN;
                try
                {
                    using var perf = JsonDocument.Parse(row[4] ?? "{}");
                    if (perf.RootElement.TryGetProperty("accTotal", out var a) && a.TryGetDouble(out var v)) acc = v / 100;
                }
                catch { }
                double minutes = 1;
                if (DateTime.TryParse(row[5], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var s0) &&
                    DateTime.TryParse(row[6], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var s1) && s1 > s0)
                    minutes = Math.Min((s1 - s0).TotalMinutes, 30);
                // The same task in another mode scores on another scale, so each mode is its own line.
                runs.Add(new AimRun(Trainer, $"a:{row[1]?.ToLowerInvariant()}|{row[3]}", Name(row[1]), when, score, acc, minutes));
            }
        }
        catch { }
        finally { try { File.Delete(copy); } catch { } }
        return runs;
    }

    /// <summary>Just enough of SQLite to read rows, through the copy Windows ships (System32\winsqlite3.dll).</summary>
    static class Sqlite
    {
        const int ReadOnly = 1, Row = 100;
        [DllImport("winsqlite3", EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.StdCall)] static extern int Open(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_prepare_v2", CallingConvention = CallingConvention.StdCall)] static extern int Prepare(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_step", CallingConvention = CallingConvention.StdCall)] static extern int Step(IntPtr stmt);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_column_count", CallingConvention = CallingConvention.StdCall)] static extern int Columns(IntPtr stmt);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_column_text", CallingConvention = CallingConvention.StdCall)] static extern IntPtr Text(IntPtr stmt, int col);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_finalize", CallingConvention = CallingConvention.StdCall)] static extern int Finalize(IntPtr stmt);
        [DllImport("winsqlite3", EntryPoint = "sqlite3_close_v2", CallingConvention = CallingConvention.StdCall)] static extern int Close(IntPtr db);

        static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

        public static IEnumerable<string[]> Rows(string file, string sql)
        {
            var list = new List<string[]>();
            if (Open(Z(file), out var db, ReadOnly, IntPtr.Zero) != 0) { Close(db); return list; }
            try
            {
                if (Prepare(db, Z(sql), -1, out var stmt, IntPtr.Zero) != 0) return list;
                try
                {
                    int n = Columns(stmt);
                    while (Step(stmt) == Row)
                    {
                        var row = new string[n];
                        for (int i = 0; i < n; i++) row[i] = Marshal.PtrToStringUTF8(Text(stmt, i));
                        list.Add(row);
                    }
                }
                finally { Finalize(stmt); }
            }
            finally { Close(db); }
            return list;
        }
    }
}

/// <summary>How one scenario is going.</summary>
public record ScenarioProgress(string Trainer, string Key, string Scenario, int Runs, double Best, double Recent, double RecentWorst,
    double Earlier, DateTime LastUtc, IReadOnlyList<double> Scores, VoltaicTarget Target)
{
    /// <summary>Recent average against the average two weeks earlier (null when there isn't enough to compare).</summary>
    public double? Change => Earlier > 0 && Runs >= 6 ? (Recent - Earlier) / Earlier : null;
}

/// <summary>Where a best score sits on Voltaic's Novice ranks, and the next one.</summary>
public record VoltaicTarget(string Rank, string NextRank, double Next);

public static class AimProgress
{
    /// <summary>How many recent runs make the "now" average: one or two runs swing too much to read a trend from.</summary>
    public const int Window = 5;

    public static List<ScenarioProgress> Scenarios(IEnumerable<AimRun> runs, DateTime nowUtc, int days = 60)
    {
        var since = nowUtc.AddDays(-days);
        var list = new List<ScenarioProgress>();
        foreach (var g in runs.GroupBy(r => r.Key))
        {
            var all = g.OrderBy(r => r.WhenUtc).ToList();
            if (all[^1].WhenUtc < since) continue;
            var recent = all.TakeLast(Window).ToList();
            // "Before": the runs from two weeks before the latest ones, or else the first few ever.
            var cut = recent[0].WhenUtc.AddDays(-14);
            var earlier = all.Where(r => r.WhenUtc <= cut).TakeLast(Window).ToList();
            if (earlier.Count == 0 && all.Count >= Window * 2) earlier = all.Take(Window).ToList();
            double best = all.Max(r => r.Score);
            list.Add(new ScenarioProgress(all[0].Trainer, g.Key, all[^1].Scenario, all.Count, best,
                recent.Average(r => r.Score), recent.Min(r => r.Score), earlier.Count > 0 ? earlier.Average(r => r.Score) : 0,
                all[^1].WhenUtc, all.TakeLast(30).Select(r => r.Score).ToList(), Voltaic.Target(all[^1].Scenario, best)));
        }
        return list.OrderByDescending(p => p.LastUtc).ToList();
    }

    /// <summary>This week (last 7 days): days trained, runs and minutes.</summary>
    public static (int Days, int Runs, double Minutes) Week(IEnumerable<AimRun> runs, DateTime nowUtc)
    {
        var week = runs.Where(r => r.WhenUtc > nowUtc.AddDays(-7)).ToList();
        return (week.Select(r => r.WhenUtc.ToLocalTime().Date).Distinct().Count(), week.Count, week.Sum(r => r.Minutes));
    }

    /// <summary>Days in a row with at least one run, counting today or yesterday as the latest.</summary>
    public static int Streak(IEnumerable<AimRun> runs, DateTime today)
    {
        var days = runs.Select(r => r.WhenUtc.ToLocalTime().Date).ToHashSet();
        var d = days.Contains(today.Date) ? today.Date : today.Date.AddDays(-1);
        int n = 0;
        while (days.Contains(d)) { n++; d = d.AddDays(-1); }
        return n;
    }
}

/// <summary>
/// Voltaic's Season 5.5 Novice ranks for KovaaK's (voltaic.gg/benchmarks/kovaaks_s5_5). Only Novice: Intermediate and
/// Advanced targets were rebalanced in 5.5 and change between updates, so for those Pulse points to Voltaic's own tracker.
/// </summary>
public static class Voltaic
{
    static readonly string[] Ranks = { "Iron", "Bronze", "Silver", "Gold" };

    static readonly Dictionary<string, double[]> Novice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VT Pasu Novice S5"] = new double[] { 555, 660, 745, 800 },
        ["VT Popcorn Novice S5"] = new double[] { 390, 500, 600, 720 },
        ["VT domiClick Novice S5"] = new double[] { 530, 640, 750, 860 },
        ["VT 1w4ts Novice S5"] = new double[] { 820, 915, 1010, 1110 },
        ["VT ww5t Novice S5"] = new double[] { 990, 1090, 1190, 1290 },
        ["VT Frogtagon Novice S5"] = new double[] { 620, 740, 850, 980 },
        ["VT Floating Heads Novice S5"] = new double[] { 375, 460, 540, 640 },
        ["VT PGT Novice S5"] = new double[] { 1900, 2325, 2775, 3050 },
        ["VT Snake Track Novice S5"] = new double[] { 2400, 2750, 3125, 3425 },
        ["VT Aether Novice S5"] = new double[] { 1525, 1900, 2250, 2650 },
        ["VT Air Angelic Novice S5"] = new double[] { 2550, 3000, 3450, 3850 },
        ["VT Ground Novice S5"] = new double[] { 2100, 2500, 2825, 3100 },
        ["VT Raw Control Novice S5"] = new double[] { 2125, 2550, 2975, 3450 },
        ["VT Controlsphere Novice S5"] = new double[] { 1575, 1950, 2400, 2900 },
        ["VT DotTS Novice S5"] = new double[] { 845, 940, 1030, 1090 },
        ["VT voxTS Novice S5"] = new double[] { 750, 860, 950, 1060 },
        ["VT EddieTS Novice S5"] = new double[] { 640, 730, 810, 890 },
        ["VT AvasiveTS Novice S5"] = new double[] { 420, 490, 550, 600 },
        ["VT FlyTS Novice S5"] = new double[] { 420, 460, 500, 535 },
        ["VT ControlTS Novice S5"] = new double[] { 340, 380, 420, 450 },
        ["VT Penta Bounce Novice S5"] = new double[] { 290, 340, 390, 445 },
    };

    public static VoltaicTarget Target(string scenario, double best)
    {
        if (scenario == null || !Novice.TryGetValue(scenario.Trim(), out var t)) return null;
        int got = -1;
        for (int i = 0; i < t.Length; i++) if (best >= t[i]) got = i;
        string rank = got < 0 ? "Unranked" : Ranks[got];
        return got + 1 < t.Length ? new VoltaicTarget(rank, Ranks[got + 1], t[got + 1]) : new VoltaicTarget(rank, null, 0);
    }
}
