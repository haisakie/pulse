using Pulse.Core.Clips;
using Pulse.Ui;
using Xunit;

namespace PulseOptimizer.Tests;

public class PadViewerTests
{
    [Fact]
    public void Only_opens_gamepadviewer_links()
    {
        Assert.True(PadViewer.Valid("https://gamepadviewer.com/?p=1&s=2"));
        Assert.True(PadViewer.Valid(" https://www.gamepadviewer.com/?p=1 "));
        Assert.True(PadViewer.Valid("https://overlay.gamepadviewer.com/?p=1&s=0"));
        Assert.False(PadViewer.Valid("https://evilgamepadviewer.com/"));
        Assert.False(PadViewer.Valid("http://gamepadviewer.com/?p=1"));
        Assert.False(PadViewer.Valid("https://gamepadviewer.com.evil.example/"));
        Assert.False(PadViewer.Valid("https://example.com/?u=gamepadviewer.com"));
        Assert.False(PadViewer.Valid(""));
        Assert.False(PadViewer.Valid(null));
    }

    [Fact]
    public void Plays_back_buttons_in_the_standard_order()
    {
        var f = new InputFrame { Pad = (int)(PadButton.South | PadButton.Up | PadButton.Home), Sticks = new[] { 100, 50, 0, -100 }, Triggers = new[] { 40, 0 } };
        var call = PadViewer.Call(f);
        Assert.Equal("__pulseAll([1,0,0,0,0,0,0.4,0,0,0,0,0,1,0,0,0,1,0],[1,-0.5,0,1])", call);
        Assert.Contains("__pulseAll([0,0,0", PadViewer.Call(null));
    }

    [Fact]
    public void Cuts_out_the_pink_background()
    {
        Assert.True(PadViewer.IsKey(255, 0, 255));
        Assert.True(PadViewer.IsKey(230, 60, 235));
        Assert.False(PadViewer.IsKey(255, 255, 255));
        Assert.False(PadViewer.IsKey(40, 40, 230));   // red
        Assert.False(PadViewer.IsKey(230, 40, 40));   // blue
        Assert.False(PadViewer.IsKey(200, 140, 230)); // PlayStation square pink
        Assert.True(PadViewer.IsKey(150, 50, 160));   // pink blended into a dark edge
        var px = new byte[4 * 4 * 4];
        px[(1 * 4 + 2) * 4 + 3] = 255;
        px[(2 * 4 + 1) * 4 + 3] = 255;
        var b = PadViewer.Bounds(px, 4, 4);
        Assert.Equal(new System.Windows.Int32Rect(1, 1, 2, 2), b);
        Assert.Equal(new System.Windows.Int32Rect(0, 1, 3, 3), PadViewer.Union(b, new System.Windows.Int32Rect(0, 2, 1, 2)));
    }
}
