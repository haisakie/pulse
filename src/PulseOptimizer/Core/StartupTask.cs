using System.Security;
using System.Security.Principal;
using System.Text;

namespace Pulse.Core;

/// <summary>
/// Pulse's two Task Scheduler entries (start at sign-in, and open without the admin prompt), written out in full.
/// Made with schtasks' short form they got Windows' defaults, which broke them quietly: "start only on AC power"
/// (a laptop on battery never started Pulse), "stop after 3 days" (Windows ended Pulse, and any recording, after
/// 72 hours) and below-normal priority (everything Pulse did ran slower). Here every setting is spelled out.
/// </summary>
public static class StartupTask
{
    static string Schtasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    /// <summary>The signed-in Windows account ("PC\name"), which the task runs as.</summary>
    static string User
    {
        get
        {
            try { return WindowsIdentity.GetCurrent().Name; }
            catch { return Environment.UserDomainName + "\\" + Environment.UserName; }
        }
    }

    /// <summary>The task, as Task Scheduler XML. A sign-in trigger only when <paramref name="atSignIn"/>.</summary>
    public static string Xml(string exe, string args, bool atSignIn, int delaySeconds = 10, string user = null)
    {
        user ??= User;
        string E(string s) => SecurityElement.Escape(s ?? "");
        var trigger = atSignIn
            ? $@"
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{E(user)}</UserId>
      <Delay>PT{Math.Max(0, delaySeconds)}S</Delay>
    </LogonTrigger>
  </Triggers>"
            : "";
        return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>Pulse</Author>
    <Description>{E(atSignIn ? "Starts Vanta in the tray when you sign in (turn it off in Vanta: Settings)." : "Lets Vanta open without the admin prompt (turn it off in Vanta: Undo & restore).")}</Description>
  </RegistrationInfo>{trigger}
  <Principals>
    <Principal id=""Author"">
      <UserId>{E(user)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{E(exe)}</Command>{(string.IsNullOrEmpty(args) ? "" : $@"
      <Arguments>{E(args)}</Arguments>")}
      <WorkingDirectory>{E(Path.GetDirectoryName(exe))}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";
    }

    /// <summary>Creates (or replaces) a task from <see cref="Xml"/>. False when Windows refused.</summary>
    public static bool Register(string name, string xml)
    {
        var file = Path.Combine(Path.GetTempPath(), $"pulse-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            var r = Shell.Run(Schtasks, $"/Create /F /TN \"{name}\" /XML \"{file}\"", 30_000);
            if (r.Code != 0) TweakEngine.AddLog("app", $"Task Scheduler refused \"{name}\": {(r.Output + " " + r.Error).Trim()}");
            return r.Code == 0;
        }
        catch (Exception ex) { TweakEngine.AddLog("app", $"Couldn't create \"{name}\": {ex.Message}"); return false; }
        finally { try { File.Delete(file); } catch { } }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>The name of the backup entry in Windows' own startup list (Settings → Apps → Startup).</summary>
    public const string RunName = "Vanta";

    /// <summary>
    /// A second way to start at sign-in, in Windows' own startup list. On some PCs the Task Scheduler entry never fires
    /// (group policy, a cleaner app removing it, Task Scheduler's service delayed), and "start with Windows" quietly did
    /// nothing. This entry starts a normal copy, which only asks the task to start the admin copy (never an admin prompt
    /// at sign-in) and exits; if the task already started it, the copy sees it running and exits.
    /// </summary>
    public static void SetRunEntry(bool on, string exe)
    {
        try
        {
            if (on && !string.IsNullOrEmpty(exe)) Reg.Set(Microsoft.Win32.RegistryHive.CurrentUser, RunKey, RunName, RunCommand(exe), Microsoft.Win32.RegistryValueKind.String);
            else Reg.Delete(Microsoft.Win32.RegistryHive.CurrentUser, RunKey, RunName);
        }
        catch (Exception ex) { TweakEngine.AddLog("app", "Couldn't update Windows' startup list: " + ex.Message); }
    }

    internal static string RunCommand(string exe) => $"\"{exe}\" --tray --from-startup-list";

    public static bool RunEntryOk(string exe) =>
        string.Equals(Reg.Get(Microsoft.Win32.RegistryHive.CurrentUser, RunKey, RunName) as string, RunCommand(exe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts the sign-in task now (works without admin rights: Windows lets you run your own tasks).</summary>
    public static bool RunNow(string name)
    {
        try { return Shell.Run(Schtasks, $"/Run /TN \"{name}\"", 15_000).Code == 0; }
        catch { return false; }
    }

    public static void Delete(string name) => Shell.Run(Schtasks, $"/Delete /F /TN \"{name}\"", 30_000);

    /// <summary>The task's XML as Windows has it, or null when there's no such task.</summary>
    public static string Query(string name)
    {
        var r = Shell.Run(Schtasks, $"/Query /TN \"{name}\" /XML", 15_000);
        return r.Code == 0 ? r.Output : null;
    }

    /// <summary>
    /// Is the task there, pointing at this Pulse, and free of the old defaults (battery, 3-day limit, low priority)?
    /// A task made by an older Pulse, or left pointing at a copy that moved, isn't.
    /// </summary>
    public static bool IsHealthy(string name, string exe)
    {
        var xml = Query(name);
        return xml != null
            && xml.Contains(exe, StringComparison.OrdinalIgnoreCase)
            && xml.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>")
            && xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>")
            && !xml.Contains("<Priority>7</Priority>");
    }
}
