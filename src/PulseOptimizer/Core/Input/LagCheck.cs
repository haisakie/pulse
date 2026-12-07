using System.Diagnostics;
using Pulse.Core.Games;

namespace Pulse.Core.Input;

public enum LagState { Good, Fix, Info }

/// <summary>One thing that adds input delay or stutter, checked on this PC.</summary>
public class LagFinding
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Detail { get; init; }
    public LagState State { get; init; }
    /// <summary>"Fix" button text, or empty when there's nothing Vanta can change for you.</summary>
    public string FixText { get; init; } = "";
    /// <summary>A tweak from the catalog that fixes it, or null.</summary>
    public Tweak Tweak { get; init; }
    /// <summary>A monitor to switch to its fastest refresh rate.</summary>
    public MonitorInfo Monitor { get; init; }
    public ModeInfo BestMode { get; init; }
    /// <summary>Turns on Game boost (Best performance power mode while a game runs).</summary>
    public bool GameBoost { get; init; }
    /// <summary>A RunAction key ("page:…", "settings:…", "url:…") the button opens instead of changing anything.</summary>
    public string Action { get; init; } = "";
    /// <summary>Installed games without Reflex that get NVIDIA Low Latency Mode Ultra in their own profile.</summary>
    public List<KnownGame> NvidiaGames { get; init; }
}

/// <summary>
/// Input lag checkup: the settings that really add delay or stutter, in the order they matter. Only things with a real,
/// documented effect are checked; nothing touches a game or its files. Each finding says what's wrong in plain words and,
/// where Vanta can, fixes it with one click (every fix can be undone).
/// </summary>
public static class LagCheck
{
    static Tweak T(string id)
    {
        var t = TweakCatalog.All.FirstOrDefault(x => x.Id == id);
        if (t != null) { try { TweakEngine.Refresh(t); } catch { } }
        return t;
    }

    /// <summary>The fastest refresh rate a monitor offers at its current resolution.</summary>
    internal static ModeInfo Fastest(ModeInfo current, IEnumerable<ModeInfo> available) =>
        available.Where(m => m.Width == current.Width && m.Height == current.Height).OrderByDescending(m => m.Hz).FirstOrDefault() ?? current;

    /// <summary>Overlays that draw on top of games (each adds a little work to every frame, and some add stutter).</summary>
    internal static readonly (string Process, string Name)[] Overlays =
    {
        ("GameBar", "Xbox Game Bar"), ("XboxGameBarWidgets", "Xbox Game Bar widgets"),
        ("NVIDIA Overlay", "NVIDIA overlay"), ("RadeonSoftware", "AMD Radeon overlay"),
        ("MSIAfterburner", "MSI Afterburner"), ("RTSS", "RivaTuner Statistics Server"),
        ("GameOverlayUI", "Steam overlay"), ("Overwolf", "Overwolf"), ("Medal", "Medal"),
    };

