using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Pulse.Ui;

/// <summary>
/// The window's glass: Windows 11's own Mica (or Mica Alt) material, drawn by Windows from your wallpaper once, so it
/// costs Vanta nothing per frame. Falls back to the solid dark background on Windows 10, when "Solid" is chosen, or on
/// graphics that can't do it well.
/// </summary>
public static class Backdrop
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_NONE = 1, DWMSBT_MAINWINDOW = 2, DWMSBT_TABBEDWINDOW = 4;

    /// <summary>Mica needs Windows 11 22H2 (build 22621) or newer.</summary>
    public static bool Supported => Environment.OSVersion.Version.Build >= 22621 && (RenderCapability.Tier >> 16) >= 2;

    /// <summary>"mica", "micaalt" or "solid". Returns true when glass is on.</summary>
    public static bool Apply(Window w, string mode)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return false;
        int dark = 1;
        try { DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4); } catch { }
        bool glass = Supported && mode is "mica" or "micaalt";
        var old = WindowChrome.GetWindowChrome(w);
        var chrome = new WindowChrome
        {
            CaptionHeight = old?.CaptionHeight ?? 64, ResizeBorderThickness = old?.ResizeBorderThickness ?? new Thickness(6),
            CornerRadius = old?.CornerRadius ?? new CornerRadius(0), UseAeroCaptionButtons = false,
            GlassFrameThickness = glass ? new Thickness(-1) : new Thickness(0),
        };
        WindowChrome.SetWindowChrome(w, chrome);
        try
        {
            if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
                target.BackgroundColor = glass ? Colors.Transparent : ((SolidColorBrush)Application.Current.Resources["BgBrush"]).Color;
            int type = !glass ? DWMSBT_NONE : mode == "micaalt" ? DWMSBT_TABBEDWINDOW : DWMSBT_MAINWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, 4);
        }
        catch { glass = false; }
        w.Background = glass ? Brushes.Transparent : (Brush)Application.Current.Resources["BgBrush"];
        return glass;
    }
}
