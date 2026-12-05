using Pulse.Core.Clips;
using Pulse.Ui;
using Xunit;

namespace PulseOptimizer.Tests;

public class QuickLinkTests
{
    [Fact]
    public void A_link_already_made_for_the_whole_clip_is_copied_straight_away()
    {
        var links = new Dictionary<string, SharedLink>
        {
            ["VALORANT 2026-12-05 01-00-00.mp4"] = new() { Url = "https://x/c/abc", Expires = DateTime.UtcNow.AddDays(3) },
            ["VALORANT 2026-12-05 01-05-00.mp4"] = new() { Url = "https://x/c/part", From = 4, To = 12, Expires = DateTime.UtcNow.AddDays(3) },
            ["VALORANT 2026-12-05 01-10-00.mp4"] = new() { Url = "https://x/c/old", Expires = DateTime.UtcNow.AddMinutes(-1) },
        };
        Assert.Equal("https://x/c/abc", QuickLink.Existing(links, @"C:\Clips\VALORANT 2026-12-05 01-00-00.mp4")?.Url);
        Assert.Null(QuickLink.Existing(links, @"C:\Clips\VALORANT 2026-12-05 01-05-00.mp4"));   // only a part was shared
        Assert.Null(QuickLink.Existing(links, @"C:\Clips\VALORANT 2026-12-05 01-10-00.mp4"));   // expired
        Assert.Null(QuickLink.Existing(links, null));
    }

    [Fact]
    public void The_copy_link_hotkey_is_on_and_free_by_default()
    {
        var s = new ClipSettings();
        Assert.True(s.LinkHotkey);
        var used = new[] { (s.HotkeyModifiers, s.HotkeyKey), (s.QuickModifiers, s.QuickKey), (s.ScreenshotModifiers, s.ScreenshotKey), (s.SessionModifiers, s.SessionKey), (s.BookmarkModifiers, s.BookmarkKey) };
        Assert.DoesNotContain((s.LinkModifiers, s.LinkKey), used);
    }
}
