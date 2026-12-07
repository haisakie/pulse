namespace Pulse.Core.Games.Valorant;

/// <summary>
/// The stretched resolutions worth trying, with what each is good for and which VALORANT pros play on it. Pro lists
/// are from ProSettings.net's VALORANT list (December 2026); players change setups, so they're a snapshot.
/// </summary>
public static class StretchedPicks
{
    public sealed record Pick(int W, int H, string Shape, string Why, string[] Pros);

    public static readonly Pick[] All =
    {
        new(1440, 1080, "4:3", "The sharpest 4:3 on a 1080p monitor: keeps every vertical pixel.",
            new[] { "spikeziN", "trent", "kaajak", "Ethan", "brawk", "Mendo", "Suygetsu", "Jamppi", "OXY" }),
        new(1280, 960, "4:3", "The classic 4:3 most stretched pros use. A little softer, a little more FPS.",
            new[] { "benjyfishy", "leaf", "marteen", "Keiko", "mimi", "xccurate", "nAts", "kamo", "Sheydos", "Sayonara", "Boo", "Lukxo", "Wo0t" }),
        new(1920, 1440, "4:3", "The sharp 4:3 for 1440p monitors.",
            new[] { "TenZ" }),
        new(1680, 1050, "16:10", "A mild stretch: wider than native, without the full 4:3 look.",
            new[] { "tarik", "Cryocells", "DaviH", "Smoggy" }),
        new(1280, 1024, "5:4", "Even more stretch than 4:3.",
            new[] { "cgrs", "Avez" }),
        new(1440, 900, "16:10", "A light stretch at a lower resolution for extra FPS.",
            new[] { "f0rsakeN" }),
        new(1600, 1200, "4:3", "The 1280×960 look on a 1440p monitor.",
            Array.Empty<string>()),
        new(1400, 1050, "4:3", "Between 1440×1080 and 1280×960: nearly as sharp.",
            Array.Empty<string>()),
        new(1024, 768, "4:3", "For the most FPS on a slower PC. Noticeably softer.",
            Array.Empty<string>()),
    };

    /// <summary>The pick that suits a screen this tall: the 4:3 that keeps all its vertical pixels.</summary>
    public static Pick BestFor(int screenHeight) => screenHeight switch
    {
        >= 1440 => All.First(p => p.W == 1920 && p.H == 1440),
        >= 1200 => All.First(p => p.W == 1600 && p.H == 1200),
        >= 1080 => All.First(p => p.W == 1440 && p.H == 1080),
        _ => All.First(p => p.W == 1024 && p.H == 768),
    };

    /// <summary>Picks that fit on a screen this tall (taller ones can't be shown on it).</summary>
    public static IEnumerable<Pick> For(int screenHeight) => screenHeight <= 0 ? All : All.Where(p => p.H <= screenHeight);
}
