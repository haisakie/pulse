using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Pulse.Core;

/// <summary>
/// Puts Pulse in the Start menu, so Windows Search lists it as "Pulse · App" (with its icon) like installed apps,
/// instead of as a loose Pulse.exe. Pulse has no installer, so it does this itself: one shortcut in the user's own
/// Start menu folder, kept pointing at wherever Pulse.exe is now. Nothing else is touched, and turning it off removes
/// only that shortcut.
/// </summary>
public static class StartMenu
{
    public const string ShortcutName = "Vanta.lnk";
    /// <summary>The name before the rename to Vanta: moved to the new name (so Windows Search says Vanta), never left twice.</summary>
    const string OldShortcutName = "Pulse.lnk";

    public static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName);

    /// <summary>The desktop shortcut (offered in the first-run setup).</summary>
    public static string DesktopPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutName);

    /// <summary>Creates the Start menu shortcut, or fixes it if Pulse.exe moved. Skips copies running from a temporary folder.</summary>
    public static bool Ensure() => Ensure(ShortcutPath);

    /// <summary>Creates the desktop shortcut, or fixes it if Pulse.exe moved.</summary>
    public static bool EnsureDesktop() => Ensure(DesktopPath);

    public static bool DesktopExists => File.Exists(DesktopPath) || File.Exists(Path.Combine(Path.GetDirectoryName(DesktopPath)!, OldShortcutName));

    static bool Ensure(string path)
    {
        // The shortcut from before the rename: if it's ours (it opens a Pulse.exe), it's replaced by the Vanta one.
        try
        {
            var old = Path.Combine(Path.GetDirectoryName(path)!, OldShortcutName);
            var t = Target(old);
            if (t != null && IsOurs(t)) File.Delete(old);
        }
        catch { }
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            if (exe.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(Target(path), exe, StringComparison.OrdinalIgnoreCase)) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetIconLocation(exe, 0);
            link.SetDescription("Vanta");
            ((IPersistFile)link).Save(path, true);
            Marshal.FinalReleaseComObject(link);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Removes Pulse's own shortcut (only if it really is Pulse's: named Pulse.lnk and pointing at a Pulse.exe).</summary>
    public static void Remove()
    {
        try
        {
            foreach (var lnk in new[] { ShortcutPath, Path.Combine(Path.GetDirectoryName(ShortcutPath)!, OldShortcutName) })
            {
                var t = Target(lnk);
                if (t != null && IsOurs(t)) File.Delete(lnk);
            }
        }
        catch { }
    }

    public static bool Exists => File.Exists(ShortcutPath);

    static bool IsOurs(string target) => Path.GetFileName(target) is var n && (n.Equals("Pulse.exe", StringComparison.OrdinalIgnoreCase) || n.Equals("Vanta.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>The program a shortcut opens, or null.</summary>
    static string Target(string lnk)
    {
        if (!File.Exists(lnk)) return null;
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new char[1024];
            link.GetPath(sb, sb.Length, IntPtr.Zero, 0);
            Marshal.FinalReleaseComObject(link);
            var s = new string(sb).TrimEnd('\0');
            return s.Length > 0 ? s : null;
        }
        catch { return null; }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
