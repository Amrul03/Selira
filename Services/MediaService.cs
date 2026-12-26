using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using Properties = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Widget.Services;

/// <summary>Lagu yang sedang dikenali Windows. IsOwn berarti diputar oleh pemutar lokal milik widget.</summary>
public sealed record MediaState(
    string Title, string Artist, string Album, ImageSource? Cover, bool IsOwn,
    bool IsPlaying, bool CanToggle, bool CanNext, bool CanPrevious, bool CanSeek);

/// <summary>
/// Membaca dan mengontrol media lewat kontrol media bawaan Windows, sehingga berlaku untuk semua pemutar
/// yang mendukungnya (Apple Music, YouTube Music di browser, dan lainnya) tanpa login.
/// Semua keadaan hanya disentuh dari thread UI.
/// </summary>
public sealed class MediaService
{
    private const int Attempts = 3;

    // Saat berganti lagu, pemutar lokal melewati status Changing lalu Paused, dan browser bisa menutup lalu membuka lagi
    // kontrol medianya. Selama itu keadaan sebelumnya dipertahankan, supaya tampilannya tidak berkedip.
    private const long SongChangeMs = 400;
    private const long ReopenMs = 1_500;

    // Nama yang dipakai Windows untuk pemutar lokal milik widget sendiri.
    private static readonly string OwnAppId = Path.GetFileName(Environment.ProcessPath) ?? "";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan CoverGrace = TimeSpan.FromMilliseconds(200);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _checkAgain;
    private Manager? _manager;
    private Session? _session;
    private int _request;
    private int _seek;
    private bool _loaded;
    private long _changingAt = long.MinValue / 2;
    private long? _missingSince;
    private long? _announcedAt; // Saat pemutarnya mengabarkan info lagu yang belum ditampilkan.
    private string _title = "";
    private string _artist = "";
    private string _album = "";
    private ImageSource? _cover;

    public MediaService()
    {
        _checkAgain = new DispatcherTimer();
        _checkAgain.Tick += (_, _) =>
        {
            _checkAgain.Stop();
            Publish();
        };
    }

    public MediaState? Current { get; private set; }

    /// <summary>Nama pemutarnya menurut Windows; kosong kalau tidak ada.</summary>
    public string Player { get; private set; } = "";

    /// <summary>Pemutarnya memberi tahu posisi dan durasi lagunya. Tetap benar walaupun lagu berikutnya belum dilaporkan.</summary>
    public bool HasTimeline { get; private set; }

    /// <summary>Posisi dan durasi lagu yang sekarang.</summary>
    public PlaybackClock Clock { get; } = new(TimeProvider.System);

    public event Action? Changed;

    /// <summary>Posisi lagunya melompat, atau kecepatannya berubah.</summary>
    public event Action? Moved;

