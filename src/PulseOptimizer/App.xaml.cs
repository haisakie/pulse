using System.Windows;
using System.Windows.Threading;

namespace Pulse;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUiError;
        // A failure on a background thread ends the app: write down what it was first, so a report can be traced.
        AppDomain.CurrentDomain.UnhandledException += (_, a) => CrashLog("crash", a.ExceptionObject as Exception);
        Ui.Motion.UseHighFrameRate();
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();
        base.OnStartup(e);

        // The new version putting itself in place after an update (see Updater.FinishUpdate).
        int fu = Array.FindIndex(e.Args, a => a.Equals("--finish-update", StringComparison.OrdinalIgnoreCase));
        if (fu >= 0 && fu + 2 < e.Args.Length)
        {
            Core.Updater.FinishUpdate(e.Args[fu + 1], int.TryParse(e.Args[fu + 2], out var pid) ? pid : 0);
            Shutdown();
            return;
        }

        // Roblox's Play button (when Roblox launches through Pulse): no window, no admin rights needed.
        int r = Array.FindIndex(e.Args, a => a.Equals("--roblox", StringComparison.OrdinalIgnoreCase));
        if (r >= 0)
        {
            try { Core.Roblox.RobloxBoost.HandleLaunch(r + 1 < e.Args.Length ? e.Args[r + 1] : ""); } catch { }
            Shutdown();
            return;
        }

        // Started from Windows' startup list without admin rights: never show an admin prompt at sign-in. If the
        // sign-in task already started Pulse, there's nothing to do; otherwise ask that task to start it now.
        // (Only the startup-list copy does this: the task's own copy never asks the task again, so it can't loop.)
        if (!IsAdmin() && e.Args.Contains("--from-startup-list", StringComparer.OrdinalIgnoreCase))
        {
            if (!OtherPulseRunning()) Core.StartupTask.RunNow(Ui.ClipsService.TaskName);
            Shutdown();
            return;
        }

        // The app itself changes system settings, so it runs as administrator.
        if (!IsAdmin() && !e.Args.Contains("--tune-up", StringComparer.OrdinalIgnoreCase))
        {
            // If the user turned on "Open without the admin prompt", start through that task instead of asking.
            if (e.Args.Length == 0 && Core.Elevation.TryStartElevated()) { Shutdown(); return; }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, string.Join(" ", e.Args.Select(a => "\"" + a + "\"")))
                { UseShellExecute = true, Verb = "runas" });
            }
            catch { /* the user said no to the admin prompt */ }
            Shutdown();
            return;
        }

        // The weekly scheduled run: no window, just the safe clean-up and a drift check.
        if (e.Args.Contains("--tune-up", StringComparer.OrdinalIgnoreCase))
        {
            try { Core.Fresh.Freshness.RunScheduled(); } catch { }
            Shutdown();
            return;
        }
        // Run from Downloads or the desktop: put Vanta where installed apps live (anti-cheats like Lucid question
        // unsigned programs run from personal folders) and continue from there.
        if (Core.Install.MoveIfNeeded(e.Args)) { Shutdown(); return; }
        // One Pulse at a time: a second launch just brings the first one forward (two recorders would fight).
        // A different copy (a new version downloaded somewhere else, or the same file replaced) takes over: the old
        // one, often hidden in the tray, closes so it no longer holds its file ("File In Use") or runs old code.
        bool restarted = e.Args.Contains("--restarted", StringComparer.OrdinalIgnoreCase);
        // A Pulse that is quitting (its recorder still finishing) holds the lock for a few seconds: wait for it
        // instead of asking it to show a window it's closing.
        if (!ClaimSingleInstance(restarted) && !(IsExiting() && ClaimSingleInstance(true, 90_000)))
        {
            if (RunningIsOtherCopy())
            {
                try { EventWaitHandle.OpenExisting(QuitEventName).Set(); } catch { }
                if (!ClaimSingleInstance(true, 90_000)) { Shutdown(); return; }
            }
            else if (e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase))
            {
                // Both sign-in entries fired: the first one already started Pulse in the tray. Stay quiet.
                Shutdown();
                return;
            }
            else
            {
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                Shutdown();
                return;
            }
        }
        // An update was downloaded and checked but the file swap didn't happen: finish it now (no second download).
        if (Core.Updater.ResumeSwap()) { Shutdown(); return; }
        Core.Updater.TidyAfterUpdate();
        WriteInstanceInfo();
        Core.Install.Tidy(e.Args);
        // Show up in the Start menu and Windows Search like an installed app (Pulse has no installer to do it).
        _ = Task.Run(() =>
        {
            try { if (Core.TweakEngine.State.Settings.InStartMenu) Core.StartMenu.Ensure(); } catch { }
            // Only fix up a desktop shortcut the user asked for and still has (if they deleted it, it stays deleted).
            try { if (Core.TweakEngine.State.Settings.DesktopShortcut && Core.StartMenu.DesktopExists) Core.StartMenu.EnsureDesktop(); } catch { }
        });
        // Keep "start with Windows" and "no admin prompt" working: fix entries an older Pulse made with Windows' defaults.
        _ = Task.Run(() => { Ui.ClipsService.RepairStartWithWindows(); Core.Elevation.Repair(); });
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try { Ui.Loc.Init(Core.TweakEngine.State.Settings.Language); } catch { }
        Core.TweakEngine.Migrate();
        // Colour theme first, so every page is built in it.
        try { Ui.Themes.Prepare(); Ui.Themes.RestoreGameColor(); Ui.Themes.Apply(Core.TweakEngine.State.Settings.Theme); } catch { }
        Ui.Motion.Setting = Core.TweakEngine.State.Settings.Animations ?? "on";
        var window = new Pulse.MainWindow();
        Ui.TrayIcon.OpenRequested += window.ShowFromTray;
        Ui.TrayIcon.QuitRequested += window.QuitApp;
        ListenForShow(window);
        ListenForQuit(window);
        SessionEnding += (_, _) => window.PrepareForExit();
        // Background features start right after the window is up, so it appears without waiting for them.
        void StartServices()
        {
            Ui.ClipsService.Init();
            Ui.MacroService.Init();
            Ui.MatchService.Init();
            Ui.Poe2Service.Init();
            Core.Audio.OldBoostCleanup.Start(); // Sound boost was removed: put any app it rerouted back
            Ui.GameSessionService.Init();
            Ui.MouseService.Init();
            Ui.PadService.Init();
            Ui.CrosshairService.Init();
            Ui.AimRecorder.Init();
            Ui.AimWarmup.Init();
            Ui.InstantLinks.Init();
            _ = Task.Run(Core.Gpu.GpuTuning.Startup);
            Core.Gpu.GpuTuning.SafetyReset += why => Current?.Dispatcher.BeginInvoke(() => Pulse.MainWindow.Instance?.Toast(Ui.Loc.T(why), ToastKind.Warning));
            try { Core.Audio.OldAudioCleanup.Run(); } catch { } // the Mic studio and Headphones were removed: undo their Equalizer APO settings
        }

        // Started at sign-in for Clips: stay in the tray until the user opens Pulse.
        var st0 = Core.TweakEngine.State.Settings;
        bool tray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase) &&
                    (Core.TweakEngine.State.Clips is { Enabled: true } || Ui.MacroService.Options.StartWithWindows || (st0.StartWithWindows && st0.StartInTray));
        if (tray) { Core.TweakEngine.AddLog("app", "Started with Windows, in the tray"); Ui.TrayIcon.Show(); StartServices(); }
        else
        {
            window.Show();
            window.Dispatcher.BeginInvoke(StartServices, System.Windows.Threading.DispatcherPriority.Loaded);
            // Once: offer to start with Windows, then to skip the admin prompt on future launches.
            window.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(2500);
                // A fresh install asks these in the first-run setup instead (its "How Pulse opens" step).
                if (Core.TweakEngine.State.Setup is { Done: false }) return;
                var st = Core.TweakEngine.State.Settings;
                if (!st.AskedStartWithWindows)
                {
                    st.AskedStartWithWindows = true;
                    Core.TweakEngine.Save();
                    if (!Ui.AppStartup.IsOn && await window.Confirm(Ui.Loc.T("Start Vanta with Windows?"),
                            Ui.Loc.T("Vanta can open quietly in the tray when you sign in, so your clips, macros, crosshair, GPU tune and match recaps are ready before you start a game. You can change this any time in Settings."),
                            Ui.Loc.T("Turn on"), Ui.Loc.T("Not now")))
                    {
                        if (Ui.AppStartup.Set(true)) window.Toast(Ui.Loc.T("Vanta will start with Windows, in the tray."));
                        else window.Toast(Ui.Loc.T("Windows didn't allow it."), ToastKind.Warning);
                    }
                    await Task.Delay(1500);
                }
                if (st.AskedNoAdminPrompt) return;
                st.AskedNoAdminPrompt = true;
                Core.TweakEngine.Save();
                if (Core.Elevation.IsOn()) return;
                if (await window.Confirm(Ui.Loc.T("Skip the admin prompt?"),
                        Ui.Loc.T("Vanta needs admin rights to change system settings, so Windows asks every time you open it. Vanta can open with them straight away instead, using a Windows Task Scheduler entry. You can turn this off any time in Undo & restore."),
                        Ui.Loc.T("Skip it"), Ui.Loc.T("Keep asking")))
                {
                    if (Core.Elevation.Enable()) { Core.TweakEngine.AddLog("app", "Opens without the admin prompt"); window.Toast("Done. Next time Vanta opens without the admin prompt."); }
                    else window.Toast("Windows didn't allow it. Vanta will keep asking.", ToastKind.Warning);
                }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    const string MutexName = @"Local\PulseOptimizer.SingleInstance";
    const string ShowEventName = @"Local\PulseOptimizer.Show";
    static Mutex _instance;

    const string QuitEventName = @"Local\PulseOptimizer.Quit";
    const string ExitingEventName = @"Local\PulseOptimizer.Exiting";
    static EventWaitHandle _exitingEvent;

    /// <summary>This Pulse started quitting: a launch from now on waits for it to finish instead of poking it.</summary>
    internal static void MarkExiting()
    {
        try { (_exitingEvent ??= new EventWaitHandle(false, EventResetMode.ManualReset, ExitingEventName)).Set(); } catch { }
    }

    static bool IsExiting()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ExitingEventName, out var ev)) return false;
            using (ev) return ev.WaitOne(0);
        }
        catch { return false; }
    }
    static string InstanceFile => System.IO.Path.Combine(Core.TweakEngine.DataDir, "running.txt");

    /// <summary>Is a Pulse already running? (An admin copy's lock can't be opened from a normal one: that means yes.)</summary>
    static bool OtherPulseRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var m)) return false;
            m.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch { return false; }
    }

    static bool ClaimSingleInstance(bool restarted, int waitMs = 10_000)
    {
        _instance ??= new Mutex(false, MutexName);
        try { return _instance.WaitOne(restarted ? waitMs : 0); } // after a restart or a takeover, wait for the old one to exit
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>Which file and version the running Pulse is, so a different copy can take over from it.</summary>
    static void WriteInstanceInfo()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Core.TweakEngine.DataDir);
            System.IO.File.WriteAllText(InstanceFile, Environment.ProcessPath + "\n" + Core.Updater.CurrentVersion + "\n" + System.IO.File.GetLastWriteTimeUtc(Environment.ProcessPath!).Ticks);
        }
        catch { }
    }

    static bool RunningIsOtherCopy()
    {
        try
        {
            var lines = System.IO.File.ReadAllLines(InstanceFile);
            if (lines.Length < 3) return false;
            return !string.Equals(lines[0], Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
                || lines[1] != Core.Updater.CurrentVersion
                || lines[2] != System.IO.File.GetLastWriteTimeUtc(Environment.ProcessPath!).Ticks.ToString();
        }
        catch { return false; }
    }

    void ListenForQuit(Pulse.MainWindow window)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        var t = new Thread(() =>
        {
            ev.WaitOne();
            Dispatcher.BeginInvoke(() => window.QuitApp());
        }) { IsBackground = true, Name = "Vanta takeover listener" };
        t.Start();
    }

    void ListenForShow(Pulse.MainWindow window)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var t = new Thread(() =>
        {
            while (true)
            {
                ev.WaitOne();
                Dispatcher.BeginInvoke(window.ShowFromTray);
            }
        }) { IsBackground = true, Name = "Vanta show listener" };
        t.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Ui.ClipsService.Shutdown(); } catch { }
        try { Ui.MacroService.Shutdown(); } catch { }
        try { Ui.MatchService.Shutdown(); } catch { }
        try { Ui.GameSessionService.Shutdown(); } catch { }
        try { Ui.MouseService.Shutdown(); } catch { }
        try { Ui.PadService.Shutdown(); } catch { }
        try { Ui.CrosshairService.Shutdown(); } catch { }
        try { Ui.TrayIcon.Hide(); } catch { }
        try { _instance?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }

    static bool IsAdmin()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>Appends the full error to crash.txt in Pulse's folder (kept under 200 KB).</summary>
    internal static void CrashLog(string kind, Exception ex)
    {
        try
        {
            var path = System.IO.Path.Combine(Core.TweakEngine.DataDir, "crash.txt");
            var version = typeof(App).Assembly.GetName().Version;
            // Over 200 KB: keep only the newest 50 KB (rewritten in place, never deleted).
            if (new System.IO.FileInfo(path) is { Exists: true, Length: > 200_000 })
            {
                var text = System.IO.File.ReadAllText(path);
                System.IO.File.WriteAllText(path, text[^50_000..]);
            }
            System.IO.File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {kind} (Vanta {version}, thread {System.Threading.Thread.CurrentThread.Name ?? System.Threading.Thread.CurrentThread.ManagedThreadId.ToString()})\r\n{ex}\r\n\r\n");
        }
        catch { }
    }

    void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        CrashLog("error", e.Exception);
        try { Core.TweakEngine.AddLog("error", e.Exception.Message); } catch { }
        if (MainWindow is Pulse.MainWindow w && w.IsLoaded)
            _ = w.Alert("Something went wrong", e.Exception.Message + "\n\nNothing was left half-changed: tweaks roll back automatically if they fail.");
        else
            MessageBox.Show(e.Exception.ToString(), "Vanta");
    }
}
