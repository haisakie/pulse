using System.Diagnostics;
using System.IO;
using Pulse.Core;
using Pulse.Core.Aim;

namespace Pulse.Ui;

/// <summary>
/// When a shooter starts, offers a short KovaaK's warm-up: one quiet notification that copies your warm-up playlist's
/// share code and opens KovaaK's when clicked. Not if KovaaK's isn't installed, not if you trained in the last 3 hours,
/// and at most once every 3 hours.
/// </summary>
public static class AimWarmup
{
    static readonly string[] Shooters =
    {
        "VALORANT", "Counter-Strike", "Deadlock", "Overwatch", "Apex", "Marvel Rivals", "Fortnite", "Rainbow Six", "Call of Duty",
        "THE FINALS", "PUBG", "FragPunk", "Arc Raiders", "Delta Force", "Splitgate", "Team Fortress",
    };

    static AimSettings S => TweakEngine.State.Aim ??= new AimSettings();

    public static void Init() => GameSessionService.GameChanged += started => { if (started) Check(GameSessionService.CurrentGame); };

    public static bool IsShooter(string game) => game != null && Shooters.Any(s => game.Contains(s, StringComparison.OrdinalIgnoreCase));

    static void Check(string game)
    {
        try
        {
            if (!S.WarmupPrompt || !IsShooter(game) || string.IsNullOrEmpty(S.WarmupCode)) return;
            if (DateTime.UtcNow - S.LastWarmupPromptUtc < TimeSpan.FromHours(3)) return;
            var dir = KovaaksStats.Folder(S);
            if (dir == null) return;
            var last = new DirectoryInfo(dir).EnumerateFiles("* Stats.csv").Select(f => f.LastWriteTimeUtc).DefaultIfEmpty().Max();
            if (DateTime.UtcNow - last < TimeSpan.FromHours(3)) return; // already warmed up
            S.LastWarmupPromptUtc = DateTime.UtcNow;
            TweakEngine.Save();
            TrayIcon.Notify(Loc.F("Warm up before {0}?", game),
                Loc.F("10 minutes of {0} in KovaaK's. Click to copy its share code and open KovaaK's.", Loc.T(S.WarmupName)),
                Start);
        }
        catch { }
    }

    /// <summary>Copies the warm-up's share code and opens KovaaK's through Steam.</summary>
    public static void Start()
    {
        try { System.Windows.Clipboard.SetText(S.WarmupCode); } catch { }
        try { Process.Start(new ProcessStartInfo("steam://rungameid/824270") { UseShellExecute = true }); } catch { }
    }
}