    public async Task StartAsync()
    {
        for (var failures = 0; _manager is null;)
        {
            try
            {
                _manager = await Manager.RequestAsync();
            }
            catch (Exception e)
            {
                // Tepat setelah laptop dinyalakan, layanan medianya bisa belum siap.
                if (failures++ == 0) Log.Error("menghubungi kontrol media Windows", e);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(failures * 5, 60)));
            }
        }
        _manager.CurrentSessionChanged += (_, _) => _dispatcher.BeginInvoke(AttachCurrentSession);
        AttachCurrentSession();
    }

    public Task ToggleAsync() => SendAsync(session =>
    {
        // Sebagian pemutar hanya mendukung putar dan jeda terpisah, jadi pakai itu lebih dulu.
        var info = session.GetPlaybackInfo();
        if (info.PlaybackStatus == PlaybackStatus.Playing)
        {
            if (info.Controls.IsPauseEnabled) return session.TryPauseAsync().AsTask();
        }
        else if (info.Controls.IsPlayEnabled)
        {
            return session.TryPlayAsync().AsTask();
        }
        return session.TryTogglePlayPauseAsync().AsTask();
    });

    public Task NextAsync() => SendAsync(session => session.TrySkipNextAsync().AsTask());

    public Task PreviousAsync() => SendAsync(session => session.TrySkipPreviousAsync().AsTask());

    /// <summary>Melompat ke posisi tersebut. Untuk pemutar yang tidak mendukungnya, hanya perkiraan posisinya yang digeser.</summary>
    /// <returns>Salah kalau pemutarnya menolak, atau kalau jendela Apple Music tidak ditemukan.</returns>
    public async Task<bool> SeekAsync(TimeSpan position)
    {
        var (accepted, request) = (false, ++_seek);
        if (IsAppleMusic) accepted = Clock.Duration is { } duration && await AppleMusicWindow.SeekAsync(position, duration);
        else await SendAsync(async session => accepted = !session.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled
            || await session.TryChangePlaybackPositionAsync(position.Ticks));
        if (!accepted || request != _seek) return accepted;
        Clock.Request(position);
        Moved?.Invoke();
        _ = CheckSeekAsync(request);
        return true;
    }

    /// <summary>Kalau pemutarnya diam-diam tidak berpindah, posisinya dikembalikan ke yang sebenarnya.</summary>
    private async Task CheckSeekAsync(int request)
    {
        await Task.Delay(PlaybackClock.RequestSettles + RetryDelay);
        if (request == _seek) ReadTimeline();
    }

    /// <summary>Memberi tahu bahwa lagunya sekarang di posisi tersebut, tanpa memerintahkan pemutarnya.</summary>
    public void MoveTo(TimeSpan position)
    {
        Clock.MoveTo(position);
        Moved?.Invoke();
    }

    /// <summary>Menjeda pemutar milik aplikasi lain, supaya dua lagu tidak terdengar bersamaan.</summary>
    public async Task PauseOthersAsync()
    {
        foreach (var session in _manager?.GetSessions() ?? [])
        {
            try
            {
                if (session.SourceAppUserModelId == OwnAppId) continue;
                if (session.GetPlaybackInfo().PlaybackStatus == PlaybackStatus.Playing) await session.TryPauseAsync();
            }
            catch (Exception e)
            {
                Log.Error("menjeda pemutar lain", e);
            }
        }
    }

    private async Task SendAsync(Func<Session, Task<bool>> command)
    {
        if (_session is null) return;
        try
        {
            await command(_session);
        }
        catch (Exception e)
        {
            Log.Error("mengirim perintah media", e);
        }
    }

    private void AttachCurrentSession()
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        _seek++; // Lagunya yang dilompati sudah bukan yang ini.
        _session = _manager?.GetCurrentSession();
        Player = _session?.SourceAppUserModelId ?? "";
        HasTimeline = false;
        _announcedAt = null;
        _loaded = false;
        Clock.Reset();
        if (_session is null)
        {
            _request++; // Batalkan pemuatan yang masih berjalan.
            Publish();
            return;
        }

        _session.MediaPropertiesChanged += OnPropertiesChanged;
        _session.PlaybackInfoChanged += OnPlaybackChanged;
        _session.TimelinePropertiesChanged += OnTimelineChanged;
        ReadTimeline();
        _ = LoadPropertiesAsync(_session);
    }

    private void OnPropertiesChanged(Session sender, object args)
    {
        var now = Clock.Now; // Dicatat sekarang, karena memuat judul dan sampulnya butuh waktu.
        _dispatcher.BeginInvoke(() =>
        {
            if (_session is null) return;
            _announcedAt ??= now;
            _ = LoadPropertiesAsync(_session);
        });
    }

    private void OnTimelineChanged(Session sender, object args) => _dispatcher.BeginInvoke(ReadTimeline);

    private void OnPlaybackChanged(Session sender, object args) => _dispatcher.BeginInvoke(() =>
    {
        ReadTimeline();
        // Sebelum info lagunya terbaca, status pemutar baru akan tercampur dengan judul pemutar lama.
        if (_loaded) Publish();
    });

    /// <summary>
    /// Memuat judul dan sampul lagu, lalu menampilkannya bersamaan. Kalau sampulnya lama, judul tampil lebih dulu.
    /// Hasil yang sudah usang diabaikan.
    /// </summary>
    private async Task LoadPropertiesAsync(Session session)
    {
        var request = ++_request;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                var properties = await session.TryGetMediaPropertiesAsync();
                var cover = LoadCoverAsync(properties.Thumbnail);
                await Task.WhenAny(cover, Task.Delay(CoverGrace));
                if (request != _request) return;
                PublishTrack(properties, cover.IsCompleted ? cover.Result : null);

                if (!cover.IsCompleted)
                {
                    var late = await cover;
                    if (request == _request) PublishTrack(properties, late);
                }
                return;
            }
            catch (Exception e)
            {
                // Pemutar kadang belum siap tepat setelah lagu berganti; coba lagi sebentar kemudian.
                if (attempt == Attempts) Log.Error("membaca info lagu", e);
                else await Task.Delay(RetryDelay);
                if (request != _request) return;
            }
        }
        PublishTrack(null, null); // Info lagunya tidak terbaca, tetapi tombol kontrol tetap berguna.
    }

    private static async Task<ImageSource?> LoadCoverAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var source = await thumbnail.OpenReadAsync();
            using var memory = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(memory);
            if (memory.Length == 0) return null;
            memory.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 96; // Cukup untuk sampul 44 px di layar berskala 200%.
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e)
        {
            Log.Error("memuat sampul", e);
            return null;
        }
    }

    private void PublishTrack(Properties? properties, ImageSource? cover)
    {
        var (title, artist, album) = (properties?.Title ?? "", properties?.Artist ?? "", properties?.AlbumTitle ?? "");
        // Apple Music mengisi artisnya dengan "Artis — Album".
        if (artist.Split(" — ", 2) is [var name, var rest] && IsAppleMusic)
        {
            artist = name;
            if (album.Length == 0) album = rest;
        }

        // Kalau pemutarnya sudah dikenal sebelumnya, judul yang berbeda berarti lagunya baru saja berganti.
        var isNext = _loaded && (title, artist) != (_title, _artist);
        (_title, _artist, _album, _cover) = (title, artist, album, cover);
        _loaded = true;
        if (isNext)
        {
            Clock.StartOver(_announcedAt ?? Clock.Now);
            Moved?.Invoke();
        }
        _announcedAt = null;
        Publish();
    }

    /// <summary>Apple Music hanya bisa dilompati selama jendelanya ada.</summary>
    public bool IsAppleMusic => Player.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase);

    private void ReadTimeline()
    {
        if (_session is null) return;
        try
        {
            // Keduanya bisa kosong tepat saat pemutarnya berganti lagu atau ditutup. Setelah itu selalu ada kabar baru.
            if (_session.GetPlaybackInfo() is not { } info || _session.GetTimelineProperties() is not { } timeline) return;
            var rate = info.PlaybackStatus != PlaybackStatus.Playing ? 0 : info.PlaybackRate is > 0 and { } given ? given : 1;
            var hasNewRate = rate != Clock.Rate;
            if (hasNewRate) Clock.SetRate(rate);
            var hasMoved = Clock.Report(timeline.Position - timeline.StartTime, timeline.EndTime - timeline.StartTime, timeline.LastUpdatedTime);
            HasTimeline |= Clock is { Position: not null, Duration: not null };
            if (hasMoved || hasNewRate) Moved?.Invoke();
        }
        catch (Exception e)
        {
            Log.Error("membaca posisi lagu", e);
        }
    }

    private void Publish()
    {
        var state = ReadState();
        if (state is null && Current is not null)
        {
            _missingSince ??= Environment.TickCount64;
            if (IsWithin(ReopenMs, _missingSince.Value)) return;
        }
        _missingSince = null;
        Current = state;
        Changed?.Invoke();
    }

    /// <summary>Kalau benar, keadaannya otomatis diperiksa lagi setelah waktunya habis.</summary>
    private bool IsWithin(long time, long since)
    {
        var left = since + time - Environment.TickCount64;
        if (left <= 0) return false;
        _checkAgain.Stop();
        _checkAgain.Interval = TimeSpan.FromMilliseconds(left);
        _checkAgain.Start();
        return true;
    }

    private bool IsPlaying(PlaybackStatus status)
    {
        if (status == PlaybackStatus.Playing) return true;
        if (status == PlaybackStatus.Changing) _changingAt = Environment.TickCount64;
        return Current is { IsPlaying: true } && IsWithin(SongChangeMs, _changingAt);
    }

    private MediaState? ReadState()
    {
        if (_session is null) return null;
        try
        {
            var info = _session.GetPlaybackInfo();
            if (info is null || info.PlaybackStatus == PlaybackStatus.Closed) return null;
            var controls = info.Controls;
            return new MediaState(
                _title.Length > 0 ? _title : "Tanpa judul",
                _artist,
                _album,
                _cover,
                Player == OwnAppId,
                IsPlaying(info.PlaybackStatus),
                controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled,
                controls.IsNextEnabled,
                controls.IsPreviousEnabled,
                controls.IsPlaybackPositionEnabled || IsAppleMusic);
        }
        catch (Exception e)
        {
            Log.Error("membaca status media", e);
            return null;
        }
    }
}
