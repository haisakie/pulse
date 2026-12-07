using System.Text.Json;

namespace Pulse.Core.Games.Live;

/// <summary>
/// Agent select, your side only: which map and queue it is and which agent you've picked. Read from Riot's pregame
/// service with the Riot Client's own login on this PC, like the game does. Nothing about other players is read.
/// </summary>
public static class ValorantPregame
{
    public sealed record Info(string Map, string Queue, string MyAgent, bool Locked);

    /// <summary>The agent select you're in, or null (not in one, or the Riot Client can't be reached).</summary>
    public static async Task<Info> Load()
    {
        try
        {
            var s = await ValorantMatches.Login();
            if (s == null || string.IsNullOrEmpty(s.Region)) return null;
            var glz = $"https://glz-{s.Region}-1.{s.Shard}.a.pvp.net";
            using var me = await ValorantMatches.Get(s, $"{glz}/pregame/v1/players/{s.Puuid}");
            var id = me?.RootElement.Str("MatchID");
            if (string.IsNullOrEmpty(id)) return null;
            using var match = await ValorantMatches.Get(s, $"{glz}/pregame/v1/matches/{id}");
            if (match == null) return null;
            var root = match.RootElement;
            string agent = "", state = "";
            if (root.Get("AllyTeam", "Players") is { ValueKind: JsonValueKind.Array } players)
                foreach (var p in players.EnumerateArray())
                    if (p.Str("Subject") == s.Puuid) { agent = p.Str("CharacterID"); state = p.Str("CharacterSelectionState"); }
            string queue = root.Str("QueueID");
            if (string.IsNullOrEmpty(queue) && root.Get("MatchmakingData", "QueueID") is { ValueKind: JsonValueKind.String } q) queue = q.GetString();
            return new Info(ValorantMatches.MapName(root.Str("MapID")), queue ?? "",
                string.IsNullOrEmpty(agent) ? "" : ValorantMatches.AgentName(agent), state == "locked");
        }
        catch { return null; }
    }
}
