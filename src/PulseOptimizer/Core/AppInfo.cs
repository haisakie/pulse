namespace Pulse.Core;

/// <summary>Where Pulse lives online. Updates and the Clips FFmpeg download come only from these GitHub releases.</summary>
public static class AppInfo
{
    /// <summary>Pulse's home: updates and downloads come from here first.</summary>
    public const string Repo = "haisakie/pulse";

    /// <summary>Pulse's earlier homes (on hold). Still checked after, so nothing breaks if they come back.</summary>
    public const string PreviousRepo = "PulseOptimizerApp/Pulse";
    public const string OldRepo = "PulseOptimizer-app/PulseOptimizer";

    /// <summary>Every place Pulse may download its own releases from, newest home first.</summary>
    public static readonly string[] Repos = { Repo, PreviousRepo, OldRepo };

    public const string Website = "https://haisakie.github.io/pulse-web/";

    /// <summary>Pulse's clip server (server/clip-links): keeps shared clips for 7 days and gives each a page Discord shows as a player.</summary>
    public const string ClipLinks = "https://pulse-clips.pulseclips.workers.dev";
}
