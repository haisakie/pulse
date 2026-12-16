namespace Pulse.Core.Clips;

/// <summary>
/// Which way of recording to use (0 = the fastest, best-looking one; higher = more compatible, lower quality), and when
/// to try the best one again. A capture hiccup can step recording down (Windows briefly refusing a game's window, say).
/// It used to stay down for the rest of the game, so clips stayed worse long after the hiccup had passed. Now it tries
/// the best way again, at moments that lose nothing (see <see cref="ShouldTryUp"/>), and goes straight back down if
/// that still gives no picture.
/// </summary>
public sealed class QualityLadder
{
    /// <summary>How long to record at a lower step before trying the best one again.</summary>
    public static readonly TimeSpan AfterDown = TimeSpan.FromMinutes(2);
    /// <summary>After a try that failed: how long before the next one.</summary>
    public static readonly TimeSpan Backoff = TimeSpan.FromMinutes(10);

    public int Level { get; set; }
    int _returnTo = -1;
    DateTime _downAt, _nextTry;

    /// <summary>A try at the best way is running (one chance: no picture goes straight back to the step that worked).</summary>
    public bool Trying => _returnTo >= 0;

    public void Reset() { Level = 0; _returnTo = -1; _downAt = default; _nextTry = default; }

    /// <summary>No picture at this step. Back to the step that worked (when this was a try), else one step down.</summary>
    /// <returns>"back", "down", or null when there's nowhere lower to go.</returns>
    public string NoPicture(DateTime now, int max)
    {
        if (_returnTo >= 0)
        {
            Level = _returnTo;
            _returnTo = -1;
            _downAt = now;
            _nextTry = now + Backoff;
            return "back";
        }
        if (Level >= max) return null;
        Level++;
        _downAt = now;
        return "down";
    }

    /// <summary>The picture came through. True when that was a try at the best way, which worked.</summary>
    public bool Worked()
    {
        if (_returnTo < 0) return false;
        _returnTo = -1;
        _nextTry = default;
        return true;
    }

    /// <summary>Is it time to try the best way again (recording is about to restart anyway, or a clip was just saved)?</summary>
    public bool ShouldTryUp(DateTime now) => Level > 0 && _returnTo < 0 && now - _downAt >= AfterDown && now >= _nextTry;

    public void TryUp()
    {
        if (Level == 0) return;
        _returnTo = Level;
        Level = 0;
    }
}
