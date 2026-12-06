namespace Pulse.Core.Games.Valorant;

public class StretchedSettings
{
    public bool On { get; set; }
    public int Width { get; set; } = 1440;
    public int Height { get; set; } = 1080;
    /// <summary>The screen Vanta stretched and hasn't put back yet (so a crash or restart of Vanta still puts it back).</summary>
    public string ActiveOn { get; set; } = "";
    /// <summary>The resolutions you've used, newest first ("1920x1440"), to pick from again.</summary>
    public List<string> Recent { get; set; } = new();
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

    /// <summary>
    /// Reads a typed resolution: "1920x1440", "1920 x 1440", "1920×1440", "1920*1440", "1920,1440" or "1920 1440".
    /// Any size a screen could run (640×480 up to 7680×4320) is accepted; whether the graphics card offers it is checked
    /// separately, so you're told before a match rather than prevented.
    /// </summary>
    public static bool TryParse(string text, out int w, out int h)
    {
        w = h = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().ToLowerInvariant().Split(new[] { 'x', '×', '*', ',', ' ', '/', ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out w) || !int.TryParse(parts[1], out h)) { w = h = 0; return false; }
        if (w < 640 || h < 480 || w > 7680 || h > 4320) { w = h = 0; return false; }
        return true;
    }

    /// <summary>Use this resolution from now on, and keep it at the front of your recent ones (6 kept).</summary>
    public static void Use(int w, int h)
    {
        if (S == null) return;
        S.Width = w; S.Height = h;
        var key = $"{w}x{h}";
        S.Recent ??= new();
        S.Recent.RemoveAll(r => r == key);
        S.Recent.Insert(0, key);
        if (S.Recent.Count > 6) S.Recent.RemoveRange(6, S.Recent.Count - 6);
        TweakEngine.Save();
    }

    /// <summary>Whether the main screen offers this exact resolution right now (any refresh rate).</summary>
    public static bool ScreenOffers(int w, int h)
    {
        try { return Displays.Enumerate().FirstOrDefault(m => m.IsPrimary)?.Available.Any(a => a.Width == w && a.Height == h) == true; }
        catch { return false; }
    }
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

    static readonly string Log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Logs", "ShooterGame.log");

    // ───────── When: VALORANT's own log ─────────
    // VALORANT writes "Transitioning from TransitionToInGame to InGame" the moment the loading screen goes and the map
    // shows (round 1 buy phase, in every mode: competitive, deathmatch, the range), and "Transitioning from InGame to …"
    // the moment you leave the match. Following those lines is exact to the second, unlike the Riot Client's presence
    // (which says "in a match" during the loading screen and can blip out mid-match) or "Gameplay started" (which
    // deathmatch never writes and which fires every round in competitive).

    static long _pos;
    static DateTime _logBorn;
    static string _flow;          // VALORANT's last flow state from its log: MainMenu, Pregame, TransitionToInGame, InGame…
    static bool _started;

