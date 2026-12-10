using Pulse.Core;
using Pulse.Core.Pads;

namespace Pulse.Ui;

/// <summary>
/// Vanta's own DS4Windows: PlayStation controllers (DualShock 4, DualSense, DualSense Edge, USB or Bluetooth) show up
/// to games as Xbox controllers, through a profile (deadzones, curve, remaps, touchpad, lightbar, rumble), switched per
/// game. Runs only while Xbox controller mode is on or the Controller page is open; otherwise nothing is open or
/// watched. Never touches a game: it reads the controller and drives a virtual one, like plugging in a pad.
/// </summary>
public static class PadService
{
    static PadSettings S => TweakEngine.State.Pads ??= new PadSettings();
    static readonly object Gate = new();
    static readonly Dictionary<string, Session> Pads = new(StringComparer.OrdinalIgnoreCase);
    static Timer _scan;
    static int _holds;
    static PadProfile _active;
    static bool _inited;

    /// <summary>Controllers came or went, or the mode or profile changed (any thread).</summary>
    public static event Action Changed;

    /// <summary>Why Xbox controller mode can't run (no driver), or null.</summary>
    public static string DriverProblem { get; private set; }

    public static PadProfile Active => _active ??= S.For(GameSessionService.GameRunning ? GameSessionService.CurrentGame : null);

    sealed class Session
    {
        public PadDevice Dev;
        public IVirtualPad Xbox;
        public readonly TouchMouse Touch = new();
        public PadOutput Out;
        public int Player;
        public bool Warned;
        public bool WantedExclusive;
    }

    public sealed record Pad(PadInfo Info, bool Exclusive, bool Xbox, int Player, PadState State);

