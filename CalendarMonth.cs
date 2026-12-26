using System.Globalization;

namespace Widget;

/// <summary>Satu tanggal di kalender. IsOutside berarti milik bulan sebelum atau sesudahnya.</summary>
public sealed record CalendarDay(DateTime Date, bool IsToday, bool IsSunday, bool IsOutside)
{
    public int Number => Date.Day;

    /// <summary>Ada tugas yang tenggatnya di tanggal ini.</summary>
    public bool HasTask { get; init; }

    /// <summary>Sedang dipilih sebagai tenggat di formulir tugas.</summary>
    public bool IsChosen { get; init; }

    public override string ToString() => // Dibaca oleh pembaca layar.
        $"{Number}{(IsToday ? ", hari ini" : "")}{(HasTask ? ", ada tugas" : "")}";
}

/// <summary>Isi kalender untuk satu bulan: selalu enam minggu, supaya tingginya tidak berubah saat bulannya diganti.</summary>
internal static class CalendarMonth
{
    public const int DaysPerWeek = 7;
    private const int Weeks = 6;

    public static IReadOnlyList<CalendarDay> Days(DateTime month, DateTime today, DayOfWeek firstDayOfWeek)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var before = (first.DayOfWeek - firstDayOfWeek + DaysPerWeek) % DaysPerWeek;
        return Enumerable.Range(0, Weeks * DaysPerWeek).Select(index =>
        {
            var date = first.AddDays(index - before);
            return new CalendarDay(date, date == today.Date, date.DayOfWeek == DayOfWeek.Sunday, date.Month != first.Month);
        }).ToList();
    }

    /// <summary>Nama hari yang disingkat, mulai dari hari pertama dalam minggu.</summary>
    public static IReadOnlyList<string> WeekdayNames(CultureInfo culture, DayOfWeek firstDayOfWeek) =>
        Enumerable.Range(0, DaysPerWeek)
            .Select(index => culture.DateTimeFormat.AbbreviatedDayNames[((int)firstDayOfWeek + index) % DaysPerWeek])
            .ToList();
}
