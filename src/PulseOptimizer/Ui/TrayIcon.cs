using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Pulse.Ui;

/// <summary>
/// Pulse's icon by the clock, shown only while Clips keeps running with the window closed. Click to open Pulse;
/// right-click for Save clip / Open Pulse / Quit. Built on Windows' own Shell_NotifyIcon (no extra libraries).
/// </summary>
public static class TrayIcon
{
    const int WM_APP_TRAY = 0x8000 + 77;
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIIF_USER = 4, NIN_BALLOONUSERCLICK = 0x0405;
    const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    /// <summary>Explorer sends this when the taskbar comes back (Explorer restarted or crashed): icons must be added again.</summary>
    static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int msg, int action, IntPtr changeInfo);
    const int MSGFLT_ALLOW = 1;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, int count);

    static HwndSource _window;
    static IntPtr _icon;
    static bool _shown;

    public static event Action OpenRequested, QuitRequested;

    public static void Show()
    {
        if (_shown) return;
        _window ??= Create();
        if (_icon == IntPtr.Zero)
        {
            var small = new IntPtr[1];
            ExtractIconEx(Environment.ProcessPath!, 0, null, small, 1);
            _icon = small[0];
        }
        var d = Data();
        d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        _shown = Shell_NotifyIcon(NIM_ADD, ref d);
    }

    /// <summary>
    /// A Windows notification from Pulse's tray icon. When the icon isn't showing (Pulse's window is open and Clips is
    /// off), it appears just for the notification. Clicking it opens Pulse.
    /// </summary>
    /// <summary>What clicking the current notification does (opens Pulse when null).</summary>
    static Action _click;

    /// <summary>A notification that does <paramref name="onClick"/> when clicked, instead of opening Pulse.</summary>
    public static void Notify(string title, string text, Action onClick)
    {
        Notify(title, text);
        _click = onClick;
    }

    public static void Notify(string title, string text)
    {
        _click = null;
        bool wasShown = _shown;
        Show();
        if (!_shown) return;
        var d = Data();
        d.uFlags = NIF_INFO;
        d.szInfoTitle = title.Length > 63 ? title[..63] : title;
        d.szInfo = text.Length > 255 ? text[..255] : text;
        d.dwInfoFlags = NIIF_USER;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
        if (!wasShown) _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (!_keepShown) Hide(); }));
    }

    /// <summary>True while something else (Clips, start in tray) wants the icon, so a notification doesn't remove it.</summary>
    static bool _keepShown => System.Windows.Application.Current?.MainWindow is { IsVisible: false };

    public static void Hide()
    {
        if (!_shown) return;
        var d = Data();
        Shell_NotifyIcon(NIM_DELETE, ref d);
        _shown = false;
    }

    static NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = Loc.T("Vanta: Clips is on"),
        szInfo = "", szInfoTitle = "",
    };

    static HwndSource Create()
    {
        var w = new HwndSource(new HwndSourceParameters("Vanta tray") { WindowStyle = 0, Width = 0, Height = 0 });
        // Pulse runs as admin and Explorer doesn't: Windows drops Explorer's messages to an admin window unless they're
        // allowed, which left the icon dead after Explorer restarted (and on some PCs, clicks on it did nothing).
        try
        {
            if (TaskbarCreated != 0) ChangeWindowMessageFilterEx(w.Handle, TaskbarCreated, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(w.Handle, WM_APP_TRAY, MSGFLT_ALLOW, IntPtr.Zero);
        }
        catch { }
        w.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == TaskbarCreated && TaskbarCreated != 0)
            {
                // The icon vanished with the old taskbar: put it back, or Pulse would keep running with no way to reach it.
                if (_shown) { _shown = false; Show(); }
                return IntPtr.Zero;
            }
            if (msg == WM_APP_TRAY)
            {
                int ev = lp.ToInt32() & 0xFFFF;
                if (ev == NIN_BALLOONUSERCLICK && _click is { } click) { _click = null; try { click(); } catch { } }
                else if (ev == WM_LBUTTONUP || ev == NIN_BALLOONUSERCLICK) OpenRequested?.Invoke();
                else if (ev == WM_RBUTTONUP) Menu(hwnd);
                handled = true;
            }
            return IntPtr.Zero;
        });
        return w;
    }

    static void Menu(IntPtr hwnd)
    {
        SetForegroundWindow(hwnd); // so the menu closes when you click elsewhere
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string text, Action a)
        {
            var mi = new MenuItem { Header = Loc.T(text) };
            mi.Click += (_, _) => a();
            return mi;
        }
        menu.Items.Add(Item("Save clip", () => _ = ClipsService.SaveClip()));
        menu.Items.Add(Item("Open Vanta", () => OpenRequested?.Invoke()));
        var startup = new MenuItem { Header = Loc.T("Start with Windows"), IsCheckable = true, IsChecked = AppStartup.IsOn };
        startup.Click += (_, _) => AppStartup.Set(startup.IsChecked);
        menu.Items.Add(startup);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quit Vanta", () => QuitRequested?.Invoke()));
        menu.IsOpen = true;
    }
}
