using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Pulse.Core.Games;

/// <summary>
/// A game's own icon by its name ("Deadlock", "VALORANT"), for the clip library. Looked for, in order: the icon Pulse
/// saved from the game's program when it clipped it, Steam's own icon for the game on this PC, the installed game's
/// program (games Pulse knows), and its cover. Read from disk once and kept; call off the UI thread the first time.
/// </summary>
public static class GameIcons
{
    static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    static Dictionary<string, string> _steamApps;   // normalized name → app id

    /// <summary>Where icons saved from games' programs are kept.</summary>
    static string Dir => Path.Combine(TweakEngine.DataDir, "game-icons");

    static string Key(string name) => new string((name ?? "").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>The icon, or null when none was found (the library then shows a plain glyph).</summary>
    public static ImageSource For(string game)
    {
        if (string.IsNullOrWhiteSpace(game) || game == "Desktop") return null;
        lock (Cache) if (Cache.TryGetValue(game, out var hit)) return hit;
        ImageSource found = null;
        try { found = Saved(game) ?? Steam(game) ?? Known(game); } catch { }
        lock (Cache) Cache[game] = found;
        return found;
    }

    /// <summary>Remembers the icon of the game being clipped (from its program), so the library always has it.</summary>
    public static void SaveFrom(string game, int pid)
    {
        if (string.IsNullOrWhiteSpace(game) || pid <= 0) return;
        var file = Path.Combine(Dir, Key(game) + ".png");
        if (File.Exists(file)) return;
        try
        {
            string exe;
            using (var p = System.Diagnostics.Process.GetProcessById(pid)) exe = p.MainModule?.FileName;
            if (exe == null || Native.LargeIcon(exe, 64) is not BitmapSource icon) return;
            Directory.CreateDirectory(Dir);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(icon));
            using var f = File.Create(file);
            enc.Save(f);
            lock (Cache) Cache.Remove(game);
        }
        catch { } // anti-cheat protected games don't let their program be read: Steam's icon covers most of them
    }

    static ImageSource Saved(string game)
    {
        var file = Path.Combine(Dir, Key(game) + ".png");
        return File.Exists(file) ? Load(file) : null;
    }

    /// <summary>Steam keeps every installed game's icon in its own cache (librarycache).</summary>
    static ImageSource Steam(string game)
    {
        var apps = SteamApps();
        if (!apps.TryGetValue(Key(game), out var id)) return null;
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return null;
        var cache = Path.Combine(steam.Replace('/', '\\'), "appcache", "librarycache");
        // Older Steam: "<id>_icon.jpg". Newer: a folder per game, where the icon is the small file with a hash name.
        var flat = Path.Combine(cache, id + "_icon.jpg");
        if (File.Exists(flat)) return Load(flat);
        var dir = Path.Combine(cache, id);
        if (!Directory.Exists(dir)) return null;
        var icon = Directory.EnumerateFiles(dir, "*.jpg", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "^[0-9a-f]{40}$"))
            .OrderBy(f => new FileInfo(f).Length).FirstOrDefault();
        return icon != null ? Load(icon) : null;
    }

    /// <summary>Installed Steam games by name (from each library's app manifests).</summary>
    static Dictionary<string, string> SteamApps()
    {
        if (_steamApps != null) return _steamApps;
        var map = new Dictionary<string, string>();
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
            {
                var root = steam.Replace('/', '\\');
                var libs = new List<string> { Path.Combine(root, "steamapps") };
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
                foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
                    foreach (var acf in Directory.EnumerateFiles(lib, "appmanifest_*.acf"))
                    {
                        var text = File.ReadAllText(acf);
                        var id = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                        var name = Regex.Match(text, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value;
                        if (id.Length > 0 && name.Length > 0) map.TryAdd(Key(name), id);
                    }
            }
        }
        catch { }
        return _steamApps = map;
    }

    /// <summary>A game in Pulse's catalog: its installed program's icon.</summary>
    static ImageSource Known(string game)
    {
        var g = GameCatalog.All.FirstOrDefault(k => !k.IsGeneric && !k.IsAddTile && (k.IsNamed(game) || string.Equals(k.Name, game, StringComparison.OrdinalIgnoreCase)));
        return g == null ? null : GameArt.Find(g, true).icon;
    }

    static ImageSource Load(string file)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.DecodePixelWidth = 64;
        b.UriSource = new Uri(file);
        b.EndInit();
        b.Freeze();
        return b;
    }
}
