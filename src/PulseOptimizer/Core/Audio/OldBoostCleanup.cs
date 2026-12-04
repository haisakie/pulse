using System.Diagnostics;

namespace Pulse.Core.Audio;

/// <summary>What the removed Sound boost page saved: only read now, to put its apps back.</summary>
public sealed class SoundBoostSettings
{
    public string CableId { get; set; }
    public Dictionary<string, double> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Sound boost was removed. It sent boosted apps to a virtual cable, and Windows remembers that per program, so if
/// Vanta ever closed without putting an app back, that app would stay silent. While any boosted app is still
/// unchecked, this looks every 30 seconds for it running and sends it back to the normal device, then forgets it.
/// </summary>
public static class OldBoostCleanup
{
    public static void Start()
    {
        var s = TweakEngine.State.SoundBoost;
        if (s == null || s.Apps.Count == 0 || string.IsNullOrEmpty(s.CableId)) { if (s != null && s.Apps.Count > 0) Forget(); return; }
        var t = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    if (Pass()) return;
                    Thread.Sleep(30000);
                }
            }
            catch { }
        }) { IsBackground = true, Name = "Vanta old sound boost cleanup" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>One look: resets every boosted app that's open. True when none are left to check.</summary>
    static bool Pass()
    {
        var s = TweakEngine.State.SoundBoost;
        if (s == null || s.Apps.Count == 0) return true;
        if (!AppRouting.Supported) { Forget(); return true; }
        var done = new List<string>();
        foreach (var name in s.Apps.Keys.ToList())
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); } catch { continue; }
            if (procs.Length == 0) continue;
            foreach (var p in procs)
            {
                try
                {
                    var dev = AppRouting.Get(p.Id);
                    if (dev != null && string.Equals(dev, s.CableId, StringComparison.OrdinalIgnoreCase)) AppRouting.Set(p.Id, null);
                }
                catch { }
                finally { p.Dispose(); }
            }
            done.Add(name);
        }
        if (done.Count == 0) return false;
        foreach (var n in done) s.Apps.Remove(n);
        if (s.Apps.Count == 0) Forget(); else TweakEngine.Save();
        return s.Apps.Count == 0;
    }

    static void Forget()
    {
        TweakEngine.State.SoundBoost = new SoundBoostSettings();
        TweakEngine.Save();
    }
}
