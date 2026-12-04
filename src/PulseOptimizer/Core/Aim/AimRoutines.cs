namespace Pulse.Core.Aim;

/// <summary>A playlist to load in an aim trainer: by share code (KovaaK's) or by name (Aim Lab's playlist search).</summary>
public record AimRoutine(string Group, string Name, string By, string Trainer, string Code, string What);

/// <summary>
/// The playlists on the Aim training page, as their makers published them (November 2026). Share codes can stop loading
/// when a maker replaces a playlist; the page says so. Sources: Voltaic's Season 5.5 announcement and its Daily Improvement
/// Method and weakness-routine documents, Steam guides by their makers, Aimlabs' own articles, and CONTINIUM's sheet of
/// pro players' playlists.
/// </summary>
public static class AimRoutines
{
    public static readonly AimRoutine[] All =
    {
        // Test yourself: the same scenarios every time, so the scores compare week to week.
        new("Test yourself", "Voltaic benchmarks S5.5, Novice", "Voltaic", "KovaaK's", "KovaaKsCapturingMountedHighground",
            "21 scenarios across clicking, tracking and switching. Start here if you're new to aim training. Play each a few times and keep your best."),
        new("Test yourself", "Voltaic benchmarks S5.5, Intermediate", "Voltaic", "KovaaK's", "KovaaKsCarryingNarrowCt",
            "The same aim types, harder. You don't need every Novice rank first: scores here count too."),
        new("Test yourself", "Voltaic benchmarks S5.5, Advanced", "Voltaic", "KovaaK's", "KovaaKsChallengingNastyArmorshard",
            "For players already ranked in Intermediate."),

        // Daily routines.
        new("Every day", "Voltaic Daily Improvement Method, Novice", "Lowgravity56", "KovaaK's", "KovaaKsSneakingBrickredBinding",
            "A different aim type each day, so a week covers everything. Made as a day-to-day alternative to grinding benchmarks."),
        new("Every day", "Voltaic Daily Improvement Method, Intermediate", "Lowgravity56", "KovaaK's", "KovaaKsTrackingBurntsiennaPatrol",
            "The same plan for Intermediate players."),
        new("Every day", "Voltaic Daily Improvement Method, Advanced", "Lowgravity56", "KovaaK's", "KovaaKsAcingCapturedStrike",
            "The same plan for Advanced players."),
        new("Every day", "VALORANT routine", "Trippez and IsakS (VALORANT coach)", "KovaaK's", "KovaaKsHipfiringRedCrucible",
            "Built around how VALORANT fights play out. Works for other tactical shooters too."),
        new("Every day", "VALORANT Aim Basics Routine", "Lowgravity56", "Aim Lab", null,
            "24 minutes: 8 one-minute tasks played 3 times, covering flicks, micro-corrections and smoothness. Works as a warm-up too. Search its name in Aim Lab's playlists."),
        new("Every day", "Voltaic Tracking Control and Stability Essentials", "Lowgravity56", "Aim Lab", null,
            "Raw control and smooth tracking for games where fights last longer (Overwatch, Apex, Deadlock). Comes in Easy and Intermediate."),

        // Fix a weakness: 10 to 15 minutes on top of the main routine.
        new("Fix a weakness", "Smoothness and precision", "Voltaic with Viscose", "KovaaK's", "KOVAAKSBOOMSTICKINGFASTGULAG",
            "20 to 30 minutes, for players up to Platinum in precise tracking. Play it on top of your usual routine."),
        new("Fix a weakness", "VT VALORANT Anti-Strafing Balanced", "Lowgravity56", "Aim Lab", null,
            "Tracking and flicking against players who spam A and D."),

        // Warm-ups before you queue.
        new("Before you play", "VALORANT Ramp Warmup", "VT MINIGOD", "Aim Lab", null,
            "About 20 minutes that ramps up from easy to fast, to play right before your matches."),
        new("Before you play", "kaajak's warm-up", "kaajak (FNATIC)", "KovaaK's", "KovaaKsRevolvingFlyDoor",
            "The warm-up playlist kaajak shares as his own."),

        // Pros' own playlists.
        new("Pros' playlists", "Demon1", "Demon1 (VALORANT)", "KovaaK's", "KovaaKsCheatingCopperFlashbang", null),
        new("Pros' playlists", "zekken", "zekken (MIBR, VALORANT)", "KovaaK's", "KovaaKsStartingVividtangerineGasmask", null),
        new("Pros' playlists", "Chronicle", "Chronicle (Team Vitality, VALORANT)", "KovaaK's", "KovaaKsPoppingCopperShotgun", null),
        new("Pros' playlists", "Alfajer", "Alfajer (FNATIC, VALORANT)", "KovaaK's", "KovaaKsJigglepeekingRedDoor", null),
        new("Pros' playlists", "Peterbot", "Peterbot (Fortnite)", "KovaaK's", "KovaaKsCapturingCapturedGunsmith", null),
    };

    /// <summary>What the people who train aim best agree on, in short (Voltaic's Aim FAQ and Aimlabs' guide to building a playlist).</summary>
    public static readonly (string Title, string Text)[] Tips =
    {
        ("How long", "If you play at least twice as long as you train, 1 to 2 hours of aim training is plenty. Spread it out: one long session without breaks makes injuries and bad habits more likely."),
        ("Before or after you play", "Training before you play works as your warm-up. If it leaves you tired for your games, train after them instead."),
        ("Pick the right difficulty", "Choose scenarios that push you without being far too hard: way-too-hard scenarios build bad habits. If a routine feels easy, move up a level."),
        ("One main routine, then your weak spot", "Keep one main routine so your scores compare day to day, and add 10 to 15 minutes on what you're worst at."),
        ("Test yourself weekly", "Play your benchmarks once a week, each scenario 5 to 10 times, and go by the average. One lucky run says little."),
        ("Raise your worst day", "Consistency beats peaks: aim for your worst day to be better than last week's worst. Vanta shows the worst of your last 5 runs for that."),
        ("Stay loose", "Most players grip too hard without noticing. Spend 5 to 10 minutes a day on any scenario focusing only on staying relaxed. Binding shoot to the spacebar for a run shows how light the mouse should feel."),
        ("Settings", "25 to 35 cm per 360 suits most players (20 to 40 is the usual range), DPI between 800 and 3200, and at least 103 field of view in the trainer."),
        ("Stuck?", "If scores stop moving after hours of practice, something basic is usually off: setup, posture, grip or settings. Fix that before playing more."),
    };
}
