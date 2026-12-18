using System.Text;
using System.Text.RegularExpressions;

namespace Pulse.Core.Poe2;

public enum PoeEventKind { Area, AreaLevel, LevelUp, Died }

/// <summary>One thing Path of Exile 2 wrote to its log.</summary>
public sealed record PoeEvent(PoeEventKind Kind, DateTime Time, string Name = "", int Level = 0, string Class = "", string Code = "");

/// <summary>
/// Path of Exile 2's own log (logs\Client.txt in the game folder), the file trade and leveling tools have read for
/// years: the areas you enter, their level, level-ups and deaths. Only these lines are read; chat lines never are.
/// Nothing in the game is touched.
/// </summary>
public sealed class PoeLog : IDisposable
{
    static readonly Regex AreaRx = new(@"\[SCENE\] Set Source \[(?<name>[^\]]+)\]", RegexOptions.Compiled);
    static readonly Regex AreaLevelRx = new(@"Generating level (?<lvl>\d+) area ""(?<code>[^""]+)""", RegexOptions.Compiled);
    static readonly Regex LevelRx = new(@"\] : (?<name>[^\s:]+) \((?<cls>[^)]+)\) is now level (?<lvl>\d+)\s*$", RegexOptions.Compiled);
    static readonly Regex DiedRx = new(@"\] : (?<name>[^\s:]+) has been slain\.\s*$", RegexOptions.Compiled);
    static readonly Regex TimeRx = new(@"^(\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2})", RegexOptions.Compiled);

    /// <summary>Reads one log line; null for anything else (chat, loading, graphics).</summary>
    public static PoeEvent Parse(string line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        var t = TimeRx.Match(line) is { Success: true } tm && DateTime.TryParseExact(tm.Groups[1].Value, "yyyy/MM/dd HH:mm:ss", null, System.Globalization.DateTimeStyles.AssumeLocal, out var d) ? d : DateTime.Now;
        // Chat ("#", "$", "@" channels, "&" guild) is never read: those lines have the speaker then a colon.
        Match m;
        if ((m = AreaRx.Match(line)).Success)
        {
            var name = m.Groups["name"].Value;
            return name is "(null)" or "(unknown)" ? null : new PoeEvent(PoeEventKind.Area, t, name);
        }
        if ((m = AreaLevelRx.Match(line)).Success) return new PoeEvent(PoeEventKind.AreaLevel, t, Level: int.Parse(m.Groups["lvl"].Value), Code: m.Groups["code"].Value);
        if ((m = LevelRx.Match(line)).Success) return new PoeEvent(PoeEventKind.LevelUp, t, m.Groups["name"].Value, int.Parse(m.Groups["lvl"].Value), m.Groups["cls"].Value);
        if ((m = DiedRx.Match(line)).Success) return new PoeEvent(PoeEventKind.Died, t, m.Groups["name"].Value);
        return null;
    }

    /// <summary>Where the log is: next to the running game, or in the usual install folders.</summary>
    public static string Find(string gameExe = null)
    {
        var tries = new List<string>();
        if (!string.IsNullOrEmpty(gameExe)) tries.Add(Path.Combine(Path.GetDirectoryName(gameExe) ?? "", "logs", "Client.txt"));
        try
        {
            var ggg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Grinding Gear Games");
            if (Directory.Exists(ggg))
                foreach (var dir in Directory.GetDirectories(ggg, "Path of Exile 2*")) tries.Add(Path.Combine(dir, "logs", "Client.txt"));
        }
        catch { }
        foreach (var lib in SteamLibraries()) tries.Add(Path.Combine(lib, "steamapps", "common", "Path of Exile 2", "logs", "Client.txt"));
        return tries.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    static IEnumerable<string> SteamLibraries()
    {
        var list = new List<string>();
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (k?.GetValue("SteamPath") is string steam)
            {
                list.Add(steam);
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), @"""path""\s+""([^""]+)"""))
                        list.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }
        catch { }
        return list.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    readonly string _path;
    long _pos;
    readonly StringBuilder _partial = new();

    /// <summary>Follows the log from its current end (what happened before Vanta looked isn't replayed).</summary>
    public PoeLog(string path)
    {
        _path = path;
        try { _pos = new FileInfo(path).Length; } catch { _pos = 0; }
    }

    /// <summary>New events since the last call.</summary>
    public List<PoeEvent> Read()
    {
        var events = new List<PoeEvent>();
        try
        {
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < _pos) _pos = 0; // the game started a new log
            if (fs.Length == _pos) return events;
            fs.Seek(_pos, SeekOrigin.Begin);
            var buf = new byte[Math.Min(fs.Length - _pos, 4 * 1024 * 1024)];
            int n = fs.Read(buf, 0, buf.Length);
            _pos += n;
            _partial.Append(Encoding.UTF8.GetString(buf, 0, n));
            var text = _partial.ToString();
            int last = text.LastIndexOf('\n');
            if (last < 0) return events;
            _partial.Clear().Append(text[(last + 1)..]);
            foreach (var line in text[..last].Split('\n'))
                if (Parse(line.TrimEnd('\r')) is { } e) events.Add(e);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return events;
    }

    public void Dispose() { }
}