    public static List<LagFinding> Run()
    {
        var list = new List<LagFinding>();

        // 1. Monitors running below their fastest refresh rate: the biggest and most common one.
        List<MonitorInfo> monitors;
        try { monitors = Displays.Enumerate(); } catch { monitors = new(); }
        foreach (var m in monitors)
        {
            var best = Fastest(m.Current, m.Available);
            var label = string.IsNullOrWhiteSpace(m.Name) ? "Your monitor" : m.Name;
            if (best.Hz > m.Current.Hz + 1)
                list.Add(new LagFinding
                {
                    Id = "hz:" + m.DeviceName, State = LagState.Fix, Monitor = m, BestMode = best, FixText = $"Use {best.Hz} Hz",
                    Title = $"{label} is set to {m.Current.Hz} Hz",
                    Detail = $"It can do {best.Hz} Hz. Each frame reaches your eyes up to {1000.0 / m.Current.Hz - 1000.0 / best.Hz:0.#} ms sooner at {best.Hz} Hz, and motion looks smoother.",
                });
            else
                list.Add(new LagFinding { Id = "hz:" + m.DeviceName, State = LagState.Good, Title = $"{label} runs at its fastest refresh rate", Detail = $"{m.Current.Hz} Hz at {m.Current.Width}×{m.Current.Height}." });
        }

        // 2. Windows settings with a documented effect, from the tweak catalog (each one undoable).
        void Add(string id, string good, string bad, string why)
        {
            var t = T(id);
            if (t == null || !t.GateStatus.Met) return;
            list.Add(t.IsOn
                ? new LagFinding { Id = id, State = LagState.Good, Title = good, Detail = why, Tweak = t }
                : new LagFinding { Id = id, State = LagState.Fix, Title = bad, Detail = why, Tweak = t, FixText = "Fix" });
        }
        Add("mouse-accel", "Mouse acceleration is off", "Mouse acceleration is on",
            "Windows' \"Enhance pointer precision\" changes how far the cursor moves depending on how fast you move, so the same flick lands in different places.");
        Add("game-mode", "Windows Game Mode is on", "Windows Game Mode is off",
            "Game Mode stops Windows Update from installing and restarting while you play, and gives the game priority.");
        Add("game-dvr", "Background recording is off", "Xbox background recording is on",
            "Windows keeps recording your games in the background for the Xbox Game Bar. Vanta's clips already do this, so it's double work.");
        Add("hags", "Hardware-accelerated GPU scheduling is on", "Hardware-accelerated GPU scheduling is off",
            "Needed for DLSS Frame Generation on your RTX card. Tests found no general speed-up from it otherwise. Needs a restart.");
        Add("hpet-cleanup", "Windows uses its default timer", "Windows is being forced onto the slow HPET timer",
            "Another tool set useplatformclock, which sends every timing call to an old, slow chip. Removing it measured up to 27% more FPS where it was set. Needs a restart.");
        Add("windowed-opt", "Optimizations for windowed games is on", "Optimizations for windowed games is off",
            "Microsoft's switch moves borderless and windowed DirectX 10 and 11 games to the faster way of showing frames, which lowers delay.");
        Add("usb-suspend", "USB power saving is off", "USB power saving is on",
            "Windows can put USB ports to sleep to save power, which can make a mouse or keyboard miss inputs after being idle.");
        Add("net-adapter-power", "Network card power saving is off", "Network card power saving is on",
            "Power saving on the network card can add lag spikes in online games.");

        // NVIDIA Low Latency Mode (Ultra) for installed games that have no Reflex, in each game's own profile.
        try
        {
            if (Pulse.Core.Roblox.NvidiaProfile.Available)
            {
                var games = LatencyPlan.GamesAsync().GetAwaiter().GetResult()
                    .Where(g => g.Installed && NvidiaLatency.Fits(g.Game)).Select(g => g.Game).ToList();
                var todo = games.Where(g => !NvidiaLatency.IsOn(g.Id)).ToList();
                if (games.Count > 0)
                    list.Add(todo.Count == 0
                        ? new LagFinding { Id = "nvll", State = LagState.Good, Title = "NVIDIA Low Latency Mode is Ultra for your games without Reflex",
                            Detail = string.Join(", ", games.Select(g => g.Name)) + ". Set in each game's own NVIDIA profile; undo it from the game's page in Games." }
                        : new LagFinding { Id = "nvll", State = LagState.Fix, NvidiaGames = todo, FixText = "Set to Ultra",
                            Title = $"NVIDIA Low Latency Mode is off for {todo.Count} game{(todo.Count == 1 ? "" : "s")} without Reflex",
                            Detail = $"{string.Join(", ", todo.Select(g => g.Name))}. Without Reflex, this is NVIDIA's next-best way to cut delay: frames go to the graphics card just in time instead of waiting in a queue. In DirectX 9 and 11 games NVIDIA measured up to 33% less delay when the graphics card is the limit. Only these games' own NVIDIA profiles change, and DirectX 12 and Vulkan games decide for themselves." });
            }
        }
        catch { }

        // Windows' own mouse-stutter fix (KB5127648, October 2026) on 24H2, 25H2 and 26H2.
        int build = SystemInfo.Build, ubr = SystemInfo.Ubr;
        if (build is 26100 or 26200 or 26300 && ubr > 0)
            list.Add(ubr >= 9711
                ? new LagFinding { Id = "kb-mouse", State = LagState.Good, Title = "Windows has its mouse stutter fix", Detail = $"Build {build}.{ubr} includes October 2026's fix for mouse input stuttering in some games." }
                : new LagFinding { Id = "kb-mouse", State = LagState.Fix, FixText = "Open Windows Update", Action = "settings:ms-settings:windowsupdate",
                    Title = "Windows is missing its fix for mouse stutter in games",
                    Detail = $"Build {build}.{ubr} is older than October 2026's update (KB5127648), which Microsoft says fixes mouse input stuttering in some games. Install the latest Windows update." });

        // RAM at its base speed (XMP/EXPO off): the biggest common FPS loss on desktops.
        try
        {
            if (PcDiagnostics.RamAtBaseSpeed() is { } ram)
                list.Add(new LagFinding
                {
                    Id = "ram", State = LagState.Info, FixText = "Look up this RAM",
                    Action = string.IsNullOrEmpty(ram.Part) ? "" : "url:https://www.bing.com/search?q=" + Uri.EscapeDataString(ram.Part + " RAM speed"),
                    Title = $"Your {ram.Ddr} may be running at its slow default speed ({ram.Speed} MT/s)",
                    Detail = $"Boards fall back to {ram.Speed} MT/s when XMP or EXPO is off. If your RAM is rated faster, turning it on in the BIOS is often worth 5 to 12% more FPS and smoother 1% lows. Vanta can't change BIOS settings for you.",
                });
        }
        catch { }

        // Dual-CCD Ryzen X3D: AMD's driver keeps games on the cache cores only with Balanced, Game Mode and Game Bar.
        if (CpuKind.DualCcdX3D)
        {
            var problems = new List<string>();
            if (Reg.Get(Microsoft.Win32.RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\amd3dvcache", "ImagePath") == null)
                problems.Add("AMD's 3D V-Cache driver isn't installed (it comes with the AMD chipset driver)");
            var plan = GamePowerPlan.Guid(Shell.Run(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/getactivescheme", 10_000).Output);
            if (plan != null && plan != GamePowerPlan.Balanced) problems.Add("Windows isn't on the Balanced power plan");
            if (Reg.Get(Microsoft.Win32.RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") is int gm && gm == 0)
                problems.Add("Windows Game Mode is off");
            list.Add(problems.Count == 0
                ? new LagFinding { Id = "x3d", State = LagState.Good, Title = "Your Ryzen X3D keeps games on its cache cores", Detail = "AMD's driver, the Balanced plan and Game Mode are all in place. If a game isn't detected, press Win+G in it and tick \"Remember this is a game\"." }
                : new LagFinding { Id = "x3d", State = LagState.Info, FixText = "Get AMD's chipset driver", Action = "url:https://www.amd.com/en/support/download/drivers.html",
                    Title = "Your Ryzen X3D may be running games on the wrong cores",
                    Detail = string.Join(". ", problems) + ". AMD's driver needs all three to keep games on the cache cores; without them tests show 10 to 30% lower FPS. Undo Vanta's \"Ultimate Performance\" or \"core parking\" tweaks if they're on." });
        }

        // Wi-Fi: the biggest cause of ping spikes, far more than any Windows setting.
        try
        {
            if (NetworkCheck.OnWifi())
                list.Add(new LagFinding { Id = "wifi", State = LagState.Info, FixText = "Test for lag spikes", Action = "page:speed",
                    Title = "You're on Wi-Fi",
                    Detail = "Wi-Fi adds ping spikes when others use it (tests: worst-case delay several times higher under load). A cable is the biggest fix for jitter. If you can't, the speed test's lag-under-load check shows whether your router needs its QoS/SQM setting turned on." });
        }
        catch { }

        // 3. Power plan while a game runs.
        var gs = TweakEngine.State.GameSession ??= new GameSessionSettings();
        list.Add(gs.GameMode
            ? new LagFinding { Id = "boost", State = LagState.Good, Title = "Game boost is on", Detail = "While a game runs, Windows uses its Best performance power mode, and it goes back afterwards." }
            : new LagFinding { Id = "boost", State = LagState.Fix, GameBoost = true, FixText = "Turn on", Title = "Game boost is off",
                Detail = "While a game runs, Game boost sets Windows' Best performance power mode, so Windows stops slowing the processor and background apps to save power. Biggest help on laptops; desktops usually see little change." });

        // 4. Overlays drawing on top of games.
        var names = Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // On dual-CCD Ryzen X3D, Game Bar is needed (AMD's driver uses it), so it isn't listed as one to turn off.
        var running = Overlays.Where(o => names.Contains(o.Process) && !(CpuKind.DualCcdX3D && o.Process.StartsWith("GameBar"))).Select(o => o.Name).Distinct().ToList();
        list.Add(running.Count == 0
            ? new LagFinding { Id = "overlays", State = LagState.Good, Title = "No overlays running", Detail = "Nothing is drawing on top of your games right now." }
            : new LagFinding { Id = "overlays", State = LagState.Info, Title = $"{running.Count} overlay{(running.Count == 1 ? "" : "s")} running: {string.Join(", ", running)}",
                Detail = "Overlays draw on every frame of your game. Turn off the ones you don't use in their own settings (Discord's is under Settings › Game overlay)." });

        // Apps gamers keep open: what each costs, with a fix where Vanta can make one.
        list.AddRange(GamingApps(names));
        Add("browser-background", "Chrome and Brave close when you close them", "Chrome or Brave keeps running after you close it",
            "When an extension asks to, the browser stays running in the background while you play, using memory and some CPU.");
        Add("edge-background", "Edge doesn't run in the background", "Edge runs in the background",
            "Edge starts with Windows and keeps running after you close it, using memory while you play.");

        return list.OrderBy(f => f.State switch { LagState.Fix => 0, LagState.Info => 1, _ => 2 }).ToList();
    }

    /// <summary>RGB and motherboard suites: heavy background services, and a known cause of driver delays that show up as stutter.</summary>
    internal static readonly (string Process, string Name)[] RgbSuites =
    {
        ("iCUE", "Corsair iCUE"), ("ArmouryCrate.Service", "ASUS Armoury Crate"), ("ArmourySocketServer", "ASUS Armoury Crate"), ("LightingService", "ASUS Aura lighting"),
        ("RazerCentralService", "Razer Synapse"), ("Razer Synapse Service", "Razer Synapse"), ("MSI.CentralServer", "MSI Center"), ("MSI_Central_Service", "MSI Center"),
        ("SignalRgb", "SignalRGB"), ("NZXT CAM", "NZXT CAM"), ("CAM", "NZXT CAM"), ("GCC", "Gigabyte Control Center"), ("RGBFusion", "Gigabyte RGB Fusion"),
        ("OpenRGB", "OpenRGB"), ("SteelSeriesGG", "SteelSeries GG"), ("HyperX NGENUITY", "HyperX NGENUITY"),
    };

    /// <summary>Launchers that stay open in the background (and update things mid-match).</summary>
    internal static readonly (string Process, string Name)[] Launchers =
    {
        ("EpicGamesLauncher", "Epic Games"), ("EADesktop", "EA app"), ("UbisoftConnect", "Ubisoft Connect"), ("upc", "Ubisoft Connect"),
        ("Battle.net", "Battle.net"), ("GalaxyClient", "GOG Galaxy"), ("RockstarService", "Rockstar Launcher"),
    };

    /// <summary>
    /// The apps gamers keep open, from what's running and installed now. Nothing is closed or uninstalled here: each
    /// finding says what the app costs and where to turn the costly part off.
    /// </summary>
    internal static List<LagFinding> GamingApps(HashSet<string> running)
    {
        var list = new List<LagFinding>();
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        // NVIDIA App: Tom's Hardware measured up to 15% lower FPS from its Game Filters and Photo Mode, even unused.
        if (File.Exists(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe")) || running.Contains("NVIDIA App"))
            list.Add(new LagFinding { Id = "app-nvidia", State = LagState.Info, Title = "NVIDIA App: turn off Game Filters and Photo Mode",
                Detail = "Tests measured up to 15% lower FPS with this feature on, even if you never use a filter. Open the NVIDIA App → Settings → Features → turn off \"Game filters and photo mode\". Its instant replay costs 1 to 3% more; turn it off if Vanta records your clips." });

        // RGB and motherboard suites.
        var rgb = RgbSuites.Where(r => running.Contains(r.Process)).Select(r => r.Name).Distinct().ToList();
        if (rgb.Count > 0)
            list.Add(new LagFinding { Id = "app-rgb", State = LagState.Info, FixText = "Startup apps", Action = "page:startup",
                Title = $"Running in the background: {string.Join(", ", rgb)}",
                Detail = "Lighting and motherboard suites run several services all the time, and are a known cause of driver delays that show up as stutter. Save your lighting to the device's own memory (most can), then stop the suite starting with Windows, or remove it in Clean slate." });

        // Launchers left open.
        var launchers = Launchers.Where(l => running.Contains(l.Process)).Select(l => l.Name).Distinct().ToList();
        if (launchers.Count > 0)
            list.Add(new LagFinding { Id = "app-launchers", State = LagState.Info, FixText = "Startup apps", Action = "page:startup",
                Title = $"Game launchers open: {string.Join(", ", launchers)}",
                Detail = "Each stays in memory and can download updates while you play. Close the ones you aren't using, and stop them starting with Windows; they still open when you start one of their games." });

        // Discord: overlay and its own GPU drawing.
        if (running.Contains("Discord"))
            list.Add(new LagFinding { Id = "app-discord", State = LagState.Info, Title = "Discord: turn off what you don't use",
                Detail = "In Discord → Settings: Game Overlay off if you don't use it (it draws on every frame), and under Advanced, Hardware Acceleration off if your game stutters while Discord is open (Discord then draws itself on the processor instead of your graphics card)." });

        // Wallpaper Engine.
        if (running.Contains("wallpaper32") || running.Contains("wallpaper64"))
            list.Add(new LagFinding { Id = "app-wallpaper", State = LagState.Info, Title = "Wallpaper Engine is running",
                Detail = "Animated wallpapers keep using your graphics card. In Wallpaper Engine → Settings → Performance, set \"Other application fullscreen\" and \"Other application focused\" to Pause (or Stop to free its memory too)." });

        return list;
    }

    /// <summary>Programs using the most processor right now (over about a second), so the user can see what fights the game.</summary>
    public static List<(string Name, double Percent)> BusyNow(int take = 5)
    {
        var first = new Dictionary<int, (string name, TimeSpan cpu)>();
        foreach (var p in Process.GetProcesses())
        {
            try { first[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { }
            finally { p.Dispose(); }
        }
        var sw = Stopwatch.StartNew();
        Thread.Sleep(1000);
        var wall = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        var used = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (first.TryGetValue(p.Id, out var f) && f.name != "Idle")
                {
                    var ms = (p.TotalProcessorTime - f.cpu).TotalMilliseconds;
                    used[f.name] = used.GetValueOrDefault(f.name) + ms;
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return used.Select(kv => (kv.Key, kv.Value / wall * 100)).Where(x => x.Item2 >= 1).OrderByDescending(x => x.Item2).Take(take).ToList();
    }
}
