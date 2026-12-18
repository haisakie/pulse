namespace Pulse.Core.Poe2;

/// <summary>The Path of Exile 2 page: the imported build, the in-game guide and death replays.</summary>
public sealed class Poe2Settings
{
    /// <summary>The build's Path of Building code (kept so the guide works offline), and where it came from.</summary>
    public string Code { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime Imported { get; set; }
    /// <summary>Show the guide over the game while it runs.</summary>
    public bool ShowGuide { get; set; } = true;
    /// <summary>Save the last moments as a clip when your character dies (needs Clips recording).</summary>
    public bool DeathClips { get; set; } = true;
    /// <summary>The guide's place on screen (-1: the default, left of center).</summary>
    public double OverlayLeft { get; set; } = -1;
    public double OverlayTop { get; set; } = -1;
    public bool Collapsed { get; set; }
    /// <summary>Your character's name, as the game's log writes it (learnt from your level-ups).</summary>
    public string Character { get; set; } = "";
    public int LastLevel { get; set; }
    public string LastClass { get; set; } = "";
}
