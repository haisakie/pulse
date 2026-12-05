using System.IO;
using Pulse.Core;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// "Have links ready": when a game closes, its newest clip is made into a link copy and uploaded in the background, so
/// Get link only has to copy it. A link nobody copied within 3 hours is taken off the server.
/// </summary>
public static class InstantLinks
{
    static ClipSettings S => TweakEngine.State.Clips;
    static string _newest;
    static DateTime _newestAt;
    static int _busy;
    static System.Threading.Timer _sweep;
    public static readonly TimeSpan KeepUnshared = TimeSpan.FromHours(3);

    public static void Init()
    {
        ClipsService.Saved += path =>
        {
            if (ClipsService.Game != null || path.Contains("VALORANT", StringComparison.OrdinalIgnoreCase)) { _newest = path; _newestAt = DateTime.UtcNow; }
        };
        ClipsService.GameClosed += game => Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(t => Prepare());
        _sweep = new System.Threading.Timer(_ => _ = Sweep(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10));
    }

    /// <summary>The clip to have ready: the newest one saved in the last 3 hours that isn't shared yet.</summary>
    internal static bool Wanted(string clip, DateTime savedUtc, DateTime nowUtc, IReadOnlyDictionary<string, SharedLink> links) =>
        clip != null && nowUtc - savedUtc < KeepUnshared && !(links.TryGetValue(Path.GetFileName(clip), out var l) && !l.Expired);

    static async Task Prepare()
    {
        var clip = _newest;
        if (S is not { InstantLinks: true } || !File.Exists(clip) || !Wanted(clip, _newestAt, DateTime.UtcNow, S.Links)) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        string file = null;
        try
        {
            var h264 = Encoders.Pick(await Encoders.Available(), "h264");
            if (h264 == null) return;
            var seconds = await ClipLibrary.Duration(clip);
            file = await ClipLibrary.ForLink(clip, 0, 0, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, null, null, default, background: true);
            var (w, h) = await ClipLibrary.VideoSize(file);
            var key = Path.GetFileNameWithoutExtension(clip);
            // Your name for the clip first (it can be named while the link is being made), then the play, then the game.
            var title = S.Names.TryGetValue(key, out var named) && named is { Length: > 0 } ? named
                : S.Titles.TryGetValue(key, out var t) ? t : ClipFile.GameOf(key);
            var link = await ClipLinks.Share(file, ClipLibrary.ThumbFor(clip), title, ClipFile.GameOf(Path.GetFileNameWithoutExtension(clip)), w, h, seconds, author: S.LinkAuthor, source: clip);
            link.Unshared = true;
            link.MadeUtc = DateTime.UtcNow;
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                S.Links[Path.GetFileName(clip)] = link;
                TweakEngine.Save();
                TrayIcon.Notify(Loc.T("Your clip's link is ready"), Loc.T("Click to copy it, or use Share link in Clips."), () =>
                {
                    link.Unshared = false;
                    TweakEngine.Save();
                    try { System.Windows.Clipboard.SetText(link.Url); } catch { }
                });
            });
            TweakEngine.AddLog("clips", "Link ready for " + Path.GetFileName(clip));
        }
        catch (Exception ex) { TweakEngine.AddLog("clips", "Couldn't have the link ready: " + ex.Message); }
        finally { ClipLibrary.DropLinkFile(file); Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Links made ahead that nobody copied in time.</summary>
    internal static List<string> Stale(IReadOnlyDictionary<string, SharedLink> links, DateTime nowUtc) =>
        links.Where(kv => kv.Value.Unshared && nowUtc - kv.Value.MadeUtc > KeepUnshared).Select(kv => kv.Key).ToList();

    static async Task Sweep()
    {
        List<(string Key, SharedLink Link)> stale = null;
        System.Windows.Application.Current?.Dispatcher.Invoke(() => stale = Stale(S.Links, DateTime.UtcNow).Select(k => (k, S.Links[k])).ToList());
        if (stale == null) return;
        foreach (var (key, link) in stale)
        {
            try { await ClipLinks.Delete(link); }
            catch { if (!link.Expired && DateTime.UtcNow - link.MadeUtc < TimeSpan.FromDays(1)) continue; }   // offline: try again later
            System.Windows.Application.Current?.Dispatcher.Invoke(() => { if (S.Links.TryGetValue(key, out var l) && l.Unshared) { S.Links.Remove(key); TweakEngine.Save(); } });
        }
    }
}
