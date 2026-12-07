using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pulse.Ui;

namespace Pulse.Core.Declutter;

/// <summary>Why something on the Clean slate list stays.</summary>
public enum SlateKeep { No, Chosen, Needed, Vanta, System }

/// <summary>One program on the Clean slate list: kept (by you, or because something you keep needs it) or removed.</summary>
public class SlateItem : Observable
{
    public AppEntry App { get; init; }
    public string Name => App.Name;
    public string Detail { get; set; } = "";

    SlateKeep _keep;
    public SlateKeep Keep { get => _keep; set { if (Set(ref _keep, value)) { Raise(nameof(Kept)); Raise(nameof(Locked)); } } }
    public bool Kept => _keep != SlateKeep.No;
    /// <summary>Kept for a reason the user can't untick here (Vanta itself, or a companion of something kept).</summary>
    public bool Locked => _keep is SlateKeep.Vanta or SlateKeep.Needed or SlateKeep.System;
}

/// <summary>What a Clean slate run did.</summary>
public class SlateReport
{
    public List<string> Removed { get; } = new();
    public List<(string Name, string Why)> Failed { get; } = new();
    public long Freed { get; set; }
    public int StartupOff { get; set; }
    public int TasksOff { get; set; }
    public int ServicesOff { get; set; }
    public long FoldersRecycled { get; set; }
}

/// <summary>
/// Clean slate: pick the programs you keep, and Vanta removes everything else that's installed, properly. It runs each
/// program's own uninstaller (quietly where the uninstaller allows it), then turns off what uninstallers usually leave
/// behind: startup entries, scheduled tasks and services that still point into the program's folder, and sends the
/// leftover folder to the Recycle Bin. Windows itself and your settings aren't touched, so nothing has to be set up again.
/// Shared runtimes, drivers and anti-cheat never appear on the list (see DeclutterEngine.IsRuntime), and a restore point
/// is made first.
/// </summary>
public static class CleanSlate
{
    /// <summary>Programs that come with something you keep. Keep the first, and the rest stay too.</summary>
    internal static readonly (string Keep, string[] Also)[] Companions =
    {
        ("VALORANT", new[] { "Riot Client", "Riot Vanguard" }),
        ("League of Legends", new[] { "Riot Client", "Riot Vanguard" }),
        ("Riot Client", new[] { "Riot Vanguard" }),
        ("Fortnite", new[] { "Epic Games Launcher", "Epic Online Services" }),
        ("Rocket League", new[] { "Epic Games Launcher", "Epic Online Services" }),
        ("Epic Games Launcher", new[] { "Epic Online Services" }),
        ("Overwatch", new[] { "Battle.net" }),
        ("Call of Duty", new[] { "Battle.net", "Steam" }),
        ("Apex Legends", new[] { "EA app", "Steam" }),
        ("Spotify", Array.Empty<string>()),
        ("Discord", Array.Empty<string>()),
    };

