using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Pulse.Core.Declutter;

/// <summary>
/// Clean slate's helper for uninstallers that ask questions: "Are you sure you want to remove…?", an uninstall wizard's
/// Next and Finish. While one runs, it finds that uninstaller's own windows (uninstaller programs started after the
/// removal began, or a window titled with the program's name) and presses the button that carries on with removing:
/// Yes, OK, Uninstall, Remove, Next, Continue, Finish, Close. It never presses No or Cancel and never touches other
/// programs' windows. Standard Windows dialogs only; apps that draw their own buttons still need a click.
/// </summary>
public static class UninstallClicker
{
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    const uint BM_CLICK = 0x00F5;
    const int GWL_STYLE = -16;
    const int BS_TYPEMASK = 0x0F, BS_PUSHBUTTON = 0x0, BS_DEFPUSHBUTTON = 0x1;

    /// <summary>Uninstaller programs (Inno Setup, NSIS and its temporary copy, InstallShield, OpenAL and others).</summary>
    internal static bool LooksLikeUninstaller(string processName) =>
        Regex.IsMatch(processName ?? "", @"^(unins\d{3}|uninst(all)?|uninstaller|un_a|au_|oalinst|setup|_iu14d2n|.*uninstall.*|.*uninst.*|isuninst)$", RegexOptions.IgnoreCase);

    /// <summary>Buttons that carry on with the removal, best first. Never No or Cancel.</summary>
    internal static readonly string[] GoButtons = { "Yes", "Yes to all", "Uninstall", "Remove", "OK", "Continue", "Next", "Next >", "Finish", "Close", "Done" };

    /// <summary>The button to press among a dialog's buttons, or -1. A dialog with nothing that carries on is left alone.</summary>
    internal static int Pick(IReadOnlyList<string> captions)
    {
        var clean = captions.Select(c => (c ?? "").Replace("&", "").Trim().TrimEnd('.')).ToList();
        foreach (var want in GoButtons)
        {
            int i = clean.FindIndex(c => c.Equals(want, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
        }
        return -1;
    }

    /// <summary>One pass: presses the carry-on button in each of the uninstaller's open dialogs. Returns how many it pressed.</summary>
    public static int ClickThrough(string appName, DateTime startedAt)
    {
        int pressed = 0;
        var mine = new Dictionary<uint, bool>();
        bool Ours(uint pid, string title)
        {
            if (mine.TryGetValue(pid, out var ok)) return ok;
            ok = false;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                bool recent = p.StartTime >= startedAt.AddSeconds(-2);
                ok = recent && (LooksLikeUninstaller(p.ProcessName)
                                || (!string.IsNullOrWhiteSpace(appName) && appName.Length >= 3 && title.Contains(appName, StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
            mine[pid] = ok;
            return ok;
        }

        var windows = new List<(IntPtr hwnd, uint pid, string title)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == (uint)Environment.ProcessId) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            windows.Add((h, pid, sb.ToString()));
            return true;
        }, IntPtr.Zero);

        foreach (var (hwnd, pid, title) in windows)
        {
            if (!Ours(pid, title)) continue;
            var buttons = new List<(IntPtr h, string text)>();
            EnumChildWindows(hwnd, (c, _) =>
            {
                var cls = new StringBuilder(64);
                GetClassName(c, cls, cls.Capacity);
                if (!cls.ToString().Equals("Button", StringComparison.OrdinalIgnoreCase)) return true;
                int type = GetWindowLong(c, GWL_STYLE) & BS_TYPEMASK;
                if (type is not (BS_PUSHBUTTON or BS_DEFPUSHBUTTON)) return true;   // not checkboxes or radio buttons
                if (!IsWindowVisible(c) || !IsWindowEnabled(c)) return true;
                var t = new StringBuilder(128);
                GetWindowText(c, t, t.Capacity);
                buttons.Add((c, t.ToString()));
                return true;
            }, IntPtr.Zero);
            int pick = Pick(buttons.Select(b => b.text).ToList());
            if (pick < 0) continue;
            SendMessage(buttons[pick].h, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            pressed++;
        }
        return pressed;
    }
}
