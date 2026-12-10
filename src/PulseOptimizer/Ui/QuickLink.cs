using System.IO;
using Pulse.Core;
using Pulse.Core.Clips;

namespace Pulse.Ui;

/// <summary>
/// Copy link without leaving the game: the "Copy link" on the clip-saved popup, or its hotkey (Alt+F11), puts a link
/// to the newest clip on the clipboard. Like Medal, the link is copied the moment the server hands it out, while the
/// clip still uploads: pasted into Discord, it turns into the player as soon as the upload is done. A link already made
/// for that clip ("Have links ready", or shared before) is copied straight away.
/// </summary>
public static class QuickLink
{
    static ClipSettings S => TweakEngine.State.Clips;
    static string _busyFor;

    /// <summary>The newest clip saved this session (what the hotkey copies).</summary>
    public static string Newest { get; set; }

    /// <summary>The link already made for this whole clip, if it's still up.</summary>
    internal static SharedLink Existing(IReadOnlyDictionary<string, SharedLink> links, string clip) =>
        clip != null && links.TryGetValue(Path.GetFileName(clip), out var l) && !l.Expired && l.From <= 0.01 && l.To <= 0.01 && l.Url.Length > 0 ? l : null;

    public static Task CopyNewest() => Copy(Newest);

    public static async Task Copy(string clip)
    {
        var app = System.Windows.Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess()) { await app.Dispatcher.InvokeAsync(() => Copy(clip)).Task.Unwrap(); return; }
        ClipToast.Corner = S.PopupCorner;
        if (clip == null || !File.Exists(clip)) { ClipToast.Show(Loc.T("No clip yet"), Loc.T("Clip something first, then press it again."), ClipToast.Kind.Problem); return; }

        var have = Existing(S.Links, clip);
        if (have != null)
        {
            Clipboard(have.Url);
            if (have.Unshared) { have.Unshared = false; TweakEngine.Save(); }
            ClipToast.Show(Loc.T("Link copied"), Loc.T("Paste it anywhere: it plays right in Discord."), ClipToast.Kind.Ok);
            return;
        }
        if (_busyFor == clip) { ClipToast.Show(Loc.T("Getting your link…"), Loc.T("It's copied as soon as it's ready."), ClipToast.Kind.Saving); return; }
        _busyFor = clip;
        ClipToast.Show(Loc.T("Getting your link…"), Loc.T("Keep playing: it's copied in a second."), ClipToast.Kind.Saving);

        string file = null;
        var name = Path.GetFileName(clip);
        var key = Path.GetFileNameWithoutExtension(clip);
        var title = S.Names.TryGetValue(key, out var named) && named is { Length: > 0 } ? named
            : S.Titles.TryGetValue(key, out var t) ? t : ClipFile.GameOf(key);
        var game = ClipFile.GameOf(key);
        var author = S.LinkAuthor;
        try
        {
            var link = await Task.Run(async () =>
            {
                var h264 = Encoders.Pick(await Encoders.Available(), "h264") ?? throw new InvalidOperationException(Loc.T("No video encoder found."));
                var seconds = await ClipLibrary.Duration(clip);
                file = await ClipLibrary.ForLink(clip, 0, 0, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, null, null, default, background: true);
                var (w, h) = await ClipLibrary.VideoSize(file);
                return await ClipLinks.Share(file, ClipLibrary.ThumbFor(clip), title, game, w, h, seconds, null, default, url => app.Dispatcher.BeginInvoke(() =>
                {
                    Clipboard(url);
                    ClipToast.Show(Loc.T("Link copied"), Loc.T("It plays as soon as the upload finishes."), ClipToast.Kind.Ok);
                }), author, clip);
            });
            link.MadeUtc = DateTime.UtcNow;
            S.Links[name] = link;
            TweakEngine.Save();
            TweakEngine.AddLog("clips", "Copied a link from the popup for " + name);
        }
        catch (Exception ex)
        {
            ClipToast.Show(Loc.T("Couldn't make the link"), ex.Message, ClipToast.Kind.Problem);
            TweakEngine.AddLog("clips", "Quick link failed: " + ex.Message);
        }
        finally
        {
            ClipLibrary.DropLinkFile(file);
            if (_busyFor == clip) _busyFor = null;
        }
    }

    /// <summary>
    /// A link for a whole clip, for the phone companion: the one made before if it's still up, else the clip is
    /// uploaded now (the same copy as "Copy link") and its link returned once the server has handed it out.
    /// </summary>
    public static async Task<string> LinkFor(string clip)
    {
        if (clip == null || !File.Exists(clip)) throw new InvalidOperationException(Loc.T("That clip isn't there anymore."));
        var name = Path.GetFileName(clip);
        var key = Path.GetFileNameWithoutExtension(clip);
        // The settings are read on the window's thread (the phone's request comes in on another).
        (SharedLink Have, string Title, string Author) Read() => (Existing(S.Links, clip),
            S.Names.TryGetValue(key, out var named) && named is { Length: > 0 } ? named : S.Titles.TryGetValue(key, out var t) ? t : ClipFile.GameOf(key),
            S.LinkAuthor);
        var d = System.Windows.Application.Current?.Dispatcher;
        var (have, title, author) = d != null && !d.CheckAccess() ? d.Invoke(() => Read()) : Read();
        if (have != null) return have.Url;
        string file = null;
        var game = ClipFile.GameOf(key);
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var upload = Task.Run(async () =>
            {
                var h264 = Encoders.Pick(await Encoders.Available(), "h264") ?? throw new InvalidOperationException(Loc.T("No video encoder found."));
                var seconds = await ClipLibrary.Duration(clip);
                file = await ClipLibrary.ForLink(clip, 0, 0, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, null, null, default, background: true);
                var (w, h) = await ClipLibrary.VideoSize(file);
                return await ClipLinks.Share(file, ClipLibrary.ThumbFor(clip), title, game, w, h, seconds, null, default, url => ready.TrySetResult(url), author, clip);
            });
            // The link is handed out before the upload finishes (it plays once it's done): answer the phone right away.
            var first = await Task.WhenAny(ready.Task, upload);
            if (first == upload)
            {
                var link = await upload;
                ready.TrySetResult(link.Url);
            }
            _ = upload.ContinueWith(done =>
            {
                try
                {
                    if (done.Status != TaskStatus.RanToCompletion) return;
                    var link = done.Result;
                    link.MadeUtc = DateTime.UtcNow;
                    System.Windows.Application.Current?.Dispatcher.Invoke(() => { S.Links[name] = link; TweakEngine.Save(); });
                    TweakEngine.AddLog("clips", "Made a link from the phone for " + name);
                }
                finally { ClipLibrary.DropLinkFile(file); }
            }, TaskScheduler.Default);
            return await ready.Task;
        }
        catch
        {
            ClipLibrary.DropLinkFile(file);
            throw;
        }
    }

    static void Clipboard(string text)
    {
        // The clipboard can be held for a moment by another app (a clipboard manager, Discord): try a few times.
        for (int i = 0; i < 5; i++)
        {
            try { System.Windows.Clipboard.SetText(text); return; }
            catch { Thread.Sleep(60); }
        }
    }
}
