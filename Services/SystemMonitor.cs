using System.Runtime.InteropServices;

namespace Widget.Services;

/// <summary>Beban seluruh laptop. Cpu dan Memory dalam persen.</summary>
public readonly record struct SystemStatus(int Cpu, int Memory, double UsedGb, double TotalGb);

/// <summary>Mengukur beban CPU dan RAM. Beban CPU adalah rata-rata di antara dua pengukuran.</summary>
public sealed class SystemMonitor
{
    private const double Gigabyte = 1024 * 1024 * 1024;

    private long _idle;
    private long _total;
    private int _cpu;

    public SystemMonitor() => Measure();

    /// <summary>Hasil pengukuran terakhir.</summary>
    public SystemStatus Status { get; private set; }

    public void Measure()
    {
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user; // Waktu kernel sudah termasuk waktu menganggur.
            if (total > _total) _cpu = BusyPercent(idle - _idle, total - _total);
            (_idle, _total) = (idle, total);
        }

        var memory = new Native.MEMORYSTATUSEX { Length = Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref memory)) return;
        Status = new SystemStatus(
            _cpu,
            memory.LoadPercent,
            (memory.TotalPhysical - memory.AvailablePhysical) / Gigabyte,
            memory.TotalPhysical / Gigabyte);
    }

    internal static int BusyPercent(long idle, long total) =>
        (int)Math.Round(100 * Math.Clamp(1 - (double)idle / total, 0, 1));
}
