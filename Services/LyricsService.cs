using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace Widget.Services;

public enum LyricsStatus
{
    /// <summary>Tidak ada lagu, atau liriknya belum dicari.</summary>
    None,
    Loading,
    Ready,
    Missing,
    Instrumental,
    Failed
}

/// <summary>
/// Lirik untuk lagu yang sedang diputar, dan baris yang sedang dinyanyikan. Liriknya baru dicari saat akan ditampilkan,
/// jadi judul lagu tidak dikirim ke internet tanpa perlu. Semua keadaan hanya disentuh dari thread UI.
/// </summary>
public sealed class LyricsService
{
    /// <summary>Koreksi terbesar yang bisa diatur pengguna.</summary>
    public const int MostOffsetMs = 5_000;

    private const int MostRemembered = 50;
    private const long RetryAfterMs = 30_000;

    // Judul dan albumnya kadang datang bertahap, dan pengguna bisa melewati beberapa lagu sekaligus.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(600);

    // Barisnya berganti sedikit lebih awal, karena animasinya dan membacanya butuh waktu.
    private static readonly TimeSpan Lead = TimeSpan.FromMilliseconds(250);

    // Koreksi posisi sekecil ini tidak membuat barisnya mundur, supaya tidak berkedip di pergantian baris.
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ShortestWait = TimeSpan.FromMilliseconds(15);

    private sealed record Key(string Title, string Artist, string Album, string? FilePath);

    private readonly Settings _settings;
    private readonly MediaService _media;
    private readonly Func<Song?> _ownSong;
    private readonly DispatcherTimer _lineTimer;
    private readonly Dictionary<Key, FoundLyrics?> _remembered = [];
    private Key? _key;
    private Key? _askFirst; // File yang judulnya hanya boleh dikirim kalau pengguna memintanya.
    private long _changedAt;
    private long _failedAt;
    private CancellationTokenSource? _loading;
    private bool _isEnabled;
    private bool _isExpected;
    private bool _isShown;

    /// <param name="ownSong">Lagu yang sedang dimuat di pemutar lokal widget.</param>
    public LyricsService(Settings settings, MediaService media, Func<Song?> ownSong)
    {
        _settings = settings;
        _media = media;
        _ownSong = ownSong;
        _lineTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _lineTimer.Tick += (_, _) => Follow();
        _media.Changed += Refresh;
        _media.Moved += Follow;
    }

    public LyricsStatus Status { get; private set; }

    /// <summary>Hanya ada kalau Status-nya Ready.</summary>
    public Lyrics? Lyrics { get; private set; }

    /// <summary>
    /// Nomor baris yang sedang dinyanyikan; -1 sebelum baris pertama, atau kalau posisi lagunya tidak diketahui. Hanya diikuti
    /// selama liriknya ditampilkan.
    /// </summary>
    public int Line { get; private set; } = -1;

    /// <summary>Status atau liriknya berganti.</summary>
    public event Action? Changed;

    public event Action? LineChanged;

    public bool IsEnabled { get => _isEnabled; set => Update(ref _isEnabled, value); }

    /// <summary>Liriknya mungkin sebentar lagi ditampilkan, jadi dicari lebih dulu kalau yang diputar tampaknya memang lagu.</summary>
    public bool IsExpected { get => _isExpected; set => Update(ref _isExpected, value); }

    /// <summary>Liriknya sedang ditampilkan, jadi dicarikan untuk apa pun yang sedang diputar.</summary>
    public bool IsShown { get => _isShown; set => Update(ref _isShown, value); }

    /// <summary>
    /// Koreksi dari pengguna, diingat untuk setiap pemutar karena ketepatan laporannya berbeda-beda. Positif berarti liriknya
    /// tampil lebih cepat.
    /// </summary>
    public TimeSpan Offset => TimeSpan.FromMilliseconds(_settings.LyricsOffsets.GetValueOrDefault(_media.Player));

    public void ChangeOffset(int milliseconds)
    {
        var player = _media.Player;
        var offset = Math.Clamp((int)Offset.TotalMilliseconds + milliseconds, -MostOffsetMs, MostOffsetMs);
        _settings.Update(settings =>
        {
            if (offset == 0) settings.LyricsOffsets.Remove(player);
            else settings.LyricsOffsets[player] = offset;
        });
        Follow();
    }

    public void Retry()
    {
        if (Status != LyricsStatus.Failed || !(_isExpected || _isShown)) return;
        Show(LyricsStatus.None);
        Search();
    }

    private void Update(ref bool field, bool value)
    {
        if (field == value) return;
        field = value;
        Refresh();
    }

