using System.Windows.Media;

namespace Widget.Services;

/// <summary>Hal yang dikabarkan, diurutkan dari yang terpenting. Answer adalah tanggapan untuk tombol yang baru ditekan.</summary>
public enum NoticeKind { Answer, Reminder, LowBattery, Power, Weather }

/// <summary>
/// Kabar singkat yang menggantikan isi widget kecil selama beberapa detik. Gambarnya Glyph (dari font ikon Windows) atau
/// Icon (gambar cuaca). Task adalah tugas yang diingatkan.
/// </summary>
public sealed record Notice(NoticeKind Kind, string Title, string Glyph = "", Geometry? Icon = null, Guid? Task = null)
{
    /// <summary>Menunggu sampai bisa dilihat, sedangkan kabar lain cepat basi.</summary>
    public bool MustBeSeen => Kind is NoticeKind.Reminder or NoticeKind.LowBattery;

    public bool IsWarning { get; init; }

    public long VisibleMs => Kind switch
    {
        NoticeKind.Reminder => 30_000,
        NoticeKind.LowBattery => 8_000,
        NoticeKind.Answer => 2_000,
        _ => 5_000
    };

    public bool IsAbout(Notice other) => Kind == other.Kind && Task == other.Task;
}

/// <summary>Kabar yang menunggu giliran tampil, satu per satu, mulai dari yang terpenting.</summary>
public sealed class NoticeQueue
{
    private readonly List<Notice> _waiting = [];
    private long _left; // Sisa waktu tampil kabar yang sekarang.
    private long _updatedAt;

    public Notice? Current { get; private set; }

    public void Add(Notice notice)
    {
        Remove(notice.IsAbout); // Kabar sebelumnya tentang hal yang sama sudah basi.
        _waiting.Add(notice);
    }

    public void Remove(Predicate<Notice> isUnwanted)
    {
        _waiting.RemoveAll(isUnwanted);
        if (Current is { } current && isUnwanted(current)) Current = null;
    }

    /// <summary>Menentukan kabar yang tampil pada waktu <paramref name="now"/>, dalam milidetik.</summary>
    /// <param name="canShow">Widget kecilnya bisa dilihat.</param>
    /// <param name="isHeld">Waktu tampilnya tidak berkurang, misalnya selama disentuh kursor. Tidak berlaku untuk Answer.</param>
    public void Update(long now, bool canShow, bool isHeld)
    {
        var passed = now - _updatedAt;
        _updatedAt = now;
        if (!canShow)
        {
            if (Current is not null) _waiting.Insert(0, Current);
            Current = null;
            _waiting.RemoveAll(notice => !notice.MustBeSeen);
            return;
        }
        if (Current is not null && (!isHeld || Current.Kind == NoticeKind.Answer) && (_left -= passed) <= 0) Current = null;
        if (Current is not null || _waiting.Count == 0) return;
        Current = _waiting.MinBy(notice => notice.Kind)!;
        _waiting.Remove(Current);
        _left = Current.VisibleMs;
    }
}
