namespace Pulse.Core.Mouse;

/// <summary>
/// A named mouse setup, like a G HUB profile: what goes on the mouse (DPI, polling rate, sensor switches) and what
/// Vanta does with its buttons. Zero, null or empty means "leave it as it is". A profile can be linked to games: it's
/// switched on when one of them starts.
/// </summary>
public class MouseProfile
{
    public string Id { get; set; } = NewId();
    public string Name { get; set; }
    /// <summary>Games (as Vanta names them, "VALORANT") that switch this profile on while they run.</summary>
    public List<string> Games { get; set; } = new();
    /// <summary>Old single-game profiles (before named profiles): read once, then moved into <see cref="Games"/>.</summary>
    public string Game { get; set; }
    public int Dpi { get; set; }
    /// <summary>Every DPI stage, when the mouse has stages (written stage by stage when the mouse has as many).</summary>
    public List<int> DpiStages { get; set; } = new();
    /// <summary>The stage to switch to (0-based), or -1.</summary>
    public int ActiveStage { get; set; } = -1;
    public int PollingHz { get; set; }
    public string LiftOff { get; set; }
    public int? DebounceMs { get; set; }
    public bool? MotionSync { get; set; }
    public bool? AngleSnapping { get; set; }
    public bool? RippleControl { get; set; }
    /// <summary>Vanta's own button jobs while this profile is on: button name → action (see Pulse.Core.Input.ButtonRemap).</summary>
    public Dictionary<string, string> Remaps { get; set; } = new();

    public static string NewId() => Guid.NewGuid().ToString("N")[..10];

    /// <summary>Anything that goes on the mouse itself.</summary>
    public bool TouchesDevice => Dpi > 0 || DpiStages.Count > 0 || PollingHz > 0 || LiftOff != null || DebounceMs != null
        || MotionSync != null || AngleSnapping != null || RippleControl != null;

    /// <summary>A copy with a new id and name, for "Duplicate".</summary>
    public MouseProfile Copy(string name) => new()
    {
        Name = name, Games = new(), Dpi = Dpi, DpiStages = new(DpiStages), ActiveStage = ActiveStage, PollingHz = PollingHz,
        LiftOff = LiftOff, DebounceMs = DebounceMs, MotionSync = MotionSync, AngleSnapping = AngleSnapping, RippleControl = RippleControl,
        Remaps = new(Remaps),
    };

    /// <summary>One line for the profile list: "800 DPI · 4K Hz · 2 buttons".</summary>
    public string Summary()
    {
        var parts = new List<string>();
        if (DpiStages.Count > 0) parts.Add(string.Join(" / ", DpiStages) + " DPI");
        else if (Dpi > 0) parts.Add($"{Dpi} DPI");
        if (PollingHz > 0) parts.Add(PollingHz >= 1000 ? $"{PollingHz / 1000}K Hz" : $"{PollingHz} Hz");
        int remaps = Remaps.Count(r => !string.IsNullOrEmpty(r.Value));
        if (remaps > 0) parts.Add(remaps == 1 ? "1 button" : $"{remaps} buttons");
        return parts.Count == 0 ? "Keeps the mouse as it is" : string.Join(" · ", parts);
    }
}

public class MouseSettings
{
    /// <summary>The mouse profiles apply to, as "VVVV:PPPP" (vendor:product). Null until one is picked on the Mouse page.</summary>
    public string Device { get; set; }
    public List<MouseProfile> Profiles { get; set; } = new();
    /// <summary>The profile picked by hand: used when no game with its own profile is running.</summary>
    public string DefaultProfile { get; set; }
    /// <summary>The profile on right now (the default one, or a game's).</summary>
    public string ActiveProfile { get; set; }
    /// <summary>Switch profiles by themselves when a linked game starts and closes.</summary>
    public bool AutoSwitch { get; set; } = true;
    /// <summary>A popup when a wireless mouse's battery drops below <see cref="BatteryAlertPercent"/>.</summary>
    public bool BatteryAlert { get; set; } = true;
    public int BatteryAlertPercent { get; set; } = 15;
    /// <summary>Last battery level seen (for the alert, which shows once per drop).</summary>
    public int LastBattery { get; set; } = -1;