    /// <summary>Names that are Vanta itself.</summary>
    internal static bool IsVanta(string name) =>
        name.StartsWith("Vanta", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Pulse Optimizer", StringComparison.OrdinalIgnoreCase);

    /// <summary>A Steam game (its uninstall goes through steam://), which comes and goes with Steam.</summary>
    internal static bool IsSteamGame(AppEntry a) =>
        (a.RemoveKey ?? "").Contains("steam://", StringComparison.OrdinalIgnoreCase);

    static bool Matches(string name, string pattern) =>
        name.Equals(pattern, StringComparison.OrdinalIgnoreCase) || name.StartsWith(pattern + " ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The full list, with what stays: everything named in <paramref name="chosen"/>, Vanta, companions of kept programs,
    /// and Steam games when Steam stays (untick a game to remove it anyway).
    /// </summary>
    public static List<SlateItem> Build(IEnumerable<AppEntry> apps, ISet<string> chosen)
    {
        var items = apps.Select(a => new SlateItem { App = a }).ToList();
        foreach (var it in items)
        {
            if (IsVanta(it.Name)) { it.Keep = SlateKeep.Vanta; it.Detail = "Vanta itself"; }
            else if (it.App.Kind == "Protected") { it.Keep = SlateKeep.System; it.Detail = it.App.Why; }
            else if (chosen.Contains(it.Name)) it.Keep = SlateKeep.Chosen;
        }
        Resolve(items);
        return items;
    }

    /// <summary>Recomputes what stays because something kept needs it. Call after the user ticks or unticks a program.</summary>
    public static void Resolve(List<SlateItem> items)
    {
        foreach (var it in items.Where(i => i.Keep == SlateKeep.Needed)) { it.Keep = SlateKeep.No; it.Detail = ""; }
        foreach (var it in items.Where(i => i.App.Kind == "Protected" && i.Keep != SlateKeep.System)) { it.Keep = SlateKeep.System; it.Detail = it.App.Why; }
        var kept = items.Where(i => i.Kept).Select(i => i.Name).ToList();
        foreach (var (keep, also) in Companions)
        {
            var by = kept.FirstOrDefault(k => Matches(k, keep));
            if (by == null) continue;
            foreach (var it in items.Where(i => !i.Kept && also.Any(a => Matches(i.Name, a))))
            { it.Keep = SlateKeep.Needed; it.Detail = $"Needed by {by}"; }
        }
        bool steam = items.Any(i => i.Kept && Matches(i.Name, "Steam"));
        foreach (var it in items.Where(i => !i.Kept && IsSteamGame(i.App)))
            it.Detail = steam ? "Steam game (removed through Steam)" : "Steam game";
    }

    /// <summary>Store apps that keep Windows working (the Store itself, app installer, security, drivers' control panels).</summary>
    internal static bool IsProtectedStoreApp(string package) =>
        new[] { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.StorePurchaseApp", "Microsoft.Winget",
                "Microsoft.WindowsAppRuntime", "Microsoft.VCLibs", "Microsoft.UI.Xaml", "Microsoft.NET", "Microsoft.Services.Store",
                "NVIDIACorp.", "RealtekSemiconductorCorp.", "AppUp.Intel", "AdvancedMicroDevicesInc", "DolbyLaboratories.", "WavesAudio.", "Microsoft.HEVCVideoExtension",
                "Microsoft.VP9VideoExtensions", "Microsoft.WebMediaExtensions", "Microsoft.AV1VideoExtension", "Microsoft.HEIFImageExtension", "Microsoft.WebpImageExtension",
                "Microsoft.RawImageExtension", "Microsoft.MPEG2VideoExtension", "Microsoft.Windows.Photos", "Microsoft.ScreenSketch", "Microsoft.WindowsNotepad",
                "Microsoft.WindowsCalculator", "Microsoft.Paint", "Microsoft.WindowsTerminal", "Microsoft.MicrosoftEdge", "Microsoft.Edge" }
            .Any(p => package.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        // Dual-CCD Ryzen X3D: AMD's driver relies on Game Bar to keep games on the cache cores.
        || CpuKind.DualCcdX3D && package.StartsWith("Microsoft.XboxGamingOverlay", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Literally everything installed, for Clean slate: every program and game (DeclutterEngine.Apps), every Microsoft
    /// Store app (not just known extras), and the drivers, runtimes and anti-cheat Debloat hides, which are shown as
    /// kept (Windows and your games need them). Takes a while: call off the UI thread.
    /// </summary>
    public static List<AppEntry> Inventory()
    {
        var list = DeclutterEngine.Apps();
        var storeKeys = new HashSet<string>(list.Where(a => a.IsStoreApp).Select(a => a.RemoveKey ?? ""), StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(list.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);

        // Every Store app for this account (frameworks and Windows' own system parts aren't apps you can remove).
        try
        {
            var r = Shell.PowerShell("ConvertTo-Json -Compress -InputObject @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage -and $_.SignatureKind -ne 'System' -and -not $_.NonRemovable } | ForEach-Object { [pscustomobject]@{ N = $_.Name; F = $_.PackageFullName; L = [string]$_.InstallLocation } })", 120_000);
            using var doc = JsonDocument.Parse(r.Output.Trim().Length == 0 ? "[]" : r.Output);
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var pkg = e.GetProperty("N").GetString() ?? "";
                var full = e.GetProperty("F").GetString() ?? "";
                if (pkg.Length == 0 || storeKeys.Contains(full)) continue;
                var loc = e.GetProperty("L").GetString();
                var name = DeclutterEngine.FriendlyStoreName(pkg);
                if (!names.Add(name)) name = $"{name} ({pkg})";
                bool prot = IsProtectedStoreApp(pkg);
                list.Add(new AppEntry
                {
                    Name = name, IsStoreApp = true, RemoveKey = full, InstallLocation = loc, IconPath = loc, Size = DeclutterEngine.FolderSize(loc),
                    Kind = prot ? "Protected" : "Store", Advice = prot ? AppAdvice.Keep : AppAdvice.Check,
                    Why = prot ? "Part of Windows or your drivers: kept so Windows keeps working" : "Microsoft Store app",
                });
            }
        }
        catch { }

        // Drivers, runtimes and anti-cheat: listed so nothing is hidden, but always kept.
        var seen = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, path) in new[]
        {
            (Microsoft.Win32.RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        })
        {
            foreach (var sub in Reg.SubKeys(hive, path))
            {
                var k = $@"{path}\{sub}";
                if (Reg.Get(hive, k, "DisplayName") is not string name || name.Length == 0) continue;
                if (Reg.Get(hive, k, "ParentKeyName") is string) continue;
                if (Reg.Get(hive, k, "ReleaseType") is string rt && rt.Contains("Update", StringComparison.OrdinalIgnoreCase)) continue;
                if (!DeclutterEngine.IsRuntime(name) || !seen.Add(name)) continue;
                long size = Reg.Get(hive, k, "EstimatedSize") is int kb ? kb * 1024L : 0;
                bool cheat = name.Contains("Vanguard", StringComparison.OrdinalIgnoreCase) || name.Contains("Anti-Cheat", StringComparison.OrdinalIgnoreCase)
                             || name.Contains("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) || name.Contains("BattlEye", StringComparison.OrdinalIgnoreCase);
                bool driver = new[] { "NVIDIA", "AMD", "Intel", "Realtek", "PhysX" }.Any(d => name.StartsWith(d, StringComparison.OrdinalIgnoreCase) || name.Contains(" " + d, StringComparison.OrdinalIgnoreCase));
                list.Add(new AppEntry
                {
                    Name = name, Publisher = Reg.Get(hive, k, "Publisher") as string ?? "", Size = size, Kind = "Protected", Advice = AppAdvice.Keep,
                    RemoveKey = "", Why = cheat ? "Anti-cheat: your games won't start without it" : driver ? "Driver: your hardware needs it" : "Shared runtime: other apps need it to run",
                });
            }
        }
        return list;
    }

    /// <summary>
    /// The quietest way to run an uninstaller: Windows Installer gets /qn, Inno Setup's unins000.exe /VERYSILENT,
    /// NSIS uninstallers /S. Anything else runs as it is (the user may need to click through it).
    /// </summary>
    internal static string Silent(string cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return cmd;
        var msi = Regex.Match(cmd, @"msiexec(\.exe)?\s+/[IX]\s*(\{[0-9A-Fa-f-]+\})", RegexOptions.IgnoreCase);
        if (msi.Success) return $"MsiExec.exe /X{msi.Groups[2].Value} /qn /norestart";
        if (Regex.IsMatch(cmd, @"/(VERY)?SILENT|\s/S(\s|$)|/quiet|/qn|--silent|-silent", RegexOptions.IgnoreCase)) return cmd;
        var exe = ExeOf(cmd);
        var file = Path.GetFileName(exe ?? "");
        if (Regex.IsMatch(file, @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase)) return cmd + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
        if (Regex.IsMatch(file, @"^(uninst(all)?|uninstaller)\.exe$", RegexOptions.IgnoreCase)) return cmd + " /S";
        if (Regex.IsMatch(file, @"^oalinst\.exe$", RegexOptions.IgnoreCase)) return cmd + " /s";
        return cmd;
    }

    /// <summary>The program an uninstall command runs.</summary>
    internal static string ExeOf(string cmd)
    {
        var c = Environment.ExpandEnvironmentVariables((cmd ?? "").Trim());
        if (c.StartsWith('"')) { int end = c.IndexOf('"', 1); return end > 1 ? c[1..end] : null; }
        int i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? c[..(i + 4)] : null;
    }

    /// <summary>True when <paramref name="path"/> is inside <paramref name="folder"/> (case-insensitive, whole folder names).</summary>
    internal static bool Under(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
        var f = folder.Trim().Trim('"').TrimEnd('\\', '/') + "\\";
        var p = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')).Replace('/', '\\');
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A program's own folder, safe to sweep: not a drive root, not Windows, Program Files or a user's folder itself,
    /// and not shared by another program that stays.
    /// </summary>
    internal static bool SafeFolder(string folder, IEnumerable<string> keptFolders)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var f = folder.Trim().Trim('"').TrimEnd('\\', '/');
        if (f.Length <= 3) return false; // C:\
        var parts = f.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (roots.Any(r => r.Length > 0 && r.TrimEnd('\\').Equals(f, StringComparison.OrdinalIgnoreCase))) return false;
        if (Under(f, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
        if (parts.Any(p => p.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) || p.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase))) return false;
        foreach (var k in keptFolders)
        {
            if (string.IsNullOrWhiteSpace(k)) continue;
            var kk = k.Trim().Trim('"').TrimEnd('\\');
            if (kk.Equals(f, StringComparison.OrdinalIgnoreCase) || Under(kk, f) || Under(f, kk)) return false;
        }
        return true;
    }

    /// <summary>
    /// Removes everything not kept. Restore point first (made by the caller), then each program, then the leftovers.
    /// Runs off the UI thread. Steam games are left to Steam when Steam stays.
    /// </summary>
    public static async Task<SlateReport> RunAsync(List<SlateItem> items, IProgress<string> progress, CancellationToken cancel)
    {
        var report = new SlateReport();
        var keptFolders = items.Where(i => i.Kept).Select(i => i.App.InstallLocation).Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        var startup = await Task.Run(() => { try { return StartupManager.Load(); } catch { return new List<StartupItem>(); } });
        var todo = items.Where(i => !i.Kept && i.App.Kind != "Protected").ToList();
        int n = 0;
        foreach (var it in todo)
        {
            if (cancel.IsCancellationRequested) break;
            n++;
            var a = it.App;
            progress?.Report($"Removing {a.Name} ({n} of {todo.Count})");
            var (ok, why) = await Task.Run(() => Remove(a), CancellationToken.None);
            if (!ok) { report.Failed.Add((a.Name, why)); continue; }
            report.Removed.Add(a.Name);
            report.Freed += a.Size;

            var folder = a.InstallLocation;
            if (a.IsStoreApp || !SafeFolder(folder, keptFolders)) continue;
            progress?.Report($"Cleaning up after {a.Name}");
            foreach (var s in startup.Where(s => s.Enabled && Under(s.ExePath, folder)))
            {
                try { StartupManager.SetEnabled(s, false); s.Enabled = false; report.StartupOff++; } catch { }
            }
            var (tasks, services) = await Task.Run(() => TurnOffLeftovers(folder));
            report.TasksOff += tasks;
            report.ServicesOff += services;
            if (Directory.Exists(folder))
            {
                long size = DeclutterEngine.FolderSize(folder);
                if (await RecycleFolder(folder)) { report.FoldersRecycled++; if (a.Size == 0) report.Freed += size; }
            }
        }
        TweakEngine.AddLog("apps", $"Clean slate: removed {report.Removed.Count} programs, freed {Format.Bytes(report.Freed)}");
        return report;
    }

    static (bool ok, string why) Remove(AppEntry a)
    {
        if (a.Leftover) return DeclutterEngine.RemoveLeftover(a);
        if (a.IsStoreApp) return DeclutterEngine.RemoveStoreApp(a);
        var cmd = Silent(a.RemoveKey);
        bool quiet = cmd != a.RemoveKey || Regex.IsMatch(cmd ?? "", @"/(VERY)?SILENT|\s/S(\s|$)|/quiet|/qn|--silent", RegexOptions.IgnoreCase);
        var started = DateTime.Now;
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Shell.CmdExe, "/c \"" + cmd + "\"")
            { UseShellExecute = false, CreateNoWindow = true });
            if (a.Wait && p != null)
            {
                // While it runs, answer its "Are you sure?" and wizard steps (Yes, Uninstall, Next, Finish…).
                // A quiet uninstall gets 6 minutes; one that may need clicks gets 3, so a question Vanta can't answer
                // can't hold up the whole list. If it's still waiting, it's closed and listed as not removed.
                var limit = TimeSpan.FromMinutes(quiet ? 6 : 3);
                while (!p.WaitForExit(700) && DateTime.Now - started < limit)
                    try { UninstallClicker.ClickThrough(a.Name, started); } catch { }
                // Some uninstallers hand off to a copy of themselves and the first one exits: keep answering for a bit.
                for (int i = 0; i < 12 && p.HasExited && DeclutterEngine.StillInstalled(a); i++)
                {
                    try { UninstallClicker.ClickThrough(a.Name, started); } catch { }
                    Thread.Sleep(1000);
                }
                if (!p.HasExited)
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                    if (DeclutterEngine.StillInstalled(a))
                        return (false, "Its uninstaller waited for an answer, so Vanta skipped it. Remove it from the Debloat page, where you can click through it.");
                }
            }
            else Thread.Sleep(3000);
        }
        catch (Exception ex) { return (false, ex.Message); }
        // Some uninstallers hand off to a copy of themselves and return at once: give them a moment.
        for (int i = 0; i < 20 && DeclutterEngine.StillInstalled(a); i++) { try { UninstallClicker.ClickThrough(a.Name, started); } catch { } Thread.Sleep(1500); }
        if (!a.Wait) return (true, "");
        return DeclutterEngine.StillInstalled(a) ? (false, "Its uninstaller didn't finish. Try it on the Debloat page, where you can click through it.") : (true, "");
    }

