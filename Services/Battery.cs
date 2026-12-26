using System.IO;

namespace Widget.Services;

public readonly record struct BatteryStatus(bool Exists, int Percent, bool PluggedIn, bool Charging, TimeSpan? Remaining)
{
    public const int LowPercent = 20;

    public bool IsLow => Exists && !PluggedIn && Percent <= LowPercent;

    /// <summary>Penghemat baterai di Windows sedang aktif.</summary>
    public bool IsSaving { get; init; }
}

public static class Battery
{
    private const byte Online = 1;
    private const byte ChargingFlag = 8;
    private const byte NoBatteryFlag = 128;
    private const byte Unknown = 255;
    private const byte SaverOn = 1;

    public static BatteryStatus Read()
    {
#if DEBUG
        // Untuk mencoba tampilan tanpa menunggu baterai habis: "15" = memakai baterai, "15+" = sedang diisi. Bisa juga
        // nama berkas yang berisi itu, supaya bisa diganti selama widgetnya berjalan.
        if (Environment.GetEnvironmentVariable("WIDGET_FAKE_BATTERY") is { Length: > 0 } fake)
        {
            if (File.Exists(fake)) fake = File.ReadAllText(fake).Trim();
            var plugged = fake.EndsWith('+');
            return new BatteryStatus(true, int.Parse(fake.TrimEnd('+')), plugged, plugged, plugged ? null : TimeSpan.FromMinutes(42));
        }
#endif
        if (!Native.GetSystemPowerStatus(out var status)
            || status.BatteryLifePercent == Unknown
            || (status.BatteryFlag != Unknown && (status.BatteryFlag & NoBatteryFlag) != 0))
        {
            return default;
        }

        return new BatteryStatus(
            Exists: true,
            Percent: Math.Min((int)status.BatteryLifePercent, 100),
            PluggedIn: status.ACLineStatus == Online,
            Charging: status.BatteryFlag != Unknown && (status.BatteryFlag & ChargingFlag) != 0,
            Remaining: status.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null)
        {
            IsSaving = status.SystemStatusFlag == SaverOn
        };
    }
}

/// <summary>Menentukan kapan peringatan perlu muncul: sekali saat turun ke 20%, 10%, dan 5%.</summary>
public sealed class BatteryAlert
{
    private int _lastLevel = int.MaxValue;

    public bool ShouldShow(BatteryStatus status)
    {
        var level = !status.IsLow ? int.MaxValue
            : status.Percent <= 5 ? 5
            : status.Percent <= 10 ? 10
            : BatteryStatus.LowPercent;

        var worse = level < _lastLevel;
        // Kembali siap memperingatkan hanya setelah dicolok atau naik lagi di atas 20%.
        if (worse || level == int.MaxValue) _lastLevel = level;
        return worse;
    }
}
