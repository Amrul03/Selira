using System.Globalization;
using System.Text.Json.Serialization;

namespace Widget.Services;

/// <summary>
/// Satu tugas. Semua waktunya jam dinding, jadi tenggat pukul 15:00 tetap pukul 15:00 walaupun zona waktu laptopnya diganti.
/// </summary>
public sealed record TaskItem
{
    public const int LongestText = 120;

    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";

    /// <summary>Tenggatnya; kosong kalau tidak ada.</summary>
    public DateTime? Due { get; init; }

    /// <summary>Seberapa awal diingatkan, dalam menit. 0 berarti hanya saat tenggatnya.</summary>
    public int LeadMinutes { get; init; }

    /// <summary>Waktu pengingat berikutnya; kosong kalau semuanya sudah disampaikan.</summary>
    public DateTime? NextReminder { get; init; }

    public DateTime? DoneAt { get; init; }

    [JsonIgnore]
    public bool IsDone => DoneAt is not null;

    public bool IsLate(DateTime now) => !IsDone && Due <= now;

    /// <summary>Menjadwalkan pengingatnya dari awal, misalnya setelah tenggatnya diubah.</summary>
    public TaskItem Schedule(DateTime now) => this with
    {
        NextReminder = IsDone || Due is not { } due ? null
            : due.AddMinutes(-LeadMinutes) > now ? due.AddMinutes(-LeadMinutes)
            : AfterReminder(now)
    };

    /// <summary>Pengingat awalnya sudah disampaikan; berikutnya saat tenggatnya, kecuali kalau itu juga sudah lewat.</summary>
    public TaskItem Reminded(DateTime now) => this with { NextReminder = AfterReminder(now) };

    /// <summary>Diingatkan lagi nanti, tetapi tidak lebih lambat dari tenggat yang belum lewat.</summary>
    public TaskItem Snooze(DateTime now, TimeSpan time)
    {
        var next = now + time;
        return this with { NextReminder = Due > now && Due < next ? Due : next };
    }

    private DateTime? AfterReminder(DateTime now) => Due > now ? Due : null;

    /// <summary>Tenggatnya, misalnya "Besok 15:00".</summary>
    public string DescribeDue(DateTime now) => Due is not { } due ? ""
        : due.Date == now.Date ? $"{due:HH\\:mm}"
        : $"{DescribeDate(due, now)} {due:HH\\:mm}";

    public static string DescribeDate(DateTime date, DateTime now) => (date.Date - now.Date).Days switch
    {
        0 => "Hari ini",
        1 => "Besok",
        -1 => "Kemarin",
        _ => date.ToString(date.Year == now.Year ? "ddd, d MMM" : "d MMM yyyy", Indonesian)
    };

    /// <summary>Kalimat untuk pengingatnya, misalnya "Tenggat 10 menit lagi, 15:00".</summary>
    public string DescribeReminder(DateTime now)
    {
        if (Due is not { } due) return "";
        var left = due - now;
        var when = DescribeDue(now);
        // Kurang dari semenit berarti sekarang; pengingatnya sendiri bisa datang beberapa detik terlambat.
        if (left.Duration() < TimeSpan.FromMinutes(1)) return $"Tenggatnya sekarang, {when}";
        return left > TimeSpan.Zero ? $"Tenggat {DescribeTime(left)} lagi, {when}" : $"Lewat {DescribeTime(-left)}, {when}";
    }

    private static string DescribeTime(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes);
        return minutes < 60 ? $"{minutes} menit"
            : minutes < 24 * 60 ? minutes % 60 == 0 ? $"{minutes / 60} jam" : $"{minutes / 60} jam {minutes % 60} menit"
            : $"{(int)Math.Round(time.TotalDays)} hari";
    }
}