    /// <summary>Starts following VALORANT's log (twice a second, a few bytes each time). Safe to call more than once.</summary>
    public static void Start(Func<bool> valorantRunning)
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(async () =>
        {
            bool running = false; var checkedAt = DateTime.MinValue;
            while (true)
            {
                try
                {
                    // Is VALORANT running: every 3 s is plenty (it's a process lookup); the log itself twice a second.
                    if (On && DateTime.UtcNow - checkedAt > TimeSpan.FromSeconds(3)) { running = valorantRunning(); checkedAt = DateTime.UtcNow; }
                    Follow(On && running);
                }
                catch { }
                // Twice a second only while it matters (on, VALORANT open); otherwise a nap that costs nothing in games.
                await Task.Delay(On && running ? 500 : 3000);
            }
        });
    }

    static void Follow(bool running)
    {
        if (!running) { _pos = 0; _flow = null; return; }
        if (!File.Exists(Log)) return;
        var born = File.GetCreationTimeUtc(Log);
        using var fs = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (born != _logBorn || fs.Length < _pos) { _logBorn = born; _pos = 0; _flow = null; }   // a new VALORANT session, new log
        if (fs.Length == _pos) return;
        fs.Seek(_pos, SeekOrigin.Begin);
        var buf = new byte[fs.Length - _pos];
        int n = 0, r;
        while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
        int end = Array.LastIndexOf(buf, (byte)'\n', n - 1);   // whole lines only; the rest is read next time
        if (end < 0) return;
        bool firstRead = _pos == 0;
        _pos += end + 1;
        var before = _flow;
        _flow = LastFlow(System.Text.Encoding.UTF8.GetString(buf, 0, end + 1), _flow);
        bool wasIn = before == "InGame", isIn = _flow == "InGame";
        if (isIn && !Active && (!wasIn || firstRead)) Stretch();    // loaded into the match (or Vanta started mid-match)
        else if (!isIn && wasIn) LeaveMatch();                       // left the match
        else if (!isIn && firstRead && Active) LeaveMatch();         // Vanta restarted after a match ended
    }

    /// <summary>The flow state VALORANT is in after these log lines (or <paramref name="current"/> if none moved it).</summary>
    internal static string LastFlow(string logText, string current)
    {
        if (string.IsNullOrEmpty(logText)) return current;
        const string Mark = "Transitioning from ";
        int i = logText.LastIndexOf(Mark, StringComparison.Ordinal);
        if (i < 0) return current;
        int to = logText.IndexOf(" to ", i + Mark.Length, StringComparison.Ordinal);
        if (to < 0) return current;
        int start = to + 4, stop = start;
        while (stop < logText.Length && !char.IsWhiteSpace(logText[stop])) stop++;
        return stop > start ? logText[start..stop] : current;
    }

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

    // ───────── VALORANT's own settings: Windowed Fullscreen + Fill ─────────

    static readonly string ConfigRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Config");
    const string Section = "[/Script/ShooterGame.ShooterGameUserSettings]";
    static bool _wasRunning;

    /// <summary>
    /// Every 5 s from the match watcher: VALORANT closed mid-match puts the screen back, and whenever VALORANT isn't
    /// running (it writes its settings file as it closes), Windowed Fullscreen and Fill are put back in place.
    /// </summary>
    public static void Tick(bool valorantRunning)
    {
        if (Active && !valorantRunning) LeaveMatch();
        if (On && !valorantRunning && (_wasRunning || !_checkedOnce)) { _checkedOnce = true; EnsureGameSettings(); }
        _wasRunning = valorantRunning;
    }
    static bool _checkedOnce;

    /// <summary>
    /// Stretching only works with VALORANT on Windowed Fullscreen (it follows the desktop's resolution) and the
    /// aspect ratio method on Fill (no letterbox). Sets both in each of VALORANT's settings files (one per account).
    /// Only while VALORANT is closed, so it never fights the game. Returns how many files changed.
    /// </summary>
    public static int EnsureGameSettings()
    {
        int changed = 0;
        try
        {
            if (!Directory.Exists(ConfigRoot)) return 0;
            foreach (var f in Directory.EnumerateFiles(ConfigRoot, "GameUserSettings.ini", SearchOption.AllDirectories))
            {
                try
                {
                    var text = File.ReadAllText(f);
                    var next = WithStretchSettings(text);
                    if (next == text) continue;
                    var attrs = File.GetAttributes(f);
                    if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, attrs & ~FileAttributes.ReadOnly);
                    File.WriteAllText(f, next);
                    changed++;
                }
                catch { }
            }
            if (changed > 0) TweakEngine.AddLog("games", $"True stretched: set VALORANT to Windowed Fullscreen and Fill ({changed} settings file{(changed == 1 ? "" : "s")})");
        }
        catch { }
        return changed;
    }

    /// <summary>
    /// The settings file with Windowed Fullscreen (window mode 1) and Fill (letterbox off), everything else kept.
    /// Files without VALORANT's settings section are left as they are.
    /// </summary>
    internal static string WithStretchSettings(string ini)
    {
        if (string.IsNullOrEmpty(ini)) return ini;
        var nl = ini.Contains("\r\n") ? "\r\n" : "\n";
        var lines = ini.Replace("\r\n", "\n").Split('\n').ToList();
        int at = lines.FindIndex(l => l.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return ini;
        int end = lines.FindIndex(at + 1, l => l.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        // Insert new keys before the blank lines that end the section.
        int insertAt = end;
        while (insertAt - 1 > at && lines[insertAt - 1].Trim().Length == 0) insertAt--;
        void Set(string key, string value)
        {
            int i = lines.FindIndex(at + 1, end - at - 1, l => l.Split('=')[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) { if (lines[i].Trim() != $"{key}={value}") lines[i] = $"{key}={value}"; }
            else { lines.Insert(insertAt, $"{key}={value}"); insertAt++; end++; }
        }
        Set("FullscreenMode", "1");
        Set("LastConfirmedFullscreenMode", "1");
        Set("PreferredFullscreenMode", "1");
        Set("bShouldLetterbox", "False");
        Set("bLastConfirmedShouldLetterbox", "False");
        var result = string.Join(nl, lines);
        return result;
    }

    static void Notify(string title, string text)
    {
        try { System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Pulse.Ui.ClipToast.Show(title, text, Pulse.Ui.ClipToast.Kind.Problem)); } catch { }
    }
}