    private void Refresh()
    {
        var key = _isEnabled && _media.Current is { } media
            ? new Key(media.Title, media.Artist, media.Album, media.IsOwn ? _ownSong()?.FilePath : null)
            : null;
        if (key != _key)
        {
            _key = key;
            _changedAt = Environment.TickCount64;
            _loading?.Cancel();
            _loading = null;
            Show(LyricsStatus.None);
        }
        // Gagal biasanya karena internetnya sedang putus, jadi dicoba lagi saat widgetnya dibuka lain kali.
        if (Environment.TickCount64 - _failedAt > RetryAfterMs) Retry();
        Search();
        Follow();
    }

    private void Search()
    {
        if (_key is null || _media.Current is not { } media || Status != LyricsStatus.None || !(_isExpected || _isShown)) return;
        if (_remembered.TryGetValue(_key, out var found)) Show(found);
        else if (_isShown || (LooksLikeSong(media) && _key != _askFirst)) _ = SearchAsync(_key, media);
    }

    /// <summary>
    /// Judul video biasa tidak dikirim ke internet kecuali pengguna membuka liriknya sendiri. Browser tidak meneruskan nama
    /// album, jadi lagunya dikenali dari sampulnya yang persegi; gambar video selalu melebar.
    /// </summary>
    private static bool LooksLikeSong(MediaState media) => media.IsOwn || (media.Artist.Length > 0
        && (media.Album.Length > 0 || media.Cover is { Width: var width, Height: var height } && Math.Abs(width / height - 1) < 0.1));

    private async Task SearchAsync(Key key, MediaState media)
    {
        var loading = _loading = new CancellationTokenSource();
        Show(LyricsStatus.Loading);
        try
        {
            var settle = SettleTime - TimeSpan.FromMilliseconds(Environment.TickCount64 - _changedAt);
            if (settle > TimeSpan.Zero) await Task.Delay(settle, loading.Token);

            var song = media.IsOwn ? _ownSong() : null;
            if (song is not null) await song.LoadTagsAsync();
            var inFile = song is null ? null : await LyricsFile.ReadAsync(song.FilePath);
            if (loading != _loading) return;

            var found = inFile is null ? null : new FoundLyrics(inFile);
            if (found is null)
            {
                var track = song is null
                    ? new Track(media.Title, media.Artist, media.Album, _media.Clock.Duration)
                    : new Track(song.Title, song.Artist, song.Album, song.Duration > TimeSpan.Zero ? song.Duration : _media.Clock.Duration);
                // File tanpa keterangan kemungkinan bukan lagu, misalnya rekaman suara.
                if (!_isShown && track.Artist.Length == 0 && !track.Title.Contains(" - "))
                {
                    _loading = null;
                    _askFirst = key;
                    Show(LyricsStatus.None);
                    return;
                }
                found = await LrcLib.FindAsync(track, loading.Token);
                if (loading != _loading) return;
            }

            _loading = null;
            if (_remembered.Count >= MostRemembered) _remembered.Clear();
            _remembered[key] = found;
            Show(found);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            if (loading != _loading) return; // Lagunya sudah berganti.
            _loading = null;
            _failedAt = Environment.TickCount64;
            Log.Error("mencari lirik", e);
            Show(LyricsStatus.Failed);
        }
    }

    private void Show(FoundLyrics? found) => Show(
        found is null ? LyricsStatus.Missing : found.Lyrics is null ? LyricsStatus.Instrumental : LyricsStatus.Ready, found?.Lyrics);

    private void Show(LyricsStatus status, Lyrics? lyrics = null)
    {
        if (status == Status && lyrics == Lyrics) return;
        Status = status;
        Lyrics = lyrics;
        Line = -1;
        Changed?.Invoke();
        Follow();
    }

    /// <summary>Menentukan baris yang sekarang, lalu menunggu sampai waktunya baris berikutnya.</summary>
    private void Follow()
    {
        _lineTimer.Stop();
        if (!_isShown || Lyrics is not { IsSynced: true } lyrics) return;

        var rate = _media.Clock.Rate;
        var position = _media.Clock.Position + Offset + (rate > 0 ? Lead : TimeSpan.Zero);
        var line = position is { } known ? lyrics.LineAt(known) : -1;
        if (line < Line && position > lyrics.Lines[Line].Time - Hold) line = Line;
        if (line != Line)
        {
            Line = line;
            LineChanged?.Invoke();
        }

        if (position is null || rate <= 0 || line + 1 >= lyrics.Lines.Count) return;
        var wait = (lyrics.Lines[line + 1].Time - position.Value) / rate;
        _lineTimer.Interval = wait > ShortestWait ? wait : ShortestWait;
        _lineTimer.Start();
    }
}
