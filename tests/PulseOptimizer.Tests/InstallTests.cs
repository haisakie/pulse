using Pulse.Core;
using Xunit;

namespace PulseOptimizer.Tests;

public class InstallTests
{
    const string Inst = @"C:\Users\a\AppData\Local\Programs\Vanta";
    const string Temp = @"C:\Users\a\AppData\Local\Temp\";
    static readonly string[] Keep = { @"C:\Program Files", @"C:\Program Files (x86)" };

    [Theory]
    [InlineData(@"C:\Users\a\Downloads\Pulse.exe", true)]
    [InlineData(@"C:\Users\a\Desktop\Pulse.exe", true)]
    [InlineData(@"C:\Users\a\Downloads\Vanta (1)\Pulse.exe", true)]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Vanta\Vanta.exe", false)]      // installed
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Vanta\Pulse.exe", true)]       // installed by v0.7.9: renamed to Vanta.exe
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Vanta\Pulse.update.exe", false)]
    [InlineData(@"C:\Program Files\Vanta\Pulse.exe", false)]                       // put there by hand: fine too
    [InlineData(@"C:\Users\a\AppData\Local\Temp\x\Pulse.exe", false)]
    [InlineData(@"C:\Users\a\Downloads\Pulse.update.exe", false)]                  // an update being swapped in
    [InlineData(@"C:\src\pulse\src\PulseOptimizer\bin\Release\net8.0-windows\Pulse.exe", false)]
    public void Vanta_installs_itself_when_run_from_a_personal_folder(string exe, bool move) =>
        Assert.Equal(move, Install.ShouldMove(exe, Inst, Temp, Keep));

    [Fact]
    public void The_install_folder_is_where_installed_apps_live()
    {
        Assert.EndsWith(Path.Combine("Programs", "Vanta"), Install.Dir);
        Assert.Equal("Vanta.exe", Path.GetFileName(Install.Exe));
    }
}
