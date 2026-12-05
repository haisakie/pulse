namespace Pulse.Core;

/// <summary>
/// Optional: open Pulse with admin rights without Windows' admin prompt every time. Pulse needs admin rights for
/// most of what it does (system tweaks, services, power plans, Roblox and NVIDIA settings), so Windows asks on
/// each launch. With this on, Pulse adds a Task Scheduler entry that starts it "with highest privileges"; a normal
/// launch starts that task instead of asking. Windows only allows creating it from an already-elevated Pulse, and
/// it only ever starts Pulse itself, with no arguments.
/// </summary>
public static class Elevation
{
    const string TaskName = "Pulse Optimizer (no admin prompt)";
    static string Schtasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public static bool Enable()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        return StartupTask.Register(TaskName, StartupTask.Xml(exe, null, atSignIn: false));
    }

    public static void Disable() => Shell.Run(Schtasks, $"/Delete /F /TN \"{TaskName}\"", 30_000);

    /// <summary>Is the task there, pointing at this copy of Pulse?</summary>
    public static bool IsOn()
    {
        var xml = StartupTask.Query(TaskName);
        return xml != null && Environment.ProcessPath is string exe && xml.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>On: make sure the task is free of Windows' 3-day limit and low priority (an older Pulse made it that way).</summary>
    public static void Repair()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !IsOn() || StartupTask.IsHealthy(TaskName, exe)) return;
            Enable();
        }
        catch { }
    }

    /// <summary>Vanta moved itself (see <see cref="Install"/>): a task that started the old copy now starts the new one.</summary>
    public static void Follow(string oldExe, string newExe)
    {
        try
        {
            var xml = StartupTask.Query(TaskName);
            if (xml != null && xml.Contains(oldExe, StringComparison.OrdinalIgnoreCase))
                StartupTask.Register(TaskName, StartupTask.Xml(newExe, null, atSignIn: false));
        }
        catch { }
    }

    /// <summary>From a normal (not elevated) launch: start Pulse through the task. False if it isn't set up.</summary>
    public static bool TryStartElevated()
    {
        try
        {
            if (!IsOn()) return false;
            return Shell.Run(Schtasks, $"/Run /TN \"{TaskName}\"", 15_000).Code == 0;
        }
        catch { return false; }
    }
}
