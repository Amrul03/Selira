namespace Widget.Services;

/// <summary>
/// Memperkirakan posisi lagu di antara dua laporan pemutar. Browser hanya melapor saat lagunya diputar, dijeda, atau
/// dilompati, tetapi laporannya tepat. Pemutar lain ada yang terus melapor, dengan pecahan detik yang dipotong atau agak
/// terlambat, dan ada yang tidak pernah melapor.
/// </summary>
public sealed class PlaybackClock(TimeProvider time)
{
    private const int MostReports = 15;

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    // Laporan yang meleset sedekat ini masih mungkin karena pemutarnya kurang teliti. Yang lebih jauh berarti lagunya dilompati.
    private static readonly TimeSpan NearEnough = TimeSpan.FromSeconds(1.2);

    // Laporan untuk lagu baru kadang datang sesaat sebelum judulnya.
    private static readonly TimeSpan FreshReport = TimeSpan.FromSeconds(3);

    // Jarak antarlaporan pada pemutar yang terus melapor. Selain itu, laporannya menandakan sesuatu baru terjadi.
    private static readonly TimeSpan ShortestGap = TimeSpan.FromSeconds(0.15);
    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan Noticeable = TimeSpan.FromMilliseconds(30);

    // Pemutar yang memotong pecahan detik kadang mengirim satu laporan basi. Selisih yang lebih jauh dari ini pasti lompatan.
    private static readonly TimeSpan Doubtful = TimeSpan.FromSeconds(4);

    // Apple Music masih sempat melaporkan posisi lamanya beberapa kali setelah lagunya dilompati.
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.5);

    // Beberapa laporan terakhir sejak lagunya dilompati: batas posisi sebenarnya menurut laporan itu, dihitung dari
    // perkiraan yang sekarang.
    private readonly List<(TimeSpan From, TimeSpan To)> _reports = [];
    private DateTimeOffset _reportedAt;
    private bool _hasFractions; // Pemutarnya tidak memotong pecahan detik.
    private bool _isDoubting;   // Laporan terakhir meleset sedikit, dan masih menunggu dikuatkan laporan berikutnya.

    private TimeSpan? _anchor; // Posisi pada saat _anchoredAt.
    private long _anchoredAt;
    private double _rate; // 0 selama dijeda.
    private long? _requestedAt;

    /// <summary>Setelah Request, laporan yang bertentangan dengannya belum dipercaya selama ini.</summary>
    public static TimeSpan RequestSettles => SettleTime;

    /// <summary>Penanda waktu sekarang, untuk StartOver. Boleh dibaca dari thread mana pun.</summary>
    public long Now => time.GetTimestamp();

    /// <summary>Kosong selama posisinya belum diketahui.</summary>
    public TimeSpan? Position
    {
        get
        {
            if (_anchor is not { } anchor) return null;
            var position = anchor + time.GetElapsedTime(_anchoredAt) * _rate;
            return Duration is { } duration && position > duration ? duration : position;
        }
    }

    public TimeSpan? Duration { get; private set; }

    /// <summary>Kecepatan putar; 0 selama dijeda.</summary>
    public double Rate => _rate;

    /// <summary>Melupakan semuanya, karena pemutarnya berganti.</summary>
    public void Reset()
    {
        _reports.Clear();
        _reportedAt = default;
        _hasFractions = _isDoubting = false;
        _requestedAt = null;
        _anchor = null;
        _rate = 0;
        Duration = null;
    }

    /// <summary>
    /// Lagunya berganti pada saat <paramref name="at"/>, jadi posisinya dihitung dari sana, kecuali pemutarnya baru
    /// melaporkan posisi lagu yang baru.
    /// </summary>
    public void StartOver(long at)
    {
        if (time.GetUtcNow() - _reportedAt < FreshReport && Position < FreshReport) return;
        Duration = null;
        MoveTo(TimeSpan.Zero);
        _anchoredAt = at;
    }

    /// <summary>Posisi yang diketahui bukan dari laporan pemutar.</summary>
    public void MoveTo(TimeSpan position)
    {
        _reports.Clear();
        _isDoubting = false;
        _requestedAt = null;
        Anchor(position);
    }

    /// <summary>
    /// Pengguna baru saja memindahkan lagunya ke posisi tersebut. Laporan yang bertentangan diabaikan sebentar tanpa dicatat,
    /// jadi kalau pemutarnya ternyata tidak berpindah, laporan itu berlaku saat dibaca lagi sesudahnya.
    /// </summary>
    public void Request(TimeSpan position)
    {
        MoveTo(position);
        _requestedAt = time.GetTimestamp();
    }

    public void SetRate(double rate)
    {
        if (_anchor is not null) Anchor(Position);
        _rate = rate;
    }

    /// <summary>Laporan dari pemutar: posisinya pada waktu <paramref name="at"/>.</summary>
    /// <returns>Benar kalau perkiraannya berubah.</returns>
    public bool Report(TimeSpan position, TimeSpan duration, DateTimeOffset at)
    {
        if (duration > TimeSpan.Zero) Duration = duration;
        if (at.Year < 2000 || at == _reportedAt) return false; // Belum pernah melapor, atau laporannya sudah dipakai.
        // Kalau pecahannya dipotong, posisi sebenarnya di antara angka itu dan detik berikutnya. Angka 0 dianggap tepat,
        // karena biasanya dilaporkan saat lagunya baru mulai.
        _hasFractions |= position.Ticks % OneSecond.Ticks != 0;
        var width = _hasFractions || position == TimeSpan.Zero ? TimeSpan.Zero : OneSecond;
        var age = time.GetUtcNow() - at;
        if (age > TimeSpan.Zero) position += age * _rate;

        var estimate = Position ?? TimeSpan.Zero;
        var isFar = _anchor is null || estimate < position - NearEnough || estimate > position + width + NearEnough;
        if (isFar && _requestedAt is { } requestedAt && time.GetElapsedTime(requestedAt) < SettleTime) return false;
        var gap = at - _reportedAt;
        _reportedAt = at;

        var isSuspect = isFar && !_hasFractions && !_isDoubting && _anchor is not null && position > TimeSpan.Zero
            && (position - estimate).Duration() < Doubtful;
        _isDoubting = isSuspect;
        if (isSuspect) return false;
        if (isFar)
        {
            _reports.Clear();
            _reports.Add((-width / 2, width / 2));
            Anchor(position + width / 2);
            return true;
        }

        // Laporan yang tepat dan tidak rutin langsung dipercaya; yang lainnya dibandingkan dengan laporan sebelumnya.
        var isRoutine = _rate > 0 && gap > ShortestGap && gap < LongestGap;
        if (width == TimeSpan.Zero && !isRoutine) _reports.Clear();
        if (_reports.Count == MostReports) _reports.RemoveAt(0);
        _reports.Add((position - estimate, position + width - estimate));

        // Perkiraannya digeser seperlunya supaya cocok dengan semua laporan itu. Kalau tidak ada yang cocok, pemutarnya
        // sering terlambat melapor, dan laporan yang paling maju paling mendekati kebenaran.
        var from = _reports.Max(report => report.From);
        var to = _reports.Min(report => report.To);
        var shift = from > TimeSpan.Zero || from > to ? from : to < TimeSpan.Zero ? to : TimeSpan.Zero;
        for (var i = 0; i < _reports.Count; i++) _reports[i] = (_reports[i].From - shift, _reports[i].To - shift);
        Anchor(estimate + shift);
        return shift.Duration() > Noticeable;
    }

    private void Anchor(TimeSpan? position)
    {
        _anchor = position;
        _anchoredAt = time.GetTimestamp();
    }
}
