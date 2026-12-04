using Pulse.Core;
using Xunit;
using Xunit.Abstractions;

namespace PulseOptimizer.Tests;

public class StartupTaskTests
{
    readonly ITestOutputHelper _out;
    public StartupTaskTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void The_task_has_none_of_windows_bad_defaults()
    {
        var xml = StartupTask.Xml(@"C:\Games\Pulse\Pulse.exe", "--tray", atSignIn: true, user: @"PC\me");
        Assert.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", xml);   // starts on battery
        Assert.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", xml);
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml);                    // never stopped after 3 days
        Assert.Contains("<Priority>4</Priority>", xml);                                           // normal priority
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);                            // no admin prompt at sign-in
        Assert.Contains("<LogonTrigger>", xml);
        Assert.Contains(@"<UserId>PC\me</UserId>", xml);
        Assert.Contains(@"<Command>C:\Games\Pulse\Pulse.exe</Command>", xml);
        Assert.Contains("<Arguments>--tray</Arguments>", xml);
        Assert.Contains(@"<WorkingDirectory>C:\Games\Pulse</WorkingDirectory>", xml);
        // The no-admin-prompt task starts only when Pulse asks it to.
        Assert.DoesNotContain("<Triggers>", StartupTask.Xml(@"C:\P\Pulse.exe", null, atSignIn: false, user: @"PC\me"));
    }

    [Fact]
    public void The_startup_list_entry_only_asks_the_task_to_start()
    {
        // A normal copy from Windows' startup list: quoted path, and the flag that makes it hand over to the task
        // (never an admin prompt at sign-in, never a loop).
        Assert.Equal("\"C:\\Games\\Vanta\\Pulse.exe\" --tray --from-startup-list", StartupTask.RunCommand(@"C:\Games\Vanta\Pulse.exe"));
    }

    [Fact]
    public void Paths_with_special_characters_stay_valid()
    {
        var xml = StartupTask.Xml(@"C:\Users\Tom & Jerry\Pulse.exe", "--tray", true, 10, @"PC\Tom & Jerry");
        Assert.Contains(@"C:\Users\Tom &amp; Jerry\Pulse.exe", xml);
        System.Xml.Linq.XDocument.Parse(xml.Replace("encoding=\"UTF-16\"", ""));
    }

    /// <summary>
    /// On a real Windows PC (the screenshot workflow sets PULSE_TASK_TEST): Task Scheduler accepts the task, keeps the
    /// settings, and actually runs it.
    /// </summary>
    [Fact]
    public void Windows_accepts_and_runs_the_task()
    {
        if (Environment.GetEnvironmentVariable("PULSE_TASK_TEST") != "1") return;
        const string name = "Pulse test task";
        var marker = Path.Combine(Path.GetTempPath(), "pulse-task-ran.txt");
        File.Delete(marker);
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        try
        {
            Assert.True(StartupTask.Register(name, StartupTask.Xml(cmd, $"/c echo ran> \"{marker}\"", atSignIn: true)), "Task Scheduler refused the task");
            var stored = StartupTask.Query(name);
            _out.WriteLine(stored);
            Assert.NotNull(stored);
            Assert.True(StartupTask.IsHealthy(name, cmd), "the stored task lost a setting");
            Assert.Contains("<LogonTrigger>", stored);
            var run = Shell.Run(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/Run /TN \"{name}\"");
            Assert.Equal(0, run.Code);
            for (int i = 0; i < 40 && !File.Exists(marker); i++) Thread.Sleep(250);
            Assert.True(File.Exists(marker), "the task didn't run");
            // A task made the old way (schtasks' short form) is caught as needing repair.
            Shell.Run(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/Create /F /TN \"{name}\" /TR \"{cmd}\" /SC ONLOGON /RL HIGHEST");
            Assert.False(StartupTask.IsHealthy(name, cmd), "an old-style task should be repaired");
        }
        finally { StartupTask.Delete(name); File.Delete(marker); }
    }
}
