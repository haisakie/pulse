using System.Diagnostics;
using System.Runtime.InteropServices;
using Pulse.Core;
using Pulse.Core.Display;

namespace Pulse.Ui;

/// <summary>
/// Pulse Color: puts your look on only while VALORANT (or Deadlock) is the window in front, and puts back exactly what you had
/// (your own vibrance and screen curves) when you leave the game, when Pulse closes, and after a crash.
/// </summary>
public static class VibranceService
{
    static System.Threading.Timer _timer;
    static Vibrance _card;
    static bool _on, _looked;
    static ColorLook _applied;
    static int _busy;
    // Alt+Tab out of a fullscreen game switches the screen's mode twice; changing colours in the middle of that adds
    // to the hitch. So Pulse waits until the game has been in front (or away) for a moment before it changes anything,
    // and only fixes a wiped look a few times per visit, so it never fights a game that keeps setting its own gamma.
    static bool _wantSeen;
    static DateTime _seenSince = DateTime.MinValue, _lastFix = DateTime.MinValue;
    static int _fixes;
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(1500);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    static VibranceSettings S => TweakEngine.State.Vibrance ??= new VibranceSettings();

    /// <summary>The graphics card's vibrance control, or null (Pulse Color still works through the screen curves).</summary>
    public static Vibrance Card
    {
        get
        {
            if (!_looked) { _looked = true; try { _card = Vibrance.Find(); } catch { } }
            return _card;
        }
    }

    public static void Init()
    {
        // Left on by a crash: put the player's own colours back first.
        try { PutBack(); } catch { }
        _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(700));
    }

    public static void Shutdown()
    {
        _timer?.Dispose();
        try { PutBack(); } catch { }
    }

    public static void Refresh() => Task.Run(Tick);

    /// <summary>The look for the game in front (VALORANT or Deadlock, when its look is on), or null.</summary>
    static ColorLook LookInFront(VibranceSettings s)
    {
        if (!s.Enabled && !s.Deadlock) return null;
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        GetWindowThreadProcessId(h, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (s.Enabled && p.ProcessName.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase)) return s.Look;
            if (s.Deadlock && p.ProcessName.Equals("deadlock", StringComparison.OrdinalIgnoreCase)) return s.DeadlockLook;
        }
        catch { }
        return null;
    }

    static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var s = S;
            var look = LookInFront(s);
            bool want = look != null;
            if (want != _wantSeen) { _wantSeen = want; _seenSince = DateTime.UtcNow; }
            bool settled = DateTime.UtcNow - _seenSince >= Settle;
            if (want)
            {
                if (!settled) return;
                if (_on && look == _applied)
                {
                    // A game in exclusive fullscreen puts its own gamma on when it starts or after Alt+Tab, and some
                    // drivers reset vibrance per game: put the look back when either happened (a few times per visit).
                    if (_fixes >= 3 || DateTime.UtcNow - _lastFix < TimeSpan.FromSeconds(2)) return;
                    bool curves = PulseColor.Holds(look, s.OwnRamps ?? new());
                    int wantVib = Math.Max(look.Vibrance, s.OwnVibrance);
                    int has = Card?.Get() ?? -1;
                    bool vib = has < 0 || Math.Abs(has - wantVib) <= 1;
                    if (curves && vib) return;
                    if (!vib) Card.Set(wantVib);
                    if (!curves) PulseColor.Set(look, s.OwnRamps ?? new());
                    _fixes++;
                    _lastFix = DateTime.UtcNow;
                    return;
                }
                if (!_on)
                {
                    // Remember exactly what the player has, before changing anything.
                    s.OwnVibrance = Card?.Get() ?? -1;
                    s.OwnRamps = PulseColor.Capture();
                    TweakEngine.Save();
                }
                // Never less vibrant than the player's own setting.
                if (Card != null) Card.Set(Math.Max(look.Vibrance, s.OwnVibrance));
                PulseColor.Set(look, s.OwnRamps ?? new());
                _on = true;
                _applied = look;
                _fixes = 0;
                _lastFix = DateTime.UtcNow;
            }
            else if (settled && (_on || s.OwnVibrance >= 0 || s.OwnRamps != null)) PutBack();
        }
        catch { }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Puts back the player's own vibrance and screen curves, if Pulse changed them.</summary>
    static void PutBack()
    {
        var s = S;
        if (s.OwnVibrance >= 0) Card?.Set(s.OwnVibrance);
        if (s.OwnRamps is { Count: > 0 }) PulseColor.Restore(s.OwnRamps);
        bool changed = s.OwnVibrance >= 0 || s.OwnRamps != null;
        s.OwnVibrance = -1;
        s.OwnRamps = null;
        _on = false;
        _applied = null;
        if (changed) TweakEngine.Save();
    }
}
