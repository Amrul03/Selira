using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Widget.Services;

/// <summary>
/// Memutar file musik dengan pemutar bawaan Windows. Pemutar itu mendaftar ke kontrol media Windows, sehingga judul,
/// sampul, dan tombolnya tampil lewat MediaService seperti lagu dari aplikasi lain. Hanya disentuh dari thread UI.
/// </summary>
public sealed class LocalPlayer(MediaService media)
{
    private const uint CoverSize = 300;

    // Setelah sekian kegagalan berturut-turut, foldernya mungkin sudah tidak ada, misalnya karena USB dicabut.
    private const int MostFailures = 10;

    // Lagu menunggu sampulnya paling lama sekian, supaya judul dan sampul tampil bersamaan.
    private static readonly TimeSpan CoverGrace = TimeSpan.FromMilliseconds(200);

    // Tombol "sebelumnya" mengulang lagu yang sudah berjalan lebih lama dari ini.
    private static readonly TimeSpan RestartAfter = TimeSpan.FromSeconds(3);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly PlayQueue<Song> _queue = new();
    private MediaPlayer? _player; // Baru dibuat saat dibutuhkan, karena memakan memori.
    private Action? _stopListening;
    private Song? _song;
    private int _request;
    private int _failures;
    private int _direction; // Arah terakhir berpindah lagu, supaya file rusak dilewati ke arah yang sama.

    public bool Shuffle { get => _queue.Shuffle; set => _queue.Shuffle = value; }

    /// <summary>Lagu yang sedang dimuat, walaupun dijeda.</summary>
    public Song? Current => _song;

    /// <summary>Memutar lagu tersebut, lalu lagu-lagu lain di daftarnya.</summary>
    public void Play(IReadOnlyList<Song> songs, Song song)
    {
        _queue.Start(songs, song);
        _failures = 0;
        _direction = 1;
        _ = media.PauseOthersAsync();
        _ = OpenAsync(song);
    }

    /// <summary>Menjeda atau melanjutkan lagu yang sedang dimuat.</summary>
    public void Toggle()
    {
        if (_player is null) return;
        if (IsPlaying(_player.PlaybackSession)) _player.Pause();
        else _player.Play();
    }

    public void Stop()
    {
        _request++; // Batalkan pemuatan yang masih berjalan.
        _queue.Clear();
        SetCurrent(null);
        _stopListening?.Invoke();
        _stopListening = null;
        _player?.Dispose();
        _player = null;
    }

    private async Task OpenAsync(Song song)
    {
        var request = ++_request;
        SetCurrent(song);
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(song.FilePath);
            var cover = LoadCoverAsync(file);
            await Task.WhenAll(song.LoadTagsAsync(), Task.WhenAny(cover, Task.Delay(CoverGrace)));
            var player = _player ?? await Task.Run(CreatePlayer);
            if (request != _request)
            {
                if (player != _player) player.Dispose();
                return;
            }

            _player = player;
            Listen(player, song, request);
            var item = new MediaPlaybackItem(MediaSource.CreateFromStorageFile(file));
            Describe(item, song, cover.IsCompleted ? cover.Result : null);
            player.Source = item;
            player.Play();
            if (!cover.IsCompleted && await cover is { } late && request == _request) Describe(item, song, late);
        }
        catch (Exception e)
        {
            Log.Error("memutar file musik", e);
            if (request == _request) Skip(song);
        }
    }

    /// <summary>Sampul yang tersimpan di dalam file; null kalau tidak ada, karena Windows lalu memberi ikon biasa.</summary>
    private static async Task<IRandomAccessStream?> LoadCoverAsync(StorageFile file)
    {
        try
        {
            var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, CoverSize);
            return thumbnail is { Type: ThumbnailType.Image } ? thumbnail : null;
        }
        catch (Exception e)
        {
            Log.Error("membaca sampul lagu", e);
            return null;
        }
    }

    private MediaPlayer CreatePlayer()
    {
        var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media };
        var commands = player.CommandManager;
        commands.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.NextReceived += (_, args) =>
        {
            args.Handled = true;
            _dispatcher.BeginInvoke(() => Move(1));
        };
        commands.PreviousReceived += (_, args) =>
        {
            args.Handled = true;
            _dispatcher.BeginInvoke(Previous);
        };
        return player;
    }

    /// <summary>Mengikuti kejadian untuk satu lagu saja; kejadian dari lagu sebelumnya yang datang terlambat diabaikan.</summary>
    private void Listen(MediaPlayer player, Song song, int request)
    {
        void Post(Action action) => _dispatcher.BeginInvoke(() =>
        {
            if (request == _request) action();
        });

        void Opened(MediaPlayer sender, object args) => Post(() =>
        {
            song.IsBroken = false;
            _failures = 0;
        });
        void Ended(MediaPlayer sender, object args) => Post(() => Move(1));
        void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => Post(() => Skip(song));
        void StateChanged(MediaPlaybackSession session, object args) => Post(() => song.IsPlaying = IsPlaying(session));
        void Seeked(MediaPlaybackSession session, object args) => Post(() =>
        {
            // Lewat kontrol media Windows, kabarnya baru datang beberapa detik kemudian.
            if (media.Current is { IsOwn: true }) media.MoveTo(session.Position);
        });

        _stopListening?.Invoke();
        player.MediaOpened += Opened;
        player.MediaEnded += Ended;
        player.MediaFailed += Failed;
        player.PlaybackSession.PlaybackStateChanged += StateChanged;
        player.PlaybackSession.SeekCompleted += Seeked;
        _stopListening = () =>
        {
            player.MediaOpened -= Opened;
            player.MediaEnded -= Ended;
            player.MediaFailed -= Failed;
            player.PlaybackSession.PlaybackStateChanged -= StateChanged;
            player.PlaybackSession.SeekCompleted -= Seeked;
        };
    }

    /// <summary>Lagu yang masih dimuat juga dianggap diputar, karena sebentar lagi terdengar.</summary>
    private static bool IsPlaying(MediaPlaybackSession session) =>
        session.PlaybackState is not (MediaPlaybackState.Paused or MediaPlaybackState.None);

    private void Move(int step)
    {
        _direction = step;
        if (_queue.Move(step) is { } song) _ = OpenAsync(song);
    }

    private void Previous()
    {
        if (_player is { PlaybackSession: var session } && session.Position > RestartAfter) session.Position = TimeSpan.Zero;
        else Move(-1);
    }

    /// <summary>Melewati lagu yang tidak bisa diputar, dan berhenti kalau seluruh daftarnya begitu.</summary>
    private void Skip(Song song)
    {
        song.IsBroken = true;
        if (++_failures >= Math.Min(_queue.Count, MostFailures)) Stop();
        else Move(_direction);
    }

    private void SetCurrent(Song? song)
    {
        if (_song is not null) _song.IsCurrent = _song.IsPlaying = false;
        _song = song;
        if (_song is not null) _song.IsCurrent = true;
    }

    private static void Describe(MediaPlaybackItem item, Song song, IRandomAccessStream? cover)
    {
        var display = item.GetDisplayProperties();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = song.Title;
        display.MusicProperties.Artist = song.Artist;
        display.MusicProperties.AlbumTitle = song.Album;
        display.Thumbnail = cover is null ? null : RandomAccessStreamReference.CreateFromStream(cover);
        item.ApplyDisplayProperties(display);
    }
}
