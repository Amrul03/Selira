using System.Text;

namespace Widget.Services;

/// <summary>Mengenali aplikasi fullscreen (game, video) supaya widget bisa menyingkir.</summary>
internal sealed class FullscreenDetector
{
    // Tampilan milik Windows sendiri yang ukurannya selayar: desktop, Start, pencarian, Alt+Tab.
    private static readonly HashSet<string> ShellClasses =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskSwitcherWnd"
    ];

    private IntPtr _lastForeground;

    public bool IsCovered(MonitorInfo monitor, IntPtr ownWindow)
    {
        // Yang dinilai adalah jendela terakhir yang aktif di layar ini. Dengan begitu, video fullscreen di
        // layar widget tetap terhitung walaupun pengguna sedang bekerja di layar lain.
        var foreground = Native.GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != ownWindow && !IsClickThrough(foreground)
            && MonitorInfo.FromWindow(foreground).Handle == monitor.Handle)
        {
            _lastForeground = foreground;
        }
        return IsFullscreen(_lastForeground, monitor.Bounds);
    }

    /// <summary>Lapisan di atas layar, misalnya milik perekam layar, yang diklik adalah aplikasi di belakangnya.</summary>
    private static bool IsClickThrough(IntPtr window)
    {
        const int both = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT;
        return (Native.GetWindowLong(window, Native.GWL_EXSTYLE) & both) == both;
    }

    private static bool IsFullscreen(IntPtr window, Native.RECT screen)
    {
        if (window == IntPtr.Zero || !Native.IsWindowVisible(window) || Native.IsIconic(window)) return false;

        // Bila taskbar disembunyikan otomatis, jendela maximized biasa juga menutupi seluruh layar.
        // Bedanya, jendela biasa masih punya bingkai sedangkan fullscreen tidak.
        var style = Native.GetWindowLong(window, Native.GWL_STYLE);
        var hasFrame = (style & Native.WS_CAPTION) == Native.WS_CAPTION || (style & Native.WS_THICKFRAME) != 0;
        if (hasFrame && Native.IsZoomed(window)) return false;

        if (!Native.GetWindowRect(window, out var rect)
            || rect.Left > screen.Left || rect.Top > screen.Top
            || rect.Right < screen.Right || rect.Bottom < screen.Bottom)
        {
            return false;
        }

        var name = new StringBuilder(256);
        Native.GetClassName(window, name, name.Capacity);
        return !ShellClasses.Contains(name.ToString());
    }
}
