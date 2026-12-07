using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class ClipSaveTests
{
    [Theory]
    [InlineData(1440, 1080, 16 / 9.0, true)]     // stretched 4:3 shown 16:9: made into a real 16:9 picture on save
    [InlineData(1920, 1080, 16 / 9.0, false)]    // already 16:9
    [InlineData(1280, 960, 16 / 9.0, true)]
    [InlineData(1920, 1080, 0, false)]           // shape unknown: kept as it is
    [InlineData(0, 0, 16 / 9.0, false)]          // size unknown: kept as it is
    public void Stretched_clips_get_square_pixels_when_saved(int w, int h, double shown, bool square) =>
        Assert.Equal(square, ClipLibrary.NeedsSquaring(w, h, shown));

    [Theory]
    [InlineData("VALORANT", "VALORANT")]
    [InlineData("", "Other")]
    [InlineData("Call of Duty: Warzone", "Call of Duty Warzone")]
    [InlineData("Game.", "Game")]
    public void Game_folders_have_safe_names(string game, string folder) =>
        Assert.Equal(folder, ClipLibrary.GameFolderName(game));

    [Fact]
    public void New_clips_wait_in_Vanta_unless_saving_automatically()
    {
        var s = new ClipSettings { Folder = @"C:\Clips" };
        Assert.Equal(ClipSettings.UnsavedFolder, s.RecordFolder);
        s.SaveAutomatically = true;
        Assert.Equal(@"C:\Clips", s.RecordFolder);
    }
}
