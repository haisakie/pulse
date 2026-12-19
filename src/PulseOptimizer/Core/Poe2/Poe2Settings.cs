namespace Pulse.Core.Poe2;

/// <summary>The Path of Exile 2 page: the imported build and the in-game guide.</summary>
public sealed class Poe2Settings
{
    /// <summary>The build's Path of Building code (kept so the guide works offline), and where it came from.</summary>
    public string Code { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime Imported { get; set; }
    /// <summary>Show the guide over the game while it runs.</summary>
    public bool ShowGuide { get; set; } = true;
    /// <summary>The guide's place on screen (-1: the default, left of center).</summary>
    public double OverlayLeft { get; set; } = -1;
    public double OverlayTop { get; set; } = -1;
    public bool Collapsed { get; set; }
    /// <summary>Your character's name, as the game's log writes it (learnt from your level-ups).</summary>
    public string Character { get; set; } = "";
    public int LastLevel { get; set; }
    public string LastClass { get; set; } = "";
    /// <summary>The build maker's choices (JSON), so a made build can be opened and changed again.</summary>
    public string Maker { get; set; } = "";
    /// <summary>Your changes to the build (skills, passives, gear, stage levels), as JSON; empty: the build as it came.</summary>
    public string Edits { get; set; } = "";
}
