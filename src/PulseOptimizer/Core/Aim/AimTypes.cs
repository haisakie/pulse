using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Pulse.Core.Aim;

/// <summary>The three aim types Voltaic's benchmarks are built on.</summary>
public enum AimType { Clicking, Tracking, Switching }

/// <summary>How much of your training goes to each aim type, and how it's going.</summary>
public record AimTypeShare(AimType Type, double Minutes, double Share, int Scenarios, int Improving, string BestRank);

/// <summary>
/// Sorts scenarios into clicking, tracking and target switching. Voltaic's own benchmark scenarios are sorted the way
/// Voltaic sorts them; anything else goes by its name (target-switching scenarios are named "...TS", "TargetSwitch" or
/// "Switch"; tracking ones "Track", "Smooth", "Sphere", "Strafes"...) and, failing that, by how it's played: a run that
/// fires a dozen or more shots per target is tracking.
/// </summary>
public static class AimTypes
{
    static readonly string[] VoltaicClicking = { "Pasu", "Popcorn", "domiClick", "1w4ts", "ww5t", "Frogtagon", "Floating Heads" };
    static readonly string[] VoltaicTracking = { "PGT", "Snake Track", "Aether", "Air Angelic", "Ground", "Raw Control", "Controlsphere" };
    static readonly string[] VoltaicSwitching = { "DotTS", "voxTS", "EddieTS", "AvasiveTS", "FlyTS", "ControlTS", "Penta Bounce", "DriftTS" };

    static readonly Regex Switching = new(@"[a-z]TS\b|TargetSwitch|Target Switch|Switch|Frenzy", RegexOptions.Compiled);
    static readonly Regex Tracking = new(@"track|smooth|sphere|strafe|centering|\bair\b|ground|raw ?control|whisphere|syw|thin aim|leapstrafe", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static AimType Of(string scenario, double shotsPerKill = 0)
    {
        var name = scenario ?? "";
        if (name.StartsWith("VT ", StringComparison.OrdinalIgnoreCase))
        {
            if (VoltaicSwitching.Any(v => name.Contains(" " + v + " ", StringComparison.OrdinalIgnoreCase))) return AimType.Switching;
            if (VoltaicTracking.Any(v => name.Contains(" " + v + " ", StringComparison.OrdinalIgnoreCase))) return AimType.Tracking;
            if (VoltaicClicking.Any(v => name.Contains(" " + v + " ", StringComparison.OrdinalIgnoreCase))) return AimType.Clicking;
        }
        if (Switching.IsMatch(name)) return AimType.Switching;
        if (Tracking.IsMatch(name) || shotsPerKill > 12) return AimType.Tracking;
        return AimType.Clicking;
    }

    /// <summary>The last <paramref name="days"/> days of training by aim type.</summary>
    public static List<AimTypeShare> Shares(IReadOnlyList<AimRun> runs, IReadOnlyList<ScenarioProgress> progress, DateTime nowUtc, int days = 30)
    {
        var recent = runs.Where(r => r.WhenUtc > nowUtc.AddDays(-days)).ToList();
        double total = recent.Sum(r => r.Minutes);
        var list = new List<AimTypeShare>();
        foreach (AimType t in Enum.GetValues<AimType>())
        {
            var mine = recent.Where(r => Of(r.Scenario, r.ShotsPerKill) == t).ToList();
            var scen = progress.Where(p => Of(p.Scenario, runs.FirstOrDefault(r => r.Key == p.Key)?.ShotsPerKill ?? 0) == t && p.LastUtc > nowUtc.AddDays(-days)).ToList();
            var ranks = scen.Where(p => p.Target != null).Select(p => p.Target.Rank).ToList();
            string best = new[] { "Gold", "Silver", "Bronze", "Iron" }.FirstOrDefault(ranks.Contains);
            list.Add(new AimTypeShare(t, mine.Sum(r => r.Minutes), total > 0 ? mine.Sum(r => r.Minutes) / total : 0, scen.Count,
                scen.Count(p => p.Change is double c && c > 0.02), best));
        }
        return list;
    }

    /// <summary>The aim type that's falling behind: one that gets under 20% of your time (when you've trained at least an hour).</summary>
    public static AimTypeShare Neglected(IReadOnlyList<AimTypeShare> shares)
    {
        if (shares.Sum(s => s.Minutes) < 60) return null;
        var least = shares.OrderBy(s => s.Share).First();
        return least.Share < 0.2 ? least : null;
    }
}

/// <summary>Your sensitivity in a game Pulse could read, against KovaaK's.</summary>
public record SensMatch(string Game, double GameSens, double KovaaksSens, string KovaaksScale, double Ratio, double MatchingKovaaks);

/// <summary>
/// Compares how far a flick turns you in KovaaK's and in your games. Both use the same mouse, so DPI cancels out: what
/// matters is each game's degrees per count times its sensitivity. Reads VALORANT's saved settings and Counter-Strike 2's
/// own settings file; Deadlock isn't included because its turn rate per count isn't published.
/// </summary>
public static class AimSens
{
    public static double? Yaw(string kovaaksScale) => kovaaksScale switch
    {
        "Quake/Source" or "CS:GO" or "Counter-Strike" or "Apex Legends" or "Apex" => 0.022,
        "Valorant" or "VALORANT" => 0.07,
        "Overwatch" or "Overwatch 2" => 0.0066,
        _ => null,
    };

    public static List<SensMatch> Compare(RunDetail latest)
    {
        var list = new List<SensMatch>();
        if (latest == null || latest.Sens <= 0 || Yaw(latest.SensScale) is not double ky) return list;
        void Add(string game, double yaw, double? sens)
        {
            if (sens is not double s || s <= 0) return;
            double ratio = ky * latest.Sens / (yaw * s);
            list.Add(new SensMatch(game, s, latest.Sens, latest.SensScale, ratio, latest.Sens / ratio));
        }
        Add("VALORANT", 0.07, Valorant());
        Add("Counter-Strike 2", 0.022, Cs2());
        return list;
    }

    /// <summary>VALORANT's sensitivity from its saved settings (the newest account's), or null.</summary>
    public static double? Valorant()
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Config");
            if (!Directory.Exists(root)) return null;
            var file = Directory.EnumerateFiles(root, "RiotUserSettings.ini", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            return file == null ? null : ReadValorant(File.ReadAllText(file));
        }
        catch { return null; }
    }

    public static double? ReadValorant(string ini)
    {
        var m = Regex.Match(ini, @"EAresFloatSettingName::MouseSensitivity=([0-9.]+)");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Counter-Strike 2's sensitivity from its settings file (the newest Steam account's), or null.</summary>
    public static double? Cs2()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return null;
            var users = Path.Combine(steam.Replace('/', '\\'), "userdata");
            if (!Directory.Exists(users)) return null;
            var files = new List<string>();
            foreach (var u in Directory.GetDirectories(users))
                foreach (var sub in new[] { "remote", "local" })
                {
                    var f = Path.Combine(u, "730", sub, "cfg", "cs2_user_convars_0_slot0.vcfg");
                    if (File.Exists(f)) files.Add(f);
                }
            var file = files.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            return file == null ? null : ReadCs2(File.ReadAllText(file));
        }
        catch { return null; }
    }

    public static double? ReadCs2(string vcfg)
    {
        var m = Regex.Match(vcfg, "\"sensitivity\"\\s+\"([0-9.]+)\"");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
