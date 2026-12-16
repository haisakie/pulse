namespace Pulse.Core.Pads;

/// <summary>The Controller page's settings: Xbox controller mode, profiles and which games switch them on.</summary>
public class PadSettings
{
    /// <summary>PlayStation controllers show up to games as Xbox controllers (needs the ViGEmBus driver).</summary>
    public bool XboxMode { get; set; }
    /// <summary>Keep the real controller to Vanta, so games don't see it twice (only when nothing else has it open).</summary>
    public bool HideReal { get; set; } = true;
    public List<PadProfile> Profiles { get; set; } = new();
    /// <summary>The profile picked by hand: used when no game with its own profile is running.</summary>
    public string DefaultProfile { get; set; }
    /// <summary>Switch profiles by themselves when a linked game starts and closes.</summary>
    public bool AutoSwitch { get; set; } = true;
    /// <summary>A popup when a wireless controller's battery gets this low (0 = never).</summary>
    public int LowBattery { get; set; } = 15;

    /// <summary>Makes sure there's a default profile and every value is in range. Safe to call any time.</summary>
    public void Normalize()
    {
        Profiles ??= new();
        Profiles.RemoveAll(p => p == null);
        if (Profiles.Count == 0) Profiles.Add(new PadProfile { Name = "Default" });
        foreach (var p in Profiles) p.Clamp();
        // Two profiles with one ID (a copied settings file) would fight over the same game.
        var seen = new HashSet<string>();
        foreach (var p in Profiles) if (string.IsNullOrEmpty(p.Id) || !seen.Add(p.Id)) { p.Id = Guid.NewGuid().ToString("N")[..8]; seen.Add(p.Id); }
        if (Profiles.All(p => p.Id != DefaultProfile)) DefaultProfile = Profiles[0].Id;
        LowBattery = Math.Clamp(LowBattery, 0, 50);
    }

    public PadProfile Default => Profiles.FirstOrDefault(p => p.Id == DefaultProfile) ?? Profiles.FirstOrDefault();

    /// <summary>The profile for a running game (null = no game): the game's own one, else the default.</summary>
    public PadProfile For(string game)
    {
        if (AutoSwitch && !string.IsNullOrEmpty(game))
        {
            var linked = Profiles.FirstOrDefault(p => p.Games?.Any(g => string.Equals(g, game, StringComparison.OrdinalIgnoreCase)) == true);
            if (linked != null) return linked;
        }
        return Default;
    }

    /// <summary>Links a game to one profile (a game belongs to one profile at a time).</summary>
    public void Link(PadProfile p, string game)
    {
        if (p == null || string.IsNullOrWhiteSpace(game)) return;
        foreach (var other in Profiles) other.Games?.RemoveAll(g => string.Equals(g, game, StringComparison.OrdinalIgnoreCase));
        (p.Games ??= new()).Add(game);
    }
}
