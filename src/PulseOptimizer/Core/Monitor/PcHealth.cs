namespace Pulse.Core.Monitor;

public enum HealthLevel { Good, Warn, Bad }

/// <summary>One thing the health score looked at, with what it found and what to do.</summary>
public sealed record HealthCheck(string Area, HealthLevel Level, string Found, string Fix, int Cost);

/// <summary>
/// Vanta health: a 0-100 score from what the PC is doing right now (temperatures, memory, storage, background load,
/// how long since a restart, whether the graphics card is holding itself back), each with a plain fix. Heat and a
/// card that throttles cost the most, because they cost FPS; the rest are smaller.
/// </summary>
public static class PcHealth
{
    /// <param name="cpuAvg">Average CPU load over the last minute (0..1).</param>
    /// <param name="gaming">A game is running (high load is expected then, not a problem).</param>
    public static (int Score, List<HealthCheck> Checks) Rate(Reading r, double cpuAvg, bool gaming)
    {
        var list = new List<HealthCheck>();
        void Add(string area, HealthLevel level, string found, string fix, int cost) => list.Add(new(area, level, found, fix, level == HealthLevel.Good ? 0 : cost));

        if (r.GpuTempC is double g)
        {
            if (g >= 87) Add("Graphics card heat", HealthLevel.Bad, $"{g:0} °C, hot enough to slow itself down", "Clean the dust out of its fans, make sure the case has air coming in, or lower the power limit on the GPU tuning page.", 25);
            else if (g >= 80) Add("Graphics card heat", HealthLevel.Warn, $"{g:0} °C, warm", "Fine for a game, but more airflow (or a fan curve) gives it room to boost higher.", 8);
            else Add("Graphics card heat", HealthLevel.Good, $"{g:0} °C", "", 0);
        }
        if (r.GpuLimit is { } why && gaming)
            Add("Graphics card speed", why == "Power limit" ? HealthLevel.Warn : HealthLevel.Bad, $"Held back by {why.ToLowerInvariant()}",
                why == "Temperature" ? "It's too hot to keep its full speed: more airflow, cleaner fans." : why == "Power limit" ? "Normal at full load. Raising the power limit (GPU tuning) can give a few more FPS." : "The card is slowing itself down: check its power cables and temperatures.", why == "Power limit" ? 3 : 15);
        if (r.BoardTempC is double b)
        {
            if (b >= 95) Add("Processor area heat", HealthLevel.Bad, $"{b:0} °C", "Check the CPU cooler is seated and its fan spins; old thermal paste can be the cause.", 20);
            else if (b >= 85) Add("Processor area heat", HealthLevel.Warn, $"{b:0} °C", "Warm. More case airflow or a cleaner cooler helps.", 6);
            else Add("Processor area heat", HealthLevel.Good, $"{b:0} °C", "", 0);
        }

        double ram = r.RamTotal > 0 ? r.RamUsed / r.RamTotal : 0;
        if (ram >= 0.92) Add("Memory", HealthLevel.Bad, $"{ram:P0} in use", "Close apps you don't need (browsers with many tabs use the most). Games stutter when memory runs out.", 15);
        else if (ram >= 0.82) Add("Memory", HealthLevel.Warn, $"{ram:P0} in use", "Getting full: close a few apps before you play.", 6);
        else Add("Memory", HealthLevel.Good, $"{ram:P0} in use", "", 0);

        if (r.VramUsed is double vu && r.VramTotal is double vt && vt > 0)
        {
            double v = vu / vt;
            if (v >= 0.95 && gaming) Add("Video memory", HealthLevel.Warn, $"{v:P0} in use", "The game's textures are filling the card: one step lower texture quality stops the stutter.", 6);
        }

        var sys = r.Drives.FirstOrDefault(d => d.System);
        if (sys != null && sys.Total > 0)
        {
            double free = (double)sys.Free / sys.Total;
            string gb = Format.Bytes(sys.Free, 0);
            if (free < 0.08) Add("Storage", HealthLevel.Bad, $"Only {gb} free on {sys.Name}", "Windows and games slow down on a full drive. Debloat and Keep it fresh clear space; old clips go too.", 12);
            else if (free < 0.15) Add("Storage", HealthLevel.Warn, $"{gb} free on {sys.Name}", "Getting full. Clear some space before the next big game update.", 5);
            else Add("Storage", HealthLevel.Good, $"{gb} free on {sys.Name}", "", 0);
        }

        if (!gaming)
        {
            var top = r.TopApps.FirstOrDefault();
            if (cpuAvg >= 0.35) Add("Background load", HealthLevel.Warn, $"{cpuAvg:P0} CPU with no game running" + (top != null ? $", mostly {top.Name}" : ""), "Something is working in the background. If it's not an update or a scan, close it before you play.", 8);
            else Add("Background load", HealthLevel.Good, $"{cpuAvg:P0} CPU at rest", "", 0);
        }

        if (r.Uptime.TotalDays >= 7) Add("Restart", HealthLevel.Warn, $"On for {(int)r.Uptime.TotalDays} days", "A restart clears out leaks and finishes updates. Do it before a long session.", 5);

        int score = Math.Clamp(100 - list.Sum(c => c.Cost), 0, 100);
        return (score, list);
    }

    public static string Word(int score) => score >= 90 ? "Great" : score >= 75 ? "Good" : score >= 55 ? "Needs attention" : "Struggling";
}
