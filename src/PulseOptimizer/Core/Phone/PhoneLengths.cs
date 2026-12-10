namespace Pulse.Core.Phone;

/// <summary>The replay lengths the phone's Save buttons offer.</summary>
public static class PhoneLengths
{
    /// <summary>Up to four: the usual lengths shorter than what the replay keeps, then the whole replay.</summary>
    public static List<int> For(int replaySeconds)
    {
        int replay = Math.Max(5, replaySeconds);
        var l = new[] { 15, 30, 60, 120, 300 }.Where(x => x < replay).ToList();
        l.Add(replay);
        return l.TakeLast(4).ToList();
    }
}
