using System.Runtime.InteropServices;
using System.Windows;

namespace Widget;

/// <summary>Satu layar. Batasnya dalam piksel fisik; Scale 1.25 berarti skala tampilan 125%.</summary>
internal sealed record MonitorInfo(IntPtr Handle, string Name, Native.RECT Bounds, Native.RECT WorkArea, double Scale)
{
    private const uint Primary = 1;
    private const uint Nearest = 2;

    /// <summary>Ukuran area kerja dalam satuan WPF (DIP).</summary>
    public Size AreaSize => new(WorkArea.Width / Scale, WorkArea.Height / Scale);

    public static MonitorInfo FromWindow(IntPtr window) => Read(Native.MonitorFromWindow(window, Nearest));

    public static MonitorInfo FromPoint(double x, double y) =>
        Read(Native.MonitorFromPoint(new Native.POINT { X = (int)x, Y = (int)y }, Nearest));

    /// <summary>Layar dengan nama tersebut, atau layar utama kalau sudah tidak tersambung.</summary>
    public static MonitorInfo Find(string? name)
    {
        MonitorInfo? found = null;
        if (name is not null)
        {
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
            {
                var monitor = Read(handle);
                if (monitor.Name == name) found = monitor;
                return found is null;
            }, IntPtr.Zero);
        }
        return found ?? Read(Native.MonitorFromPoint(default, Primary));
    }

    private static MonitorInfo Read(IntPtr handle)
    {
        var info = new Native.MONITORINFOEX { Size = Marshal.SizeOf<Native.MONITORINFOEX>() };
        Native.GetMonitorInfo(handle, ref info);
        var scale = Native.GetDpiForMonitor(handle, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        return new MonitorInfo(handle, info.DeviceName, info.Monitor, info.WorkArea, scale);
    }
}