    /// <summary>Disables scheduled tasks and services whose program lives in <paramref name="folder"/>. Nothing is deleted.</summary>
    static (int tasks, int services) TurnOffLeftovers(string folder)
    {
        var f = folder.Trim().Trim('"').TrimEnd('\\').Replace("'", "''");
        var script =
            "$f = '" + f + "\\'; $t = 0; $s = 0;" +
            "Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.State -ne 'Disabled' -and ($_.Actions | Where-Object { $_.Execute -and ([Environment]::ExpandEnvironmentVariables($_.Execute.Trim('\"'))).StartsWith($f, [StringComparison]::OrdinalIgnoreCase) }) } | ForEach-Object { try { Disable-ScheduledTask -TaskName $_.TaskName -TaskPath $_.TaskPath -ErrorAction Stop | Out-Null; $t++ } catch {} };" +
            "Get-CimInstance Win32_Service -ErrorAction SilentlyContinue | Where-Object { $_.StartMode -ne 'Disabled' -and $_.PathName -and $_.PathName.Trim('\"').StartsWith($f, [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { try { Stop-Service -Name $_.Name -Force -ErrorAction SilentlyContinue; Set-Service -Name $_.Name -StartupType Disabled -ErrorAction Stop; $s++ } catch {} };" +
            "ConvertTo-Json -Compress @{ t = $t; s = $s }";
        try
        {
            var r = Shell.PowerShell(script, 120_000);
            using var doc = JsonDocument.Parse(r.Output.Trim());
            return (doc.RootElement.GetProperty("t").GetInt32(), doc.RootElement.GetProperty("s").GetInt32());
        }
        catch { return (0, 0); }
    }

    static Task<bool> RecycleFolder(string folder)
    {
        var done = new TaskCompletionSource<bool>();
        var th = new Thread(() =>
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                done.SetResult(!Directory.Exists(folder));
            }
            catch { done.SetResult(false); }
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        return done.Task;
    }
}
