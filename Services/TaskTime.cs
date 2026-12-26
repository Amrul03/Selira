namespace Widget.Services;

/// <summary>Membaca dan mengubah jam yang diketik di formulir tugas.</summary>
public static class TaskTime
{
    private const int MinutesPerDay = 24 * 60;

    /// <summary>Menerima "15:00", "15.00", "1500", dan "15".</summary>
    public static TimeSpan? Parse(string text)
    {
        text = text.Trim();
        var parts = text.Split(':', '.', ' ');
        if (parts.Length == 1 && text.Length is 3 or 4) parts = [text[..^2], text[^2..]];
        if (parts.Length > 2 || parts.Any(part => part.Length is 0 or > 2 || !part.All(char.IsAsciiDigit))) return null;
        var (hours, minutes) = (int.Parse(parts[0]), parts.Length == 2 ? int.Parse(parts[1]) : 0);
        return hours < 24 && minutes < 60 ? new TimeSpan(hours, minutes, 0) : null;
    }

    public static string Format(TimeSpan time) => $"{time:hh\\:mm}";

    /// <summary>Maju atau mundur ke kelipatan <paramref name="step"/> berikutnya, berputar di tengah malam.</summary>
    public static TimeSpan Step(TimeSpan time, int step, int direction)
    {
        var minutes = (int)time.TotalMinutes;
        // Yang belum bulat dibulatkan dulu ke arah tujuannya: 15:07 naik 5 menit menjadi 15:10.
        var next = step >= 60 ? minutes + step * direction
            : direction > 0 ? (minutes / step + 1) * step
            : (minutes + step - 1) / step * step - step;
        return TimeSpan.FromMinutes((next % MinutesPerDay + MinutesPerDay) % MinutesPerDay);
    }

    /// <summary>Usulan tenggat untuk tugas baru: jam bulat berikutnya, paling sedikit setengah jam lagi.</summary>
    public static DateTime Suggest(DateTime now)
    {
        var earliest = now.AddMinutes(30);
        var hour = earliest.Date.AddHours(earliest.Hour);
        return hour < earliest ? hour.AddHours(1) : hour;
    }
}
