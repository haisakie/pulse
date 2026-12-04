using System.Text.RegularExpressions;

namespace Pulse.Core.Games.Deadlock;

/// <summary>One mod installed through Pulse.</summary>
public class DlMod
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>GameBanana's number for it (0 for a file the user added).</summary>
    public int BananaId { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>Pulse's copy of its preview picture (a file name in the mod's folder), or "".</summary>
    public string Picture { get; set; } = "";
    /// <summary>Its .vpk files, as they came (file names in Pulse's copy of the mod).</summary>
    public List<string> Files { get; set; } = new();
    public bool Enabled { get; set; } = true;
    public long Bytes { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
    /// <summary>GameBanana's file date of the version installed (Unix seconds), to spot updates.</summary>
    public long Version { get; set; }
}

/// <summary>The Deadlock page's settings.</summary>
public class DeadlockSettings
{
    /// <summary>Mods in load order: the first one wins when two change the same thing.</summary>
    public List<DlMod> Mods { get; set; } = new();
    /// <summary>The game files Pulse put in citadel\addons (pakNN_dir.vpk and their parts), so it only ever removes its own.</summary>
    public List<string> Written { get; set; } = new();
    /// <summary>The notice about mods was read.</summary>
    public bool ModsNoticeSeen { get; set; }
    /// <summary>The hero last picked under Best builds (deadlock-api.com's hero id).</summary>
    public int BuildsHero { get; set; }
    /// <summary>The r_aspectratio an earlier Pulse put in gameinfo.gi. No longer written: Deadlock blocks matchmaking for ConVar changes.</summary>
    public double WideView { get; set; }
    /// <summary>An earlier Pulse wrote r_aspectratio, so this one takes it out again (and only its own).</summary>
    public bool WideViewWritten { get; set; }
    /// <summary>Show mods marked as having adult content in the browser.</summary>
    public bool ShowRated { get; set; }
}

/// <summary>
/// Deadlock mods the way the game loads them: .vpk files in game\citadel\addons named pak01_dir.vpk, pak02_dir.vpk…
/// (lower numbers win), and one line in game\citadel\gameinfo.gi that tells the game to read that folder. Pulse keeps
/// its own copy of every mod, writes the numbered files from that copy in the order you choose, never touches files it
/// didn't write, and puts the gameinfo.gi line back when a game update replaces the file.
/// </summary>
public static class DeadlockMods
{
    public const int AppId = 1422450;
    public const string AddonsLine = "Game\t\t\t\tcitadel/addons";

    public static DeadlockSettings S => TweakEngine.State.Deadlock ??= new DeadlockSettings();
    public static string Root => Path.Combine(TweakEngine.DataDir, "deadlock");
    public static string Store => Path.Combine(Root, "mods");

    static string _dir;
    /// <summary>Deadlock's install folder (…\steamapps\common\Deadlock), or null.</summary>
    public static string GameDir => _dir ??= Live.GsiServer.SteamGameDir(AppId);
    public static void Forget() => _dir = null;
    public static string Citadel => GameDir == null ? null : Path.Combine(GameDir, "game", "citadel");
    public static string GameInfo => Citadel == null ? null : Path.Combine(Citadel, "gameinfo.gi");
    public static string Addons => Citadel == null ? null : Path.Combine(Citadel, "addons");
    public static bool Installed => GameInfo != null && File.Exists(GameInfo);
    public static bool GameRunning => System.Diagnostics.Process.GetProcessesByName("deadlock").Length > 0;

    // ───────── gameinfo.gi ─────────

    /// <summary>Does this gameinfo.gi text already read citadel/addons (on a line that isn't commented out)?</summary>
    public static bool ReadsAddons(string text) =>
        text.Split('\n').Any(l => !l.TrimStart().StartsWith("//") && Regex.IsMatch(l, @"^\s*Game\s+""?citadel/addons""?\s*(//.*)?$", RegexOptions.IgnoreCase));

    /// <summary>
    /// gameinfo.gi with "Game citadel/addons" as the first line of its SearchPaths block, so mods load before the game's
    /// own files. Unchanged when it's already there; null when there's no SearchPaths block (an unknown format: left alone).
    /// </summary>
    public static string WithAddons(string text)
    {
        if (ReadsAddons(text)) return text;
        var m = Regex.Match(text, @"^(?<indent>[ \t]*)SearchPaths\b[^\n{]*\r?\n?[ \t]*\{[^\n]*\n", RegexOptions.Multiline);
        if (!m.Success) return null;
        string indent = m.Groups["indent"].Value + "\t";
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        return text[..(m.Index + m.Length)] + indent + AddonsLine + nl + text[(m.Index + m.Length)..];
    }

