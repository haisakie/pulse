namespace Pulse.Core.Games.Valorant;

public class StretchedSettings
{
    public bool On { get; set; }
    public int Width { get; set; } = 1440;
    public int Height { get; set; } = 1080;
    /// <summary>The screen Vanta stretched and hasn't put back yet (so a crash or restart of Vanta still puts it back).</summary>
    public string ActiveOn { get; set; } = "";
}

/// <summary>
/// True stretched for VALORANT, done for you. Players switch their screen to a stretched resolution (like
/// 1440×1080) the moment they load into a match, and back to native when it ends, because VALORANT plays at the
/// desktop's resolution in windowed fullscreen. Vanta does the same at the same moments: it watches your own state
/// in the Riot Client (loaded into a match / back in the menus), switches the main screen with Windows' own display
/// call, for now only (never saved, so a PC restart always comes back native), and puts it back when the match ends,
/// VALORANT closes or Vanta closes. Nothing touches the game itself.
/// </summary>
public static class TrueStretched
{
    static StretchedSettings S => TweakEngine.State.Stretched;
    static readonly object Gate = new();

    public static readonly (int W, int H)[] Presets = { (1440, 1080), (1280, 960), (1280, 1024), (1680, 1050) };

    public static bool On => S?.On == true;
    public static bool Active => !string.IsNullOrEmpty(S?.ActiveOn);
    public static event Action Changed;

    static string MainScreen() => Displays.Enumerate().FirstOrDefault(m => m.IsPrimary)?.DeviceName;

    /// <summary>Which of the stretched resolutions the main screen offers right now.</summary>
    public static List<(int W, int H)> Offered()
    {
        try
        {
            var mon = Displays.Enumerate().FirstOrDefault(m => m.IsPrimary);
            if (mon == null) return new();
            return mon.Available.Select(a => (a.Width, a.Height)).Distinct()
                .Where(a => a.Width < mon.Current.Width && IsStretchShape(a.Width, a.Height, mon.Current.Width, mon.Current.Height))
                .OrderByDescending(a => a.Width * a.Height).ToList();
        }
        catch { return new(); }
    }

    /// <summary>A resolution narrower than the screen's shape (4:3, 5:4, 16:10 on a 16:9 screen), which is what stretches.</summary>
    internal static bool IsStretchShape(int w, int h, int screenW, int screenH)
    {
        if (w <= 0 || h <= 0 || screenH <= 0) return false;
        double a = (double)w / h, s = (double)screenW / screenH;
        return a < s - 0.05 && a >= 1.2 && h >= 720;
    }

    static CancellationTokenSource _wait;
    static readonly string Log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Logs", "ShooterGame.log");

    /// <summary>
    /// The Riot Client says "in a match" while the loading screen (the player cards) is still up; switching then leaves
    /// VALORANT letterboxed with black bars. So wait for VALORANT's own log to say gameplay started (the map is loaded),
    /// then stretch.
    /// </summary>
    public static void EnterMatch()
    {
        if (!On || Active) return;
        _wait?.Cancel();
        var cts = _wait = new CancellationTokenSource();
        long from = 0;
        try { from = File.Exists(Log) ? new FileInfo(Log).Length : 0; } catch { }
        _ = Task.Run(async () =>
        {
            var until = DateTime.UtcNow.AddMinutes(5);
            while (!cts.IsCancellationRequested && DateTime.UtcNow < until)
            {
                try { await Task.Delay(400, cts.Token); } catch { return; }
                if (GameplayStartedSince(ref from)) { if (!cts.IsCancellationRequested) Stretch(); return; }
            }
            if (!cts.IsCancellationRequested) TweakEngine.AddLog("games", "True stretched: VALORANT never said the match started, so the screen was left as it was");
        });
    }

    /// <summary>New lines in VALORANT's log since <paramref name="from"/> include "Gameplay started".</summary>
    static bool GameplayStartedSince(ref long from)
    {
        try
        {
            if (!File.Exists(Log)) return false;
            using var fs = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < from) from = 0;            // VALORANT started a new log
            if (fs.Length == from) return false;
            fs.Seek(from, SeekOrigin.Begin);
            using var r = new StreamReader(fs);
            var text = r.ReadToEnd();
            from = fs.Length;
            return IsGameplayStart(text);
        }
        catch { return false; }
    }

    /// <summary>VALORANT writes "Gameplay started at local time …" once the map has loaded and play begins.</summary>
    internal static bool IsGameplayStart(string logText) => logText?.Contains("Gameplay started", StringComparison.Ordinal) == true;

    static void Stretch()
    {
        lock (Gate)
        {
            if (!On || Active) return;
            var dev = MainScreen();
            if (dev == null) return;
            var err = Displays.Stretch(dev, S.Width, S.Height);
            if (err != null) { TweakEngine.AddLog("games", "True stretched: " + err); Notify(Pulse.Ui.Loc.T("True stretched didn't switch"), Pulse.Ui.Loc.T(err)); return; }
            S.ActiveOn = dev;
            TweakEngine.Save();
            TweakEngine.AddLog("games", $"True stretched: {S.Width}×{S.Height} for this match");
        }
        Raise();
    }

    /// <summary>The match ended, VALORANT closed or Vanta is closing: back to native.</summary>
    public static void LeaveMatch()
    {
        _wait?.Cancel();
        lock (Gate)
        {
            if (!Active) return;
            Displays.RestoreSaved(S.ActiveOn);
            TweakEngine.AddLog("games", "True stretched: back to native");
            S.ActiveOn = "";
            TweakEngine.Save();
        }
        Raise();
    }

    static void Raise() { try { Changed?.Invoke(); } catch { } }

    static void Notify(string title, string text)
    {
        try { System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Pulse.Ui.ClipToast.Show(title, text, Pulse.Ui.ClipToast.Kind.Problem)); } catch { }
    }
}
