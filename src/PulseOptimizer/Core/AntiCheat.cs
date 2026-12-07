using Microsoft.Win32;

namespace Pulse.Core;

/// <summary>
/// Which kernel anti-cheats are installed, so Vanta never offers a change that would stop them starting.
/// Riot Vanguard (VALORANT, League of Legends) can refuse to start without Memory Integrity ("VAN: RESTRICTION 5"), and
/// FACEIT requires VBS for IOMMU checks. Both are found by their Windows services; nothing is read from the games.
/// </summary>
public static class AntiCheat
{
    static bool Service(string name) => Reg.Get(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "ImagePath") != null;

    public static bool Vanguard => Service("vgc") || Service("vgk");
    public static bool Faceit => Service("FACEIT") || Service("FACEITService");

    /// <summary>The installed anti-cheat that can require Memory Integrity, in words, or null.</summary>
    public static string NeedsMemoryIntegrity => Vanguard ? "Riot Vanguard (VALORANT, League of Legends)" : Faceit ? "FACEIT's anti-cheat" : null;
}

/// <summary>Reads the boot settings Vanta cares about.</summary>
public static class Bcd
{
    static (DateTime At, bool Value) _hpet;

    /// <summary>True when another tool forced Windows onto the HPET timer (bcdedit useplatformclock yes).</summary>
    public static bool ForcedHpet()
    {
        if (DateTime.UtcNow - _hpet.At < TimeSpan.FromSeconds(5)) return _hpet.Value;
        bool v = false;
        try
        {
            var r = Shell.Cmd($"\"{Path.Combine(Environment.SystemDirectory, "bcdedit.exe")}\" /enum {{current}}", 20_000);
            v = r.Ok && HasForcedHpet(r.Output);
        }
        catch { }
        _hpet = (DateTime.UtcNow, v);
        return v;
    }

    internal static bool HasForcedHpet(string enumOutput) =>
        (enumOutput ?? "").Split('\n').Select(l => l.Trim().Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries))
            .Any(p => p.Length == 2 && p[0].Equals("useplatformclock", StringComparison.OrdinalIgnoreCase) && p[1].Trim().Equals("Yes", StringComparison.OrdinalIgnoreCase));
}