    /// <summary>gameinfo.gi without the line Pulse adds (for turning every mod off).</summary>
    public static string WithoutAddons(string text) =>
        Regex.Replace(text, @"^[ \t]*Game[ \t]+""?citadel/addons""?[ \t]*\r?\n", "", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>"FOV slider (up to 150)" by 0ranges_, on GameBanana: a mod file, so it works with matchmaking.</summary>
    public const int FovMod = 727968;

    /// <summary>The 4:3 and HUD size fix (MIT licensed, by Vergir), on GameBanana.</summary>
    public const int HudFixMod = 728787;

    // ───────── settings in gameinfo.gi's ConVars block ─────────

    static readonly Regex ConVarsOpen = new(@"^[ \t]*ConVars\b[^\n{]*\r?\n?[ \t]*\{[^\n]*\n", RegexOptions.Multiline);

    static Regex ConVarLine(string name) =>
        new(@"^[ \t]*""?" + Regex.Escape(name) + @"""?\s+(""[^""\r\n]*""|\{[^}\r\n]*\})[ \t]*(//[^\r\n]*)?\r?\n", RegexOptions.Multiline);

    /// <summary>gameinfo.gi with <paramref name="name"/> set to <paramref name="value"/> in its ConVars block (replaced if there, else added first). Null when there's no ConVars block.</summary>
    public static string WithConVar(string text, string name, string value)
    {
        var open = ConVarsOpen.Match(text);
        if (!open.Success) return null;
        int start = open.Index + open.Length, end = BlockEnd(text, start);
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        string indent = Regex.Match(text[open.Index..], @"^[ \t]*").Value + "\t";
        string entry = indent + "\"" + name + "\"\t\t\"" + value + "\"" + nl;
        var m = ConVarLine(name).Match(text, start);
        if (m.Success && m.Index < end) return text[..m.Index] + entry + text[(m.Index + m.Length)..];
        return text[..start] + entry + text[start..];
    }

    /// <summary>gameinfo.gi without <paramref name="name"/> in its ConVars block.</summary>
    public static string WithoutConVar(string text, string name)
    {
        var open = ConVarsOpen.Match(text);
        if (!open.Success) return text;
        int start = open.Index + open.Length, end = BlockEnd(text, start);
        var m = ConVarLine(name).Match(text, start);
        return m.Success && m.Index < end ? text[..m.Index] + text[(m.Index + m.Length)..] : text;
    }

    public static string ReadConVar(string text, string name)
    {
        var open = ConVarsOpen.Match(text);
        if (!open.Success) return null;
        int start = open.Index + open.Length, end = BlockEnd(text, start);
        var m = ConVarLine(name).Match(text, start);
        return m.Success && m.Index < end ? m.Groups[1].Value.Trim('"') : null;
    }

    /// <summary>Where the block whose "{" ends just before <paramref name="from"/> closes.</summary>
    static int BlockEnd(string text, int from)
    {
        int depth = 1;
        for (int i = from; i < text.Length; i++)
        {
            if (text[i] == '"') { int j = text.IndexOf('"', i + 1); if (j < 0) break; i = j; continue; }
            if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/') { int j = text.IndexOf('\n', i); if (j < 0) break; i = j; continue; }
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return i;
        }
        return text.Length;
    }

    /// <summary>
    /// The gameinfo.gi text with what Pulse keeps in it: only the mods line in SearchPaths. Since March 2026 Deadlock
    /// refuses matchmaking when anything in ConVars is changed, so Pulse never writes there, and takes out the one line
    /// an earlier Pulse put there for a wider view.
    /// </summary>
    public static string Patched(string text)
    {
        bool want = S.Mods.Any(m => m.Enabled) || Unmanaged().Count > 0;
        var next = want ? WithAddons(text) ?? text : text;
        return S.WideViewWritten ? WithoutConVar(next, "r_aspectratio") : next;
    }

    /// <summary>Makes sure gameinfo.gi has what Pulse keeps in it (the mods line). True when it changed the file.</summary>
    public static bool KeepPatched()
    {
        if (!Installed) return false;
        var text = File.ReadAllText(GameInfo);
        var next = Patched(text);
        if (next == null || next == text)
        {
            if (S.WideViewWritten && ReadConVar(text, "r_aspectratio") == null) { S.WideViewWritten = false; S.WideView = 0; TweakEngine.Save(); }
            return false;
        }
        var backup = Path.Combine(Root, "gameinfo.gi.original");
        Directory.CreateDirectory(Root);
        File.Copy(GameInfo, backup, overwrite: true);
        File.WriteAllText(GameInfo, next);
        if (S.WideViewWritten) { S.WideViewWritten = false; S.WideView = 0; }
        TweakEngine.Save();
        return true;
    }

    static FileSystemWatcher _watch;

    /// <summary>Keeps gameinfo.gi reading the mods folder: now, and whenever a game update replaces it.</summary>
    public static void Watch()
    {
        try
        {
            if (!Installed) return;
            if (S.Mods.Count == 0 && Unmanaged().Count == 0 && !S.WideViewWritten) return;
            if (KeepPatched()) TweakEngine.AddLog("deadlock", "A Deadlock update had turned mods off; Vanta turned them back on.");
            if (_watch != null) return;
            _watch = new FileSystemWatcher(Citadel, "gameinfo.gi") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            var timer = new System.Threading.Timer(_ =>
            {
                try { if (KeepPatched()) TweakEngine.AddLog("deadlock", "A Deadlock update had turned mods off; Vanta turned them back on."); } catch { }
            });
            FileSystemEventHandler later = (_, _) => timer.Change(3000, Timeout.Infinite); // let Steam finish writing
            _watch.Changed += later;
            _watch.Created += later;
            _watch.Renamed += (_, _) => timer.Change(3000, Timeout.Infinite);
            _watch.EnableRaisingEvents = true;
        }
        catch { }
    }

    // ───────── the numbered files ─────────

    static readonly Regex PakName = new(@"^pak(\d{2})_(dir|\d{3})\.vpk$", RegexOptions.IgnoreCase);

    /// <summary>pak files in citadel\addons that Pulse didn't put there (from another mod manager or by hand).</summary>
    public static List<string> Unmanaged()
    {
        if (Addons == null || !Directory.Exists(Addons)) return new();
        var ours = new HashSet<string>(S.Written, StringComparer.OrdinalIgnoreCase);
        return Directory.GetFiles(Addons, "*.vpk").Select(Path.GetFileName).Where(f => !ours.Contains(f)).OrderBy(f => f).ToList();
    }

    /// <summary>
    /// Groups a mod's .vpk files into packs: "x_dir.vpk" with its numbered parts "x_000.vpk", "x_001.vpk"… A file
    /// without "_dir" stands alone.
    /// </summary>
    public static List<List<string>> Packs(IEnumerable<string> files)
    {
        var packs = new List<List<string>>();
        var list = files.ToList();
        foreach (var dir in list.Where(f => f.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase)))
        {
            var stem = dir[..^"_dir.vpk".Length];
            var pack = new List<string> { dir };
            pack.AddRange(list.Where(f => Regex.IsMatch(f, "^" + Regex.Escape(stem) + @"_\d{3}\.vpk$", RegexOptions.IgnoreCase)).OrderBy(f => f));
            packs.Add(pack);
        }
        var used = packs.SelectMany(p => p).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in list.Where(f => !used.Contains(f))) packs.Add(new List<string> { f });
        return packs;
    }

    /// <summary>
    /// The game file names for every pack of the enabled mods, in order, numbered from 01 and skipping numbers taken by
    /// files Pulse didn't write. Returns (mod id, source file, game file name).
    /// </summary>
    public static List<(string ModId, string Source, string Target)> Plan(IEnumerable<DlMod> mods, IEnumerable<string> taken)
    {
        var busy = new HashSet<int>(taken.Select(f => PakName.Match(f)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)));
        var plan = new List<(string, string, string)>();
        int n = 1;
        foreach (var mod in mods.Where(m => m.Enabled))
        {
            foreach (var pack in Packs(mod.Files))
            {
                while (busy.Contains(n)) n++;
                if (n > 99) return plan; // the game reads pak01 to pak99
                foreach (var f in pack)
                {
                    var part = f.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase) || pack.Count == 1 ? "dir" : Regex.Match(f, @"_(\d{3})\.vpk$", RegexOptions.IgnoreCase).Groups[1].Value;
                    plan.Add((mod.Id, f, $"pak{n:00}_{part}.vpk"));
                }
                busy.Add(n);
            }
        }
        return plan;
    }

    /// <summary>Writes the enabled mods into the game in order (and removes the files of mods turned off).</summary>
    public static string Apply()
    {
        if (!Installed) return "Deadlock wasn't found on this PC.";
        if (GameRunning) return "Close Deadlock first: it reads mods when it starts.";
        Directory.CreateDirectory(Addons);
        // Take out only what Pulse wrote last time.
        foreach (var f in S.Written.ToList())
        {
            var p = Path.Combine(Addons, f);
            try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { return "A mod file is in use. Close Deadlock and try again."; }
        }
        S.Written.Clear();
        var plan = Plan(S.Mods, Unmanaged());
        foreach (var (id, src, target) in plan)
        {
            var from = Path.Combine(Store, id, src);
            if (!File.Exists(from)) continue;
            File.Copy(from, Path.Combine(Addons, target), overwrite: true);
            S.Written.Add(target);
        }
        KeepPatched();
        if (_watch == null) Watch();
        if (!S.Mods.Any(m => m.Enabled) && Unmanaged().Count == 0 && Installed)
        {
            var text = File.ReadAllText(GameInfo);
            var without = WithoutAddons(text);
            if (without != text) File.WriteAllText(GameInfo, without);
        }
        TweakEngine.Save();
        return null;
    }

    /// <summary>Adds a mod from an archive or .vpk files on disk (copied into Pulse's own folder). Returns the mod, or an error.</summary>
    public static (DlMod Mod, string Error) Add(IEnumerable<string> paths, DlMod info)
    {
        var mod = info ?? new DlMod();
        var dir = Path.Combine(Store, mod.Id);
        Directory.CreateDirectory(dir);
        foreach (var path in paths)
        {
            if (path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)) CopyVpk(path, Path.GetFileName(path), dir, mod);
            else
            {
                try { Archives.ExtractVpks(path, (name, open) => { using var s = open(); CopyVpk(s, name, dir, mod); }); }
                catch (Exception) { RemoveDir(dir); return (null, "Couldn't open that download. It may be damaged: try downloading it again."); }
            }
            if (string.IsNullOrEmpty(info?.Name) && mod.Name.Length == 0) mod.Name = Path.GetFileNameWithoutExtension(path);
        }
        if (mod.Files.Count == 0) { RemoveDir(dir); return (null, "There's no .vpk file in it, so it isn't a Deadlock mod Vanta can install."); }
        mod.Bytes = mod.Files.Sum(f => new FileInfo(Path.Combine(dir, f)).Length);
        S.Mods.Insert(0, mod);
        TweakEngine.Save();
        return (mod, null);
    }

    static void CopyVpk(string path, string name, string dir, DlMod mod)
    {
        using var s = File.OpenRead(path);
        CopyVpk(s, name, dir, mod);
    }

    static void CopyVpk(Stream s, string name, string dir, DlMod mod)
    {
        name = Path.GetFileName(name);
        if (mod.Files.Contains(name, StringComparer.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name) + "-" + mod.Files.Count + ".vpk";
        using (var f = File.Create(Path.Combine(dir, name))) s.CopyTo(f);
        mod.Files.Add(name);
    }

    public static string Remove(DlMod mod)
    {
        S.Mods.Remove(mod);
        var err = Installed && !GameRunning ? Apply() : null;
        RemoveDir(Path.Combine(Store, mod.Id));
        TweakEngine.Save();
        return err;
    }

    static void RemoveDir(string dir)
    {
        // Only ever Pulse's own copy of a mod, inside its own folder.
        if (!Path.GetFullPath(dir).StartsWith(Path.GetFullPath(Store) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    /// <summary>Is everything in the game as Pulse last wrote it (and does the game read the folder)?</summary>
    public static bool InGame()
    {
        if (!Installed) return false;
        if (S.Mods.Any(m => m.Enabled) && !ReadsAddons(File.ReadAllText(GameInfo))) return false;
        return Plan(S.Mods, Unmanaged()).All(p => File.Exists(Path.Combine(Addons, p.Target))) && S.Written.Count == Plan(S.Mods, Unmanaged()).Count;
    }

    /// <summary>Deletes a finished download (Pulse keeps the .vpk files it took out of it).</summary>
    public static void DropDownload(string path)
    {
        var dir = Path.GetFullPath(Path.Combine(Root, "downloads")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(path).StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static string PicturePath(DlMod m) => string.IsNullOrEmpty(m.Picture) ? null : Path.Combine(Store, m.Id, m.Picture);
}

/// <summary>Opens the archives mods come in (.zip, .7z, .rar) and hands over each .vpk inside.</summary>
public static class Archives
{
    public static void ExtractVpks(string archive, Action<string, Func<Stream>> each)
    {
        using var a = SharpCompress.Archives.ArchiveFactory.Open(archive);
        foreach (var e in a.Entries)
        {
            if (e.IsDirectory || e.Key == null || !e.Key.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)) continue;
            each(e.Key, e.OpenEntryStream);
        }
    }
}
