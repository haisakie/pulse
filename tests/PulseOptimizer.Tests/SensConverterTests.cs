using Pulse.Core.Mouse;
using Xunit;

namespace PulseOptimizer.Tests;

public class SensConverterTests
{
    static SensConverter.Game G(string id) => SensConverter.Find(id)!;

    [Fact]
    public void Matches_well_known_conversions()
    {
        Assert.Equal(1.2727, SensConverter.Convert(G("valorant"), 0.4, 800, G("cs2"), 800), 4);      // VALORANT × 3.18 = CS2
        Assert.Equal(6.6667, SensConverter.Convert(G("cs2"), 2, 800, G("overwatch"), 800), 4);       // CS2 × 3.33 = Overwatch 2
        Assert.Equal(1.6, SensConverter.Convert(G("valorant"), 0.4, 800, G("rivals"), 800), 6);      // VALORANT × 4 = Marvel Rivals
        Assert.Equal(2, SensConverter.Convert(G("cs2"), 2, 800, G("apex"), 800), 6);                 // same engine scale
        Assert.Equal(22, SensConverter.Convert(G("cs2"), 1, 800, G("finals"), 800), 6);              // The Finals = CS2 × 22
        Assert.Equal(6.6667, SensConverter.Convert(G("overwatch"), 6.6667, 800, G("cod"), 800), 4);   // same scale
    }

    [Fact]
    public void A_dpi_change_keeps_the_same_turn()
    {
        Assert.Equal(1, SensConverter.Convert(G("cs2"), 2, 400, G("cs2"), 800), 6);
        var v = G("valorant");
        Assert.Equal(SensConverter.Cm360(v, 0.4, 800), SensConverter.Cm360(G("cs2"), SensConverter.Convert(v, 0.4, 800, G("cs2"), 1600), 1600), 6);
    }

    [Fact]
    public void Cm_per_360()
    {
        Assert.Equal(40.82, SensConverter.Cm360(G("valorant"), 0.4, 800), 2);
        Assert.Equal(51.95, SensConverter.Cm360(G("cs2"), 1, 800), 2);
        Assert.True(double.IsNaN(SensConverter.Cm360(G("cs2"), 0, 800)));
        Assert.True(double.IsNaN(SensConverter.Convert(G("cs2"), 1, 0, G("valorant"), 800)));
    }

    [Fact]
    public void Rounds_like_each_game_takes_it()
    {
        Assert.Equal(1.27, SensConverter.Round(G("cs2"), 1.2727));
        Assert.Equal(0.364, SensConverter.Round(G("valorant"), 0.36363));
        Assert.Equal(13, SensConverter.Round(G("r6"), 12.6));
        Assert.All(SensConverter.Games, g => Assert.True(g.Yaw > 0));
        Assert.Equal(SensConverter.Games.Count, SensConverter.Games.Select(g => g.Id).Distinct().Count());
    }
}

public class MouseProfileTests
{
    [Fact]
    public void Old_settings_move_into_named_profiles()
    {
        var s = new MouseSettings
        {
            Device = "36A7:A887",
            Desktop = new MouseProfile { Dpi = 1600, PollingHz = 1000 },
            Games = new() { new MouseProfile { Game = "VALORANT", Dpi = 800, PollingHz = 4000 } },
            Remaps = new() { ["back"] = "key:81" },
        }.Normalize();
        Assert.Null(s.Desktop); Assert.Null(s.Games); Assert.Null(s.Remaps);
        Assert.Equal(2, s.Profiles.Count);
        Assert.Equal("Default", s.Default.Name);
        Assert.Equal("key:81", s.Default.Remaps["back"]);               // the binds weren't lost
        Assert.Equal(800, s.For("valorant").Dpi);                       // ignores case
        Assert.Equal("VALORANT", s.For("VALORANT").Name);
        Assert.Equal(1600, s.For("Counter-Strike 2").Dpi);              // no profile: the default one
        Assert.Equal(1600, s.For(null).Dpi);
        Assert.True(MouseSettings.WantsGames(s));
        s.Normalize();                                                  // twice is harmless
        Assert.Equal(2, s.Profiles.Count);
    }

    [Fact]
    public void A_fresh_setup_has_one_default_profile_and_never_loses_its_last()
    {
        var s = new MouseSettings().Normalize();
        Assert.Single(s.Profiles);
        Assert.Same(s.Default, s.Active);
        Assert.False(MouseSettings.WantsGames(s));
        Assert.False(s.Remove(s.Default.Id));

        var b = new MouseProfile { Name = s.FreeName("Default") };
        Assert.Equal("Default 2", b.Name);
        s.Profiles.Add(b);
        s.ActiveProfile = b.Id;
        Assert.Same(s.Default, s.Next(1));                              // wraps round
        Assert.Same(s.Default, s.Next(-1));
        Assert.Same(b, s.Next(2));
        Assert.True(s.Remove(b.Id));
        Assert.Same(s.Default, s.Active);
    }

    [Fact]
    public void Auto_switch_off_keeps_the_default()
    {
        var s = new MouseSettings().Normalize();
        var game = new MouseProfile { Name = "Aim", Games = { "VALORANT" }, Dpi = 400 };
        s.Profiles.Add(game);
        Assert.Same(game, s.For("VALORANT"));
        s.AutoSwitch = false;
        Assert.Same(s.Default, s.For("VALORANT"));
        Assert.False(MouseSettings.WantsGames(s));
    }

    [Fact]
    public void Duplicates_are_independent()
    {
        var a = new MouseProfile { Name = "A", DpiStages = { 400, 800 }, Remaps = { ["back"] = "off" }, Games = { "X" } };
        var b = a.Copy("B");
        b.DpiStages.Add(1600); b.Remaps["back"] = "double";
        Assert.Equal(2, a.DpiStages.Count);
        Assert.Equal("off", a.Remaps["back"]);
        Assert.Empty(b.Games);                                          // a game belongs to one profile
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal("400 / 800 DPI · 1 button", a.Summary());
    }
}

public class HidKeysTests
{
    [Fact]
    public void Shortcuts_round_trip_through_hid_usages()
    {
        Assert.Equal((0x06, 0x01), HidKeys.FromVks(new[] { 0x11, 0x43 }));          // Ctrl+C
        Assert.Equal((0x2C, 0x00), HidKeys.FromVks(new[] { 0x20 }));                // Space
        Assert.Equal((0x3A, 0x06), HidKeys.FromVks(new[] { 0x10, 0x12, 0x70 }));    // Shift+Alt+F1
        Assert.Equal((0x27, 0x00), HidKeys.FromVks(new[] { 0x30 }));                // 0
        Assert.Null(HidKeys.FromVks(new[] { 0x41, 0x42 }));                         // two plain keys can't be stored
        Assert.Equal(new List<int> { 0x11, 0x43 }, HidKeys.ToVks(0x06, 0x01));
        Assert.Equal(new List<int> { 0x31 }, HidKeys.ToVks(0x1E, 0));
    }
}
