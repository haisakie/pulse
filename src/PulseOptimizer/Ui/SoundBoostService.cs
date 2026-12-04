using System.Diagnostics;
using Pulse.Core;
using Pulse.Core.Audio;
using Pulse.Core.Measurement;

namespace Pulse.Ui;

/// <summary>
/// Keeps the sound boost running: every few seconds it sends the boosted apps that are open to the virtual cable,
/// sets each one's share, and plays the cable louder on your output. Puts every app back when the boost is turned
/// off for it, or when Vanta closes.
/// </summary>
public static class SoundBoostService
{
    static SoundBoostSettings S => TweakEngine.State.SoundBoost ??= new SoundBoostSettings();
    static readonly object Gate = new();
    static System.Threading.Timer _timer;
    static SoundBoost _engine;
    static string _engineCable, _engineOutput;
    static readonly Dictionary<int, string> _routed = new(); // pid → program name, sent to the cable by Vanta

    /// <summary>Why it isn't boosting right now (null when it is, or nothing is boosted).</summary>
    public static string Status { get; private set; }
    public static bool Running => _engine != null;

    public static void Init()
    {
        if (_timer != null) return;
        _timer = new System.Threading.Timer(_ => Sync(), null, 1500, 3000);
    }

    /// <summary>Settings changed on the Sound boost page: apply them now.</summary>
    public static void Refresh() => Task.Run(Sync);

    static void Sync()
    {
        lock (Gate)
        {
            try { SyncCore(); }
            catch (Exception ex) { Status = ex.Message; }
        }
    }

    static void SyncCore()
    {
        var s = S;
        var boosted = s.Apps.Where(kv => kv.Value > 1.001).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        // Apps no longer boosted (or no cable any more): back to the normal output, at full volume.
        var keepCable = boosted.Count > 0 && !string.IsNullOrEmpty(s.CableId);
        foreach (var (pid, name) in _routed.ToList())
            if (!keepCable || !boosted.ContainsKey(name) || !Alive(pid)) Restore(pid);

        if (!keepCable) { StopEngine(); Status = boosted.Count > 0 ? "Pick the virtual cable to use." : null; return; }
        if (!AppRouting.Supported) { StopEngine(); Status = "Sound boost needs Windows 10 (April 2018 update) or newer."; return; }
        var problem = SoundBoost.Problem(s.CableId, s.OutputId, CoreAudio.DefaultPlayback());
        if (problem != null) { StopEngine(); Status = problem; foreach (var pid in _routed.Keys.ToList()) Restore(pid); return; }

        // The boosted apps that are open now (every process of each: browsers play sound from helper processes).
        var running = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, pid) in GameDetector.Processes())
            if (boosted.ContainsKey(name)) (running.TryGetValue(name, out var set) ? set : running[name] = new()).Add(pid);

        foreach (var (name, pids) in running)
            foreach (var pid in pids)
                if (!_routed.ContainsKey(pid) && AppRouting.Set(pid, s.CableId)) _routed[pid] = name;

        var (master, volumes) = SoundBoost.Levels(boosted.Where(kv => running.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
        foreach (var (name, pids) in running)
            CoreAudio.SetAppVolume(s.CableId, pids, volumes.TryGetValue(name, out var v) ? v : 1f);

        if (_engine == null || _engineCable != s.CableId || _engineOutput != s.OutputId)
        {
            StopEngine();
            _engine = new SoundBoost();
            _engine.Start(s.CableId, s.OutputId);
            _engineCable = s.CableId; _engineOutput = s.OutputId;
        }
        _engine.Gain = (float)master;
        Status = _engine.Error;
    }

    static void Restore(int pid)
    {
        _routed.Remove(pid);
        if (!Alive(pid)) return;
        AppRouting.Set(pid, null);
        CoreAudio.SetAppVolume(null, new HashSet<int> { pid }, 1f);
        try { CoreAudio.SetAppVolume(S.CableId, new HashSet<int> { pid }, 1f); } catch { }
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
    }

    static void StopEngine()
    {
        _engine?.Dispose();
        _engine = null;
        _engineCable = _engineOutput = null;
    }

    /// <summary>Vanta is closing: every boosted app goes back to the normal output so nothing stays silent.</summary>
    public static void Shutdown()
    {
        _timer?.Dispose();
        _timer = null;
        lock (Gate)
        {
            foreach (var pid in _routed.Keys.ToList()) try { Restore(pid); } catch { }
            StopEngine();
        }
    }
}