    // ── the first version's settings: read once by Normalize, then cleared ──
    public MouseProfile Desktop { get; set; }
    public List<MouseProfile> Games { get; set; }
    public Dictionary<string, string> Remaps { get; set; }

    /// <summary>
    /// Makes sure there's a default profile, and moves the first version's settings (a desktop profile, one profile
    /// per game, one set of button remaps) into named profiles. Safe to call any time.
    /// </summary>
    public MouseSettings Normalize()
    {
        Profiles ??= new();
        if (Desktop != null || Games is { Count: > 0 } || Remaps is { Count: > 0 })
        {
            var def = Desktop ?? new MouseProfile();
            def.Name ??= "Default";
            def.Remaps = new(Remaps ?? new());
            def.Games ??= new();
            if (!Profiles.Any(p => p.Id == def.Id)) Profiles.Insert(0, def);
            DefaultProfile = def.Id;
            foreach (var g in Games ?? new())
            {
                if (string.IsNullOrWhiteSpace(g.Game)) continue;
                g.Name ??= g.Game;
                g.Games = new() { g.Game };
                g.Game = null;
                Profiles.Add(g);
            }
        }
        Desktop = null; Games = null; Remaps = null;
        foreach (var p in Profiles)
        {
            p.Games ??= new(); p.Remaps ??= new(); p.DpiStages ??= new();
            if (string.IsNullOrEmpty(p.Id)) p.Id = MouseProfile.NewId();
            if (!string.IsNullOrWhiteSpace(p.Game) && !p.Games.Contains(p.Game, StringComparer.OrdinalIgnoreCase)) p.Games.Add(p.Game);
            p.Game = null;
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Profile";
        }
        if (Profiles.Count == 0) Profiles.Add(new MouseProfile { Name = "Default" });
        if (Get(DefaultProfile) == null) DefaultProfile = Profiles[0].Id;
        if (Get(ActiveProfile) == null) ActiveProfile = DefaultProfile;
        return this;
    }

    public MouseProfile Get(string id) => id == null ? null : Profiles.FirstOrDefault(p => p.Id == id);
    public MouseProfile Default => Get(DefaultProfile) ?? Profiles.FirstOrDefault();
    public MouseProfile Active => Get(ActiveProfile) ?? Default;

    /// <summary>The profile linked to a game (by name, ignoring case), the default one when none is (or for null).</summary>
    public MouseProfile For(string game) =>
        (game != null && AutoSwitch ? Profiles.FirstOrDefault(p => p.Games.Any(g => string.Equals(g, game, StringComparison.OrdinalIgnoreCase))) : null) ?? Default;

    /// <summary>A name not used yet: "New profile", "New profile 2"…</summary>
    public string FreeName(string stem)
    {
        if (!Profiles.Any(p => string.Equals(p.Name, stem, StringComparison.OrdinalIgnoreCase))) return stem;
        for (int i = 2; ; i++) if (!Profiles.Any(p => string.Equals(p.Name, $"{stem} {i}", StringComparison.OrdinalIgnoreCase))) return $"{stem} {i}";
    }

    /// <summary>Deletes a profile (never the last one); the default moves to the first one left.</summary>
    public bool Remove(string id)
    {
        if (Profiles.Count <= 1 || Get(id) is not { } p) return false;
        Profiles.Remove(p);
        if (DefaultProfile == id) DefaultProfile = Profiles[0].Id;
        if (ActiveProfile == id) ActiveProfile = DefaultProfile;
        return true;
    }

    /// <summary>The next (or previous) profile after the active one, wrapping round.</summary>
    public MouseProfile Next(int step)
    {
        if (Profiles.Count == 0) return null;
        int i = Math.Max(0, Profiles.IndexOf(Active));
        return Profiles[((i + step) % Profiles.Count + Profiles.Count) % Profiles.Count];
    }

    /// <summary>Something needs Vanta to watch for games: a profile linked to a game.</summary>
    public static bool WantsGames(MouseSettings s) =>
        s != null && s.AutoSwitch && (s.Profiles?.Any(p => p.Games?.Count > 0) == true || s.Games is { Count: > 0 });

    public static string DeviceId(int vendorId, int productId) => $"{vendorId:X4}:{productId:X4}";
}
