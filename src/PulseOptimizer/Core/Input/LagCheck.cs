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
            "Lets the graphics card manage its own work queue, which can trim a little latency on recent cards. Needs a restart.");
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
                            Detail = $"{string.Join(", ", todo.Select(g => g.Name))}. Without Reflex, this is NVIDIA's next-best way to cut delay: frames go to the graphics card just in time instead of waiting in a queue. NVIDIA measured up to 33% less delay when the graphics card is the limit. Only these games' own NVIDIA profiles change, and DirectX 12 and Vulkan games decide for themselves." });
            }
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
        var running = Overlays.Where(o => names.Contains(o.Process)).Select(o => o.Name).Distinct().ToList();
        list.Add(running.Count == 0
            ? new LagFinding { Id = "overlays", State = LagState.Good, Title = "No overlays running", Detail = "Nothing is drawing on top of your games right now." }
            : new LagFinding { Id = "overlays", State = LagState.Info, Title = $"{running.Count} overlay{(running.Count == 1 ? "" : "s")} running: {string.Join(", ", running)}",
                Detail = "Overlays draw on every frame of your game. Turn off the ones you don't use in their own settings (Discord's is under Settings › Game overlay)." });

        return list.OrderBy(f => f.State switch { LagState.Fix => 0, LagState.Info => 1, _ => 2 }).ToList();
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
