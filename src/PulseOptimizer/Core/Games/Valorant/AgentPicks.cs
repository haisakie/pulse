namespace Pulse.Core.Games.Valorant;

/// <summary>
/// Your best agents for a map, from your own matches only (nobody else's data, no guesses about other players). Each
/// agent's win rate on the map is pulled toward its win rate everywhere until there are enough games on the map to
/// trust (so one lucky win doesn't make it your best), then combat score breaks ties.
/// </summary>
public static class AgentPicks
{
    public sealed record Pick(string Agent, int Games, double WinPct, double Acs, double Kd, int MapGames, double MapWinPct, double Score)
    {
        /// <summary>"6 games on Ascent · 67% won · 245 ACS", or the overall numbers when it's new on this map.</summary>
        public string LineFor(string map) => MapGames > 0
            ? Pulse.Ui.Loc.F("{0} games on {1} · {2:0}% won · {3:0} ACS", MapGames, map, MapWinPct, Acs)
            : Pulse.Ui.Loc.F("New on {0} · {1:0}% won overall · {2:0} ACS", map, WinPct, Acs);
    }

    /// <summary>Games on a map that count as much as everything else you've played on the agent.</summary>
    const double Prior = 4;

    /// <summary>
    /// Your agents ranked for <paramref name="map"/> (best first). Agents with fewer than <paramref name="minGames"/>
    /// games in total aren't suggested: too little to go on.
    /// </summary>
    public static List<Pick> For(IReadOnlyList<VMatch> mine, string map, int take = 3, int minGames = 2)
    {
        var picks = new List<Pick>();
        if (mine == null || mine.Count == 0) return picks;
        foreach (var g in mine.Where(m => m.MeP != null && m.MyAgent.Length > 0 && VMatch.Counts(m.Queue)).GroupBy(m => m.MyAgent))
        {
            var all = g.ToList();
            if (all.Count < minGames) continue;
            double win = 100.0 * all.Count(m => m.Won) / all.Count;
            var onMap = all.Where(m => string.Equals(m.Map, map, StringComparison.OrdinalIgnoreCase)).ToList();
            double mapWin = onMap.Count == 0 ? 0 : 100.0 * onMap.Count(m => m.Won) / onMap.Count;
            // The map's own record, trusted more the more you've played it there.
            double blended = (mapWin * onMap.Count + win * Prior) / (onMap.Count + Prior);
            double acs = Average(onMap.Count >= 2 ? onMap : all, m => Analysis.Totals(m, m.Me).Acs);
            int kills = all.Sum(m => m.MeP?.Kills ?? 0), deaths = all.Sum(m => m.MeP?.Deaths ?? 0);
            double kd = deaths == 0 ? kills : (double)kills / deaths;
            // Winning is what counts; combat score (about 200 is average) nudges between close ones.
            double score = blended + (acs - 200) / 20;
            picks.Add(new Pick(g.Key, all.Count, win, acs, kd, onMap.Count, mapWin, score));
        }
        return picks.OrderByDescending(p => p.Score).Take(take).ToList();
    }

    /// <summary>Your record on a map: games, win %, ACS (0 games when you haven't played it).</summary>
    public static (int Games, double WinPct, double Acs) OnMap(IReadOnlyList<VMatch> mine, string map)
    {
        var on = (mine ?? new List<VMatch>()).Where(m => m.MeP != null && VMatch.Counts(m.Queue) && string.Equals(m.Map, map, StringComparison.OrdinalIgnoreCase)).ToList();
        return on.Count == 0 ? (0, 0, 0) : (on.Count, 100.0 * on.Count(m => m.Won) / on.Count, Average(on, m => Analysis.Totals(m, m.Me).Acs));
    }

    /// <summary>Your own saved matches (the signed-in account's), newest first, at most 60.</summary>
    public static List<VMatch> Mine()
    {
        var all = VStore.ForCoach();
        if (all.Count == 0) return all;
        var me = Live.ValorantMatches.SignedIn is { } signed && all.Any(m => m.Me == signed) ? signed : all[0].Me;
        return all.Where(m => m.Me == me).Take(60).ToList();
    }

    static double Average(IEnumerable<VMatch> ms, Func<VMatch, double> f)
    {
        var v = ms.Select(f).Where(x => !double.IsNaN(x)).ToList();
        return v.Count == 0 ? 0 : v.Average();
    }
}
