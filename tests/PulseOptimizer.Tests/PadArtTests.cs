using System.Text.Json;
using System.Text.RegularExpressions;
using Pulse.Core.Pads;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The Controller page's drawings: every button is on each one, and everything they use exists.</summary>
public class PadArtTests
{
    static readonly JsonElement Root = JsonDocument.Parse(Pulse.Pages.PadArt.Json).RootElement;
    static readonly string[] EdgeOnly = { "Fn left", "Fn right", "Left paddle", "Right paddle" };

    [Theory]
    [InlineData("ps5")]
    [InlineData("ps4")]
    [InlineData("xbox")]
    public void Every_button_is_on_the_drawing(string key)
    {
        var l = Root.GetProperty("layouts").EnumerateArray().Single(x => x.GetProperty("key").GetString() == key);
        var spots = l.GetProperty("spots").EnumerateObject().Select(p => p.Name).ToHashSet();
        foreach (var (_, name, _) in PadMapper.Buttons)
        {
            if (EdgeOnly.Contains(name)) continue;                 // a row under the drawing, not on it
            if (name == "Mute" && key != "ps5") continue;          // only the DualSense has one
            Assert.Contains(name, spots);
        }
        Assert.All(spots, s => Assert.Contains(PadMapper.Buttons, b => b.Name == s));
    }

    [Fact]
    public void Every_gradient_used_exists_and_every_colour_reads()
    {
        var text = Pulse.Pages.PadArt.Json;
        var gradients = Root.GetProperty("g").EnumerateObject().Select(p => p.Name).ToHashSet();
        foreach (Match m in Regex.Matches(text, @"""g:(\w+)""")) Assert.Contains(m.Groups[1].Value, gradients);
        foreach (Match m in Regex.Matches(text, @"""(#[0-9a-fA-F]+)""")) Assert.True(m.Groups[1].Value.Length is 7 or 9, m.Groups[1].Value);
    }

    [Fact]
    public void Every_button_has_a_shape_and_a_label_spot()
    {
        foreach (var l in Root.GetProperty("layouts").EnumerateArray())
            foreach (var s in l.GetProperty("spots").EnumerateObject())
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Value.GetProperty("d").GetString()), s.Name);
                Assert.InRange(s.Value.GetProperty("lx").GetDouble(), 0, Root.GetProperty("w").GetDouble());
                Assert.InRange(s.Value.GetProperty("ly").GetDouble(), 0, Root.GetProperty("h").GetDouble());
            }
    }
}
