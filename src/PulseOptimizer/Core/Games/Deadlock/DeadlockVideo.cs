using System.Text;
using System.Text.RegularExpressions;

namespace Pulse.Core.Games.Deadlock;

/// <summary>
/// Pulse's FPS config: Deadlock's own video settings (video.txt, the file its Video menu saves to), set to turn off the
/// effects that cost the most frames for the least picture. It's the player's settings file, not gameinfo.gi, so
/// matchmaking doesn't mind it. Textures, resolution, upscaling and anti-aliasing are left as the player has them.
/// The first time, Pulse keeps a copy of each file so Undo puts back exactly what was there.
/// </summary>
public static class DeadlockVideo
{
    /// <summary>The settings Pulse sets. Names from Deadlock's own video.txt (as of the City Never Sleeps update).</summary>
    public static readonly (string Key, string Value)[] Config =
    {
        ("setting.useadvanced", "1"),                         // the advanced settings below only apply with this on
        ("setting.mat_vsync", "0"),                           // V-Sync off: less input lag
        ("setting.r_low_latency", "1"),                       // NVIDIA Reflex on
        ("setting.r_depth_of_field", "false"),
        ("setting.r_citadel_motion_blur", "0"),
        ("setting.r_citadel_ssao", "0"),                      // ambient occlusion: a big cost, little to see in a fight
        ("setting.r_citadel_distancefield_ao_quality", "0"),
        ("setting.r_citadel_distancefield_shadows", "false"), // the far, soft shadows; near shadows stay
        ("setting.r_citadel_shadow_quality", "0"),            // shadows on, at low
        ("setting.r_area_lights", "0"),
        ("setting.r_arealights", "false"),
        ("setting.r_screen_space_shadows", "false"),
        ("setting.r_citadel_distancefield_reflections", "false"),
        ("setting.r_citadel_fog_quality", "0"),               // fog at low
        ("setting.csm_viewmodel_shadows", "0"),               // your own gun's shadow
        ("setting.r_particle_shadows", "0"),
        ("setting.r_particle_cables_cast_shadows", "0"),
        ("setting.r_citadel_half_res_noisy_effects", "true"), // smoke and sparks drawn at half size
    };

    /// <summary>Deadlock's video.txt files that exist: the game's cfg folder and each Steam account's own copy.</summary>
    public static List<string> Files()
    {
        var list = new List<string>();
        if (DeadlockMods.Citadel != null) list.Add(Path.Combine(DeadlockMods.Citadel, "cfg", "video.txt"));
        try
        {
            var users = SteamLaunch.SteamDir is { } steam ? Path.Combine(steam, "userdata") : null;
            if (users != null && Directory.Exists(users))
                foreach (var u in Directory.GetDirectories(users))
                    list.Add(Path.Combine(u, DeadlockMods.AppId.ToString(), "local", "cfg", "video.txt"));
        }
        catch { }
        return list.Where(File.Exists).ToList();
    }

    /// <summary>The text with each setting changed to Pulse's value (added inside the block when it's missing).</summary>
    public static string With(string text, IEnumerable<(string Key, string Value)> settings)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        foreach (var (key, value) in settings)
        {
            var re = new Regex("^(\\s*)\"" + Regex.Escape(key) + "\"(\\s+)\"[^\"\\r\\n]*\"", RegexOptions.Multiline);
            if (re.IsMatch(text))
            {
                text = re.Replace(text, m => m.Groups[1].Value + "\"" + key + "\"" + m.Groups[2].Value + "\"" + value + "\"");
                continue;
            }
            int end = text.LastIndexOf('}');
            if (end < 0) return null; // not a settings file Pulse understands
            int lineStart = text.LastIndexOf('\n', Math.Max(0, end - 1)) + 1;
            text = text[..lineStart] + "\t\"" + key + "\"\t\t\"" + value + "\"" + nl + text[lineStart..];
        }
        return text;
    }

    public static string Read(string text, string key)
    {
        var m = Regex.Match(text, "^\\s*\"" + Regex.Escape(key) + "\"\\s+\"([^\"\\r\\n]*)\"", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>True when every one of Pulse's settings is in the text.</summary>
    public static bool Has(string text) => Config.All(c => Read(text, c.Key) == c.Value);

    static string Backup(string file) =>
        Path.Combine(DeadlockMods.Root, "video-backup", Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(file.ToLowerInvariant())))[..12] + ".txt");

    public static bool Applied
    {
        get { try { var f = Files(); return f.Count > 0 && f.All(x => Has(File.ReadAllText(x))); } catch { return false; } }
    }

    public static bool CanUndo => Files().Any(f => File.Exists(Backup(f)));

    /// <summary>Puts Pulse's settings in every video.txt. Returns an error to show, or null.</summary>
    public static string Apply()
    {
        if (DeadlockMods.GameRunning) return "Close Deadlock first: it saves its settings when it closes and would write over these.";
        var files = Files();
        if (files.Count == 0) return "Deadlock's settings file wasn't found. Start Deadlock once and close it, then try again.";
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            var next = With(text, Config);
            if (next == null) return "Deadlock's settings file looks different from what Pulse knows, so Pulse left it alone.";
            var b = Backup(f);
            Directory.CreateDirectory(Path.GetDirectoryName(b));
            if (!File.Exists(b)) File.Copy(f, b); // the first copy is the player's own settings
            if (next != text) File.WriteAllText(f, next);
        }
        return null;
    }

    /// <summary>Puts back the values Pulse changed, from the copy taken before; anything else changed since is kept.</summary>
    public static string Undo()
    {
        if (DeadlockMods.GameRunning) return "Close Deadlock first: it saves its settings when it closes and would write over these.";
        foreach (var f in Files())
        {
            var b = Backup(f);
            if (!File.Exists(b)) continue;
            var next = Restored(File.ReadAllText(f), File.ReadAllText(b));
            if (next != null) File.WriteAllText(f, next);
            File.Delete(b);
        }
        return null;
    }

    /// <summary>The current text with each of Pulse's settings back to its value in <paramref name="before"/>.</summary>
    public static string Restored(string now, string before) =>
        With(now, Config.Select(c => (c.Key, Read(before, c.Key))).Where(c => c.Item2 != null));
}
