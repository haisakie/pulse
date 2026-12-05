using System.Diagnostics;

namespace Pulse.Core;

/// <summary>
/// Vanta has no installer: people run Pulse.exe from wherever the browser saved it (Downloads, the desktop). Anti-cheats
/// look twice at unsigned programs running from personal folders, because that's where cheats are run from (Lucid
/// says exactly that), so the first launch from such a place puts Vanta where installed apps live,
/// %LocalAppData%\Programs\Vanta (where Discord, Medal and VS Code install too), and restarts from there. The Start
/// menu, desktop, start-with-Windows and no-admin-prompt entries follow it; the downloaded copy is removed.
/// Settings and clips were never next to the exe, so nothing else moves. A "portable" file next to the exe opts out.
/// </summary>
public static class Install
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Vanta");
    public static string Exe => Path.Combine(Dir, "Vanta.exe");

    /// <summary>Should a Vanta running from <paramref name="exe"/> move itself to <see cref="Dir"/>?</summary>
    internal static bool ShouldMove(string exe, string installDir, string tempDir, IEnumerable<string> keepDirs)
    {
        if (string.IsNullOrEmpty(exe)) return false;
        var dir = Path.GetDirectoryName(Path.GetFullPath(exe))! + Path.DirectorySeparatorChar;
        bool Under(string root) => !string.IsNullOrEmpty(root) && dir.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        // Installed already. A Pulse.exe there (installed by v0.7.9) becomes Vanta.exe, so Task Manager and anti-cheats see Vanta.
        if (Under(installDir)) return !Path.GetFileName(exe).Equals("Vanta.exe", StringComparison.OrdinalIgnoreCase) && !Updater.IsStagedName(Path.GetFileName(exe));
        if (Under(tempDir) || keepDirs.Any(Under)) return false;        // an update swap, or put in Program Files by hand
        if (Updater.IsStagedName(Path.GetFileName(exe))) return false;
        // A build from source (bin\Debug, bin\Release, a publish folder) runs where it was built.
        if (dir.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) || dir.Contains(@"\publish\", StringComparison.OrdinalIgnoreCase)) return false;
        if (File.Exists(Path.Combine(dir, "portable")) || File.Exists(Path.Combine(dir, "portable.txt"))) return false;
        return true;
    }

    /// <summary>
    /// Copies this Vanta into place (unless a same-or-newer one is there already), starts it and returns true, so this
    /// copy closes. False: stay here (already installed, a test run, opted out, or the copy didn't work).
    /// </summary>
    public static bool MoveIfNeeded(string[] args)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("CI") != null || args.Contains("--no-install", StringComparer.OrdinalIgnoreCase)) return false;
            var exe = Environment.ProcessPath;
            var keep = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            if (!ShouldMove(exe, Dir, Path.GetTempPath(), keep)) return false;
            Directory.CreateDirectory(Dir);
            // An installed Vanta that auto-updated past this download is kept, not replaced with the older one.
            if (!File.Exists(Exe) || Newer(exe!, Exe))
            {
                var tmp = Exe + ".new";
                File.Copy(exe!, tmp, true);
                File.Move(tmp, Exe, true);   // fails if the installed one is running: then this copy just keeps running
            }
            var tools = Path.Combine(Path.GetDirectoryName(exe)!, "tools");
            if (Directory.Exists(tools)) CopyDir(tools, Path.Combine(Dir, "tools"));
            Elevation.Follow(exe!, Exe);
            var rest = args.Where(a => !a.Equals("--restarted", StringComparison.OrdinalIgnoreCase)).Select(a => "\"" + a + "\"");
            Process.Start(new ProcessStartInfo(Exe, string.Join(" ", rest.Append("--moved-from").Append("\"" + exe + "\"")))
            { UseShellExecute = false, WorkingDirectory = Dir });
            return true;
        }
        catch { return false; }
    }

    /// <summary>In the installed copy: remove the download it came from, and put a shortcut where it was on the desktop.</summary>
    public static void Tidy(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals("--moved-from", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return;
        var old = args[i + 1];
        var exe = Environment.ProcessPath;
        _ = Task.Run(async () =>
        {
            try
            {
                if (string.IsNullOrEmpty(old) || string.Equals(Path.GetFullPath(old), exe, StringComparison.OrdinalIgnoreCase)) return;
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(old)), desktop, StringComparison.OrdinalIgnoreCase))
                {
                    StartMenu.EnsureDesktop();
                    TweakEngine.State.Settings.DesktopShortcut = true;
                    TweakEngine.Save();
                }
                // Only a copy of Vanta itself, no newer than this one (never some other program with the same name).
                if (!File.Exists(old) || !IsVanta(old) || Newer(old, exe!)) return;
                for (int t = 0; t < 20 && File.Exists(old); t++)
                {
                    try { File.Delete(old); } catch { await Task.Delay(500); }
                }
                TweakEngine.AddLog("app", $"Installed to {Dir} (anti-cheats trust programs there more than ones run from Downloads)");
            }
            catch { }
        });
    }

    static bool IsVanta(string file)
    {
        var v = FileVersionInfo.GetVersionInfo(file);
        var mine = FileVersionInfo.GetVersionInfo(Environment.ProcessPath!);
        return string.Equals(v.ProductName, mine.ProductName, StringComparison.Ordinal) && string.Equals(v.OriginalFilename, mine.OriginalFilename, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Is <paramref name="a"/> a newer build than <paramref name="b"/>?</summary>
    static bool Newer(string a, string b)
    {
        static Version V(string f) => Version.TryParse(FileVersionInfo.GetVersionInfo(f).FileVersion, out var v) ? v : new Version(0, 0);
        return V(a) > V(b);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) try { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); } catch { }
        foreach (var d in Directory.EnumerateDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
