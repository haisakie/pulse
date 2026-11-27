using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Pulse.Core.Games.Deadlock;

/// <summary>
/// A Steam game's launch options (Steam → the game → Properties → Launch Options), read from and written to Steam's
/// own settings file for the signed-in account (userdata\&lt;id&gt;\config\localconfig.vdf). Steam rewrites that file
/// when it closes, so Pulse only writes it while Steam is closed, and keeps a copy of the file from before.
/// </summary>
public static class SteamLaunch
{
    public static string SteamDir
    {
        get
        {
            try { return (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\'); }
            catch { return null; }
        }
    }

    public static bool SteamRunning => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>localconfig.vdf of the account that signed in last, or null.</summary>
    public static string ConfigFile()
    {
        var steam = SteamDir;
        if (steam == null) return null;
        var users = Path.Combine(steam, "config", "loginusers.vdf");
        string id64 = null;
        if (File.Exists(users))
        {
            // "7656119…" { … "MostRecent" "1" … }
            foreach (Match m in Regex.Matches(File.ReadAllText(users), "\"(\\d{17})\"\\s*\\{([^}]*)\\}"))
                if (Regex.IsMatch(m.Groups[2].Value, "\"MostRecent\"\\s+\"1\"", RegexOptions.IgnoreCase) || id64 == null)
                    id64 = m.Groups[1].Value;
        }
        if (id64 != null && ulong.TryParse(id64, out var big))
        {
            var file = Path.Combine(steam, "userdata", (big - 76561197960265728UL).ToString(), "config", "localconfig.vdf");
            if (File.Exists(file)) return file;
        }
        // Only one account on this PC: that one.
        var dirs = Directory.Exists(Path.Combine(steam, "userdata")) ? Directory.GetDirectories(Path.Combine(steam, "userdata")) : Array.Empty<string>();
        var only = dirs.Select(d => Path.Combine(d, "config", "localconfig.vdf")).Where(File.Exists).ToList();
        return only.Count == 1 ? only[0] : null;
    }

    public static string Get(int appId)
    {
        var file = ConfigFile();
        return file == null ? null : Read(File.ReadAllText(file), appId);
    }

    /// <summary>Writes the launch options. Steam must be closed (it would write over them).</summary>
    public static void Set(int appId, string options)
    {
        if (SteamRunning) throw new InvalidOperationException("Close Steam first: it saves over its settings when it closes.");
        var file = ConfigFile() ?? throw new InvalidOperationException("Steam's settings for your account weren't found. Start Deadlock from Steam once, then try again.");
        var text = File.ReadAllText(file);
        var backup = Path.Combine(TweakEngine.DataDir, "deadlock", "localconfig.before-pulse.vdf");
        Directory.CreateDirectory(Path.GetDirectoryName(backup));
        if (!File.Exists(backup)) File.Copy(file, backup);
        var tmp = file + ".pulse";
        File.WriteAllText(tmp, Write(text, appId, options), new UTF8Encoding(false));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Asks Steam to close and waits up to 30 seconds. True when it's closed.</summary>
    public static async Task<bool> CloseSteam()
    {
        if (!SteamRunning) return true;
        var exe = SteamDir == null ? null : Path.Combine(SteamDir, "steam.exe");
        if (exe == null || !File.Exists(exe)) return false;
        try { Process.Start(new ProcessStartInfo(exe, "-shutdown") { UseShellExecute = false }); } catch { return false; }
        for (int i = 0; i < 60 && SteamRunning; i++) await Task.Delay(500);
        await Task.Delay(800); // it finishes writing its files just before the process ends
        return !SteamRunning;
    }

    public static void StartSteam()
    {
        var exe = SteamDir == null ? null : Path.Combine(SteamDir, "steam.exe");
        if (exe != null && File.Exists(exe)) try { Process.Start(new ProcessStartInfo(exe, "-silent") { UseShellExecute = false }); } catch { }
    }

    // ───────── Steam's text format (KeyValues) ─────────

    record Tok(string Text, bool Quoted, int Start, int End);

    static List<Tok> Tokens(string s)
    {
        var list = new List<Tok>();
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c is '{' or '}') { list.Add(new Tok(c.ToString(), false, i, i + 1)); i++; continue; }
            if (c == '"')
            {
                int start = i++;
                var sb = new StringBuilder();
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1] switch { 'n' => '\n', 't' => '\t', var x => x }); i += 2; continue; }
                    sb.Append(s[i++]);
                }
                i++;
                list.Add(new Tok(sb.ToString(), true, start, Math.Min(i, s.Length)));
                continue;
            }
            int b = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"')) i++;
            list.Add(new Tok(s[b..i], false, b, i));
        }
        return list;
    }

    static string Quote(string v) => "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>
    /// Finds the block at a path of keys (case-insensitive). Returns the index of its "{" token and its "}" token, or
    /// (-1, -1).
    /// </summary>
    static (int Open, int Close) Block(List<Tok> t, params string[] path)
    {
        int from = 0, to = t.Count;
        int open = -1, close = -1;
        foreach (var key in path)
        {
            (open, close) = (-1, -1);
            int depth = 0;
            for (int i = from; i < to; i++)
            {
                if (t[i].Text == "{" && !t[i].Quoted) { depth++; continue; }
                if (t[i].Text == "}" && !t[i].Quoted) { depth--; continue; }
                if (depth != 0 || i + 1 >= to) continue;
                bool isBlock = t[i + 1].Text == "{" && !t[i + 1].Quoted;
                if (!isBlock) { i++; continue; } // key and value
                if (t[i].Text.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    open = i + 1;
                    int d = 0;
                    for (int j = open; j < to; j++)
                    {
                        if (t[j].Quoted) continue;
                        if (t[j].Text == "{") d++;
                        else if (t[j].Text == "}" && --d == 0) { close = j; break; }
                    }
                    break;
                }
            }
            if (open < 0 || close < 0) return (-1, -1);
            from = open + 1;
            to = close;
        }
        return (open, close);
    }

    static readonly string[] AppsPath = { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps" };

    /// <summary>The launch options for <paramref name="appId"/> in a localconfig.vdf's text, "" when none are set.</summary>
    public static string Read(string vdf, int appId)
    {
        var t = Tokens(vdf);
        var (open, close) = Block(t, AppsPath.Append(appId.ToString()).ToArray());
        if (open < 0) return "";
        int depth = 0;
        for (int i = open + 1; i < close; i++)
        {
            if (!t[i].Quoted && t[i].Text == "{") { depth++; continue; }
            if (!t[i].Quoted && t[i].Text == "}") { depth--; continue; }
            if (depth == 0 && t[i].Text.Equals("LaunchOptions", StringComparison.OrdinalIgnoreCase) && i + 1 < close && t[i + 1].Quoted) return t[i + 1].Text;
            if (depth == 0 && i + 1 < close && t[i + 1].Quoted) i++;
        }
        return "";
    }

    /// <summary>The text with the app's launch options set (the app's entry is added if Steam hasn't made one).</summary>
    public static string Write(string vdf, int appId, string options)
    {
        var t = Tokens(vdf);
        var (open, close) = Block(t, AppsPath.Append(appId.ToString()).ToArray());
        if (open >= 0)
        {
            int depth = 0;
            for (int i = open + 1; i < close; i++)
            {
                if (!t[i].Quoted && t[i].Text == "{") { depth++; continue; }
                if (!t[i].Quoted && t[i].Text == "}") { depth--; continue; }
                if (depth == 0 && t[i].Text.Equals("LaunchOptions", StringComparison.OrdinalIgnoreCase) && i + 1 < close && t[i + 1].Quoted)
                    return vdf[..t[i + 1].Start] + Quote(options) + vdf[t[i + 1].End..];
                if (depth == 0 && i + 1 < close && t[i + 1].Quoted) i++;
            }
            // No launch options yet: add them as the block's first entry.
            var indent = Indent(vdf, t[open].Start);
            return vdf[..t[open].End] + "\n" + indent + "\t" + Quote("LaunchOptions") + "\t\t" + Quote(options) + vdf[t[open].End..];
        }
        var (aOpen, _) = Block(t, AppsPath);
        if (aOpen < 0) throw new InvalidOperationException("Steam's settings file doesn't look like it should. Nothing was changed.");
        var ind = Indent(vdf, t[aOpen].Start) + "\t";
        var entry = "\n" + ind + Quote(appId.ToString()) + "\n" + ind + "{\n" + ind + "\t" + Quote("LaunchOptions") + "\t\t" + Quote(options) + "\n" + ind + "}";
        return vdf[..t[aOpen].End] + entry + vdf[t[aOpen].End..];
    }

    static string Indent(string s, int pos)
    {
        int lineStart = s.LastIndexOf('\n', Math.Max(pos - 1, 0)) + 1;
        int i = lineStart;
        while (i < s.Length && s[i] is '\t' or ' ') i++;
        return s[lineStart..i];
    }

    // ───────── the options themselves ─────────

    /// <summary>Splits launch options into words, keeping "quoted parts" together.</summary>
    public static List<string> Words(string options) =>
        Regex.Matches(options ?? "", "\"[^\"]*\"|\\S+").Select(m => m.Value).ToList();

    /// <summary>
    /// The launch options with Pulse's choices in them: DirectX 11 (and no other renderer switch) when <paramref name="dx11"/>
    /// is set, and +fps_max N when <paramref name="fpsMax"/> is above 0. Everything else the user typed stays as it was.
    /// </summary>
    /// <summary>
    /// The launch options with Pulse's choices: DirectX 11, a frame cap, and a resolution (width 0 = the game's own;
    /// a resolution also adds -fullscreen, since a borderless window can't stretch). Everything else is kept.
    /// </summary>
    public static string Merge(string existing, bool dx11, int fpsMax, int width = -1, int height = -1)
    {
        var words = Words(existing);
        bool setRes = width >= 0;
        var kept = new List<string>();
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (w is "-dx11" or "-vulkan" or "-dx12") continue;
            if (w == "+fps_max") { if (i + 1 < words.Count && int.TryParse(words[i + 1], out _)) i++; continue; }
            if (setRes && w is "-w" or "-h" or "-width" or "-height") { if (i + 1 < words.Count && int.TryParse(words[i + 1], out _)) i++; continue; }
            if (setRes && w is "-fullscreen" or "-full" or "-windowed" or "-sw" or "-noborder") continue;
            kept.Add(w);
        }
        if (dx11) kept.Add("-dx11");
        if (fpsMax > 0) { kept.Add("+fps_max"); kept.Add(fpsMax.ToString()); }
        if (setRes && width > 0 && height > 0) { kept.Add("-fullscreen"); kept.Add("-w"); kept.Add(width.ToString()); kept.Add("-h"); kept.Add(height.ToString()); }
        return string.Join(" ", kept);
    }

    /// <summary>The resolution set in the launch options (0, 0 when none).</summary>
    public static (int Width, int Height) Resolution(string options)
    {
        var w = Words(options);
        int Num(params string[] keys)
        {
            foreach (var k in keys) { int i = w.IndexOf(k); if (i >= 0 && i + 1 < w.Count && int.TryParse(w[i + 1], out var n)) return n; }
            return 0;
        }
        int width = Num("-w", "-width"), height = Num("-h", "-height");
        return width > 0 && height > 0 ? (width, height) : (0, 0);
    }

    public static bool HasDx11(string options) => Words(options).Contains("-dx11");

    public static int FpsMax(string options)
    {
        var w = Words(options);
        int i = w.IndexOf("+fps_max");
        return i >= 0 && i + 1 < w.Count && int.TryParse(w[i + 1], out var n) ? n : 0;
    }
}
