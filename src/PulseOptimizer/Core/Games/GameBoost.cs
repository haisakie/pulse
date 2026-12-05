using System.Diagnostics;
using System.Text.Json;

namespace Pulse.Core.Games;

/// <summary>
/// Boost while you play: the game gets High priority, busy background programs (browsers, launchers, cloud sync, and
/// anything Pulse sees using the processor during the game) get Below normal, and OneDrive closes. When the game
/// closes, every priority goes back to what it was and OneDrive starts again. Voice, music, streaming and recording
/// programs and Windows' own processes are never touched. Only priorities change: nothing is ended except OneDrive,
/// which saves its place and carries on syncing when it starts again.
/// </summary>
public static class GameBoost
{
    /// <summary>Background programs that are safe to slow down while a game runs (process names, no .exe).</summary>
    public static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc",
        "EpicGamesLauncher", "EpicWebHelper", "Battle.net", "RiotClientServices", "EADesktop", "EABackgroundService", "UbisoftConnect", "upc", "GalaxyClient", "steamwebhelper",
        "OneDrive", "Dropbox", "GoogleDriveFS", "iCloudDrive", "MEGAsync",
        "Teams", "ms-teams", "slack", "Zoom", "Notion", "Code", "Creative Cloud", "AdobeIPCBroker", "CCXProcess",
        "msedgewebview2", "SearchHost", "PhoneExperienceHost", "YourPhone", "Widgets", "WidgetService",
    };

    /// <summary>Never lowered: they'd crackle, drop voice, or ruin a recording.</summary>
    public static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "Discord", "DiscordPTB", "DiscordCanary", "Spotify", "TeamSpeak", "ts3client_win64", "Mumble", "Guilded", "WhatsApp", "Telegram",
        "obs64", "obs32", "Streamlabs OBS", "XSplit.Core", "Medal", "ShadowPlay", "nvcontainer", "NVIDIA Share", "NVIDIA Overlay", "ffmpeg", "VantaEncoder",
        "audiodg", "dwm", "csrss", "explorer", "System", "Idle", "Registry", "smss", "wininit", "winlogon", "services", "lsass", "svchost", "fontdrvhost",
        "PulseOptimizer", "Pulse", "Vanta", "PresentMon", "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "FACEIT", "steam",
        "RTSS", "MSIAfterburner", "LosslessScaling", "LS",
    };

    /// <summary>Games whose own priority Pulse raises: Valve's (VAC doesn't watch for it) and Brawlhalla.</summary>
    public static readonly HashSet<string> RaiseOk = new(StringComparer.OrdinalIgnoreCase) { "deadlock", "cs2", "dota2", "tf_win64", "tf", "hl2", "Brawlhalla" };

    /// <summary>What Pulse changed, saved so a Pulse closed mid-game can still put it back.</summary>
    public sealed class Changes
    {
        public int GamePid { get; set; }
        public string GamePriority { get; set; } = "";
        /// <summary>pid → (name, priority it had).</summary>
        public Dictionary<int, (string Name, string Was)> Lowered { get; set; } = new();
        public string OneDrivePath { get; set; }
    }

    static Changes _now;
    static readonly object Gate = new();
    static string FilePath => Path.Combine(TweakEngine.DataDir, "boost.json");
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    public static bool Active { get { lock (Gate) return _now != null; } }
    /// <summary>Names of the programs lowered right now (for the Games page).</summary>
    public static List<string> LoweredNames() { lock (Gate) return _now?.Lowered.Values.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList() ?? new(); }

    /// <summary>Is this process one Pulse may lower? (Known background apps, or one that was busy during the game.)</summary>
    public static bool MayLower(string name, bool wasBusy) =>
        !string.IsNullOrEmpty(name) && !Never.Contains(name) && (Known.Contains(name) || wasBusy);

    /// <summary>The game started: boost it and calm everything listed.</summary>
    public static void Start(int gamePid)
    {
        lock (Gate)
        {
            if (_now != null && _now.GamePid == gamePid) return;
            StopLocked();
            _now = new Changes { GamePid = gamePid };
            // Only games known to be fine with it get High priority. Others (kernel anti-cheats, Roblox's anti-tamper)
            // are left completely alone, since some treat any program opening the game as suspicious; their
            // background still gets calmed.
            try
            {
                using var g = Process.GetProcessById(gamePid);
                if (!RaiseOk.Contains(g.ProcessName)) throw new OperationCanceledException();
                _now.GamePriority = g.PriorityClass.ToString();
                if (g.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal or ProcessPriorityClass.Idle)
                    g.PriorityClass = ProcessPriorityClass.High;
            }
            catch { _now.GamePriority = ""; } // games with anti-cheat may not let anyone change them: fine
            CloseOneDrive();
            LowerLocked(Array.Empty<string>());
            Save();
        }
    }

    /// <summary>Lowers the known background programs, and these ones that were busy during the game. Called every minute.</summary>
    public static void Lower(IEnumerable<string> busy)
    {
        lock (Gate) { if (_now != null) { LowerLocked(busy); Save(); } }
    }

    static void LowerLocked(IEnumerable<string> busy)
    {
        var busySet = new HashSet<string>(busy, StringComparer.OrdinalIgnoreCase);
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == _now.GamePid || p.SessionId != session || _now.Lowered.ContainsKey(p.Id)) continue;
                    if (!MayLower(p.ProcessName, busySet.Contains(p.ProcessName))) continue;
                    var was = p.PriorityClass;
                    if (was is not (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)) continue; // already low, or someone chose High on purpose
                    p.PriorityClass = ProcessPriorityClass.BelowNormal;
                    _now.Lowered[p.Id] = (p.ProcessName, was.ToString());
                }
                catch { } // gone, or not ours to change
            }
        }
    }

    /// <summary>The game closed: everything goes back.</summary>
    public static void Stop() { lock (Gate) StopLocked(); }

    static void StopLocked()
    {
        var c = _now ?? Load();
        _now = null;
        if (c == null) return;
        Restore(c);
        try { if (File.Exists(FilePath)) File.WriteAllText(FilePath, ""); } catch { }
    }

    static void Restore(Changes c)
    {
        foreach (var (pid, (name, was)) in c.Lowered)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                // Only the same program (a pid can be reused), and only if it's still where Pulse put it.
                if (p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase) && p.PriorityClass == ProcessPriorityClass.BelowNormal && Enum.TryParse<ProcessPriorityClass>(was, out var pc))
                    p.PriorityClass = pc;
            }
            catch { }
        }
        if (Enum.TryParse<ProcessPriorityClass>(c.GamePriority, out var gp))
            try { using var g = Process.GetProcessById(c.GamePid); g.PriorityClass = gp; } catch { }
        if (!string.IsNullOrEmpty(c.OneDrivePath) && File.Exists(c.OneDrivePath) && Process.GetProcessesByName("OneDrive").Length == 0)
            try { Process.Start(new ProcessStartInfo(c.OneDrivePath, "/background") { UseShellExecute = false }); } catch { }
    }

    /// <summary>Puts back anything left from a Pulse that closed while a game ran (called at start).</summary>
    public static void RecoverAtStart() { lock (Gate) StopLocked(); }

    static void CloseOneDrive()
    {
        try
        {
            var od = Process.GetProcessesByName("OneDrive").FirstOrDefault();
            if (od == null) return;
            string path;
            using (od) path = od.MainModule?.FileName;
            if (path == null || !File.Exists(path)) return;
            // OneDrive's own way to close: it saves where it was and syncs the rest when it starts again.
            Process.Start(new ProcessStartInfo(path, "/shutdown") { UseShellExecute = false })?.WaitForExit(8000);
            _now.OneDrivePath = path;
        }
        catch { }
    }

    static void Save()
    {
        try
        {
            var rows = _now.Lowered.Select(kv => new[] { kv.Key.ToString(), kv.Value.Name, kv.Value.Was }).ToList();
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new { _now.GamePid, _now.GamePriority, _now.OneDrivePath, Lowered = rows }));
        }
        catch { }
    }

    static Changes Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var text = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var doc = JsonDocument.Parse(text);
            var r = doc.RootElement;
            var c = new Changes
            {
                GamePid = r.GetProperty("GamePid").GetInt32(),
                GamePriority = r.GetProperty("GamePriority").GetString() ?? "",
                OneDrivePath = r.TryGetProperty("OneDrivePath", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null,
            };
            foreach (var row in r.GetProperty("Lowered").EnumerateArray())
            {
                var a = row.EnumerateArray().Select(x => x.GetString()).ToArray();
                if (a.Length == 3 && int.TryParse(a[0], out var pid)) c.Lowered[pid] = (a[1], a[2]);
            }
            return c;
        }
        catch { return null; }
    }
}
