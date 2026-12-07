using Pulse.Core.Roblox;

namespace Pulse.Core.Games;

/// <summary>What Vanta changed in one .exe's NVIDIA profile, so Undo can put it back exactly.</summary>
public class NvGameBackup
{
    public string Exe { get; set; } = "";
    public List<NvBackup> Backups { get; set; } = new();
}

/// <summary>
/// NVIDIA's Low Latency Mode at Ultra, set in each game's own NVIDIA profile (the same place NVIDIA Control Panel's
/// Program Settings writes), for games without NVIDIA Reflex. NVIDIA's latency guide: "If NVIDIA Reflex is not
/// available, your next best option is to turn on the Ultra Low Latency mode", and Reflex overrides it where both are on.
/// It works in DirectX 9 and 11 games; in DirectX 12 and Vulkan games the game itself decides, so nothing changes there.
/// Nothing global changes, and every value is backed up and put back on undo.
/// </summary>
public static class NvidiaLatency
{
    /// <summary>Low Latency Mode: Ultra (CPL state 2, ultra low latency on, one frame queued). Same values the Roblox page uses.</summary>
    public static List<NvSetting> Ultra() => new()
    {
        new(NvidiaCatalog.ULL_CPL_STATE, "Low Latency Mode", 2, "Ultra"),
        new(NvidiaCatalog.ULL_ENABLED, "Ultra Low Latency", 1, "On"),
        new(NvidiaCatalog.PRERENDERLIMIT, "Max pre-rendered frames", 1, "1"),
    };

    static Dictionary<string, List<NvGameBackup>> Saved => TweakEngine.State.NvidiaLatency ??= new();

    /// <summary>Is Ultra set for this game by Vanta?</summary>
    public static bool IsOn(string gameId) => Saved.ContainsKey(gameId);

    /// <summary>
    /// Games it's for: known or added games with an .exe and no NVIDIA Reflex. Roblox has its own page for NVIDIA
    /// settings, and "Any other game" has no .exe.
    /// </summary>
    public static bool Fits(KnownGame g) =>
        g != null && !g.Reflex && !g.IsAddTile && g.Id != "other" && g.Id != "roblox" && g.Exes is { Length: > 0 };

    static NvTarget Target(KnownGame g, string exe) => new(exe.ToLowerInvariant(), $"{g.Name} (Vanta)", g.Name);

    /// <summary>Sets Ultra in each of the game's .exe profiles. Throws if the driver refuses (nothing is saved then).</summary>
    public static void Apply(KnownGame g)
    {
        if (IsOn(g.Id)) return;
        var done = new List<NvGameBackup>();
        try
        {
            foreach (var exe in g.Exes.Where(e => e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
                done.Add(new NvGameBackup { Exe = exe, Backups = NvidiaProfile.Apply(Ultra(), Target(g, exe)) });
        }
        catch
        {
            // Put back the ones that went through, so a half-done change never stays.
            foreach (var d in done) try { NvidiaProfile.Undo(d.Backups, Target(g, d.Exe)); } catch { }
            throw;
        }
        if (done.Count == 0) return;
        Saved[g.Id] = done;
        TweakEngine.Save();
    }

    /// <summary>Puts the game's NVIDIA profile back exactly as it was.</summary>
    public static void Undo(KnownGame g)
    {
        if (!Saved.TryGetValue(g.Id, out var list)) return;
        foreach (var d in list) NvidiaProfile.Undo(d.Backups, Target(g, d.Exe));
        Saved.Remove(g.Id);
        TweakEngine.Save();
    }
}