    public static void Init()
    {
        if (_inited) return;
        _inited = true;
        S.Normalize();
        GameSessionService.GameChanged += running =>
        {
            var next = S.For(running ? GameSessionService.CurrentGame : null);
            if (next == _active) return;
            _active = next;
            bool any;
            lock (Gate) any = Pads.Count > 0;
            if (any)
            {
                TweakEngine.AddLog("controller", $"Profile: {next.Name}");
                ClipToast.Show(Loc.F("Controller profile: {0}", next.Name), running ? GameSessionService.CurrentGame : Loc.T("No game running"), true);
            }
            Refresh();
        };
        Sync();
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            _scan?.Dispose();
            _scan = null;
            foreach (var s in Pads.Values) Close(s);
            Pads.Clear();
        }
    }

    /// <summary>The Controller page is open: read controllers for its live view even with Xbox controller mode off.</summary>
    public static void Hold() { Interlocked.Increment(ref _holds); Sync(); }
    public static void Release() { if (Interlocked.Decrement(ref _holds) < 0) _holds = 0; Sync(); }

    /// <summary>Starts or stops watching for controllers to match the settings, and reopens the ones that need it.</summary>
    public static void Sync()
    {
        bool wanted = S.XboxMode || _holds > 0;
        lock (Gate)
        {
            if (!wanted)
            {
                _scan?.Dispose();
                _scan = null;
                foreach (var s in Pads.Values) Close(s);
                Pads.Clear();
            }
            else _scan ??= new Timer(_ => Scan(), null, 0, 2500);
        }
        if (wanted) Task.Run(Scan);
        Fire();
    }

    /// <summary>Switches to a profile by hand (it becomes the default: the one used when no linked game runs).</summary>
    public static void Activate(PadProfile p)
    {
        if (p == null) return;
        S.DefaultProfile = p.Id;
        TweakEngine.Save();
        _active = S.For(GameSessionService.GameRunning ? GameSessionService.CurrentGame : null);
        Refresh();
    }

    /// <summary>The profile's settings changed: lights and touchpad pick them up at once.</summary>
    public static void Refresh()
    {
        _active = S.For(GameSessionService.GameRunning ? GameSessionService.CurrentGame : null);
        lock (Gate) foreach (var s in Pads.Values) { s.Touch.Release(); Lights(s); }
        Fire();
    }

    public static List<Pad> Snapshot()
    {
        lock (Gate)
            return Pads.Values.Select(s => { PadState st; lock (s.Dev.State) st = s.Dev.State.Copy(); return new Pad(s.Dev.Info, s.Dev.Exclusive, s.Xbox != null, s.Player, st); }).ToList();
    }

    static void Fire() { try { Changed?.Invoke(); } catch { } }

    static void Scan()
    {
        if (!Monitor.TryEnter(ScanGate)) return;
        try
        {
            List<PadInfo> found;
            try { found = PadDevice.Find(); } catch { return; }
            bool changed = false;
            bool xbox = S.XboxMode;
            if (xbox)
            {
                bool ready = VirtualXbox.DriverReady(out var why);
                if ((ready ? null : why) != DriverProblem) { DriverProblem = ready ? null : why; changed = true; }
            }
            lock (Gate)
            {
                foreach (var gone in Pads.Keys.Where(k => found.All(f => !string.Equals(f.Path, k, StringComparison.OrdinalIgnoreCase))).ToList())
                {
                    Close(Pads[gone]);
                    Pads.Remove(gone);
                    changed = true;
                }
                // Reopen when the mode changed: hiding the real controller only makes sense while there's an Xbox one.
                bool exclusive = xbox && S.HideReal && DriverProblem == null;
                foreach (var key in Pads.Keys.ToList())
                {
                    var s = Pads[key];
                    if (s.WantedExclusive == exclusive && (s.Xbox != null) == (xbox && DriverProblem == null)) continue;
                    Close(s);
                    Pads.Remove(key);
                    changed = true;
                }
                foreach (var info in found)
                {
                    if (Pads.ContainsKey(info.Path)) continue;
                    var s = Open(info, xbox && DriverProblem == null, exclusive);
                    if (s == null) continue;
                    Pads[info.Path] = s;
                    changed = true;
                    TweakEngine.AddLog("controller", $"{info.Name} connected ({(info.Bluetooth ? "Bluetooth" : "USB")}{(s.Xbox != null ? ", as an Xbox controller" : "")})");
                }
            }
            if (changed) Fire();
        }
        finally { Monitor.Exit(ScanGate); }
    }

    static readonly object ScanGate = new();

    static Session Open(PadInfo info, bool xbox, bool exclusive)
    {
        PadDevice dev;
        try { dev = new PadDevice(info, exclusive); }
        catch { return null; }
        var s = new Session { Dev = dev, WantedExclusive = exclusive, Player = NextPlayer() };
        if (xbox)
        {
            try
            {
                s.Xbox = new VirtualXbox();
                s.Xbox.Feedback += (strong, weak, player) =>
                {
                    double k = Active.Rumble;
                    s.Out.Strong = (byte)Math.Round(strong * k);
                    s.Out.Weak = (byte)Math.Round(weak * k);
                    if (player is >= 1 and <= 4) s.Player = player;
                    Lights(s);
                };
            }
            catch (Exception ex) { DriverProblem = "The virtual Xbox controller couldn't start: " + ex.Message; }
        }
        dev.Changed += d => OnReport(s);
        dev.Lost += d => Task.Run(Scan);
        Lights(s);
        return s;
    }

    static int NextPlayer()
    {
        for (int p = 1; p <= 4; p++) if (Pads.Values.All(x => x.Player != p)) return p;
        return 0;
    }

    static void Close(Session s)
    {
        try { s.Touch.Release(); } catch { }
        try { s.Xbox?.Dispose(); } catch { }
        try { s.Dev.Dispose(); } catch { }
    }

    static void OnReport(Session s)
    {
        var p = Active;
        PadState st;
        lock (s.Dev.State) st = s.Dev.State.Copy();
        if (s.Xbox != null) try { s.Xbox.Send(PadMapper.Map(st, p)); } catch { }
        // Both pads' touchpads are 1920 wide.
        if (p.Touchpad == "mouse" && st.Full) try { s.Touch.Update(st, p.TouchSpeed, 1920); } catch { }
        if (st.Battery >= 0) Battery(s, st);
    }

    static int _lastShown = -2;

    static void Battery(Session s, PadState st)
    {
        int low = S.LowBattery;
        if (Active.LightShowsBattery && st.Battery != _lastShown) { _lastShown = st.Battery; Lights(s); }
        if (low <= 0 || st.Cable) { s.Warned = false; return; }
        if (st.Battery > low + 5) s.Warned = false;
        if (st.Battery <= low && !s.Warned)
        {
            s.Warned = true;
            ClipToast.Show(Loc.F("{0} battery low", s.Dev.Info.Name), Loc.F("{0}% left. Plug it in soon.", st.Battery), false);
        }
    }

    static void Lights(Session s)
    {
        var p = Active;
        (byte r, byte g, byte b) c;
        if (p.LightShowsBattery) { int bat; lock (s.Dev.State) bat = s.Dev.State.Battery; c = PadMapper.BatteryColor(bat); }
        else c = PadProfile.Color(p.Light) ?? (0x7B, 0x5C, 0xFF);
        s.Out.R = c.r; s.Out.G = c.g; s.Out.B = c.b;
        s.Out.PlayerLeds = PadMapper.PlayerLeds(s.Player);
        try { s.Dev.Send(s.Out); } catch { }
    }
}
