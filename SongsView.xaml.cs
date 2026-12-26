using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Widget.Services;
using SystemInformation = System.Windows.Forms.SystemInformation;

namespace Widget;

/// <summary>Daftar lagu dari folder musik di dalam panel.</summary>
public partial class SongsView : UserControl
{
    private readonly MusicLibrary _library = new();
    private Settings _settings = null!; // Keduanya diisi oleh Attach.
    private LocalPlayer _player = null!;
    private IReadOnlyList<Song> _shown = [];
    private long _pressedAt = long.MinValue / 2;

    public SongsView() => InitializeComponent();

    /// <summary>Lagu yang sedang dimuat di pemutar lokal.</summary>
    public Song? CurrentSong => _player.Current;

    /// <summary>Terjadi saat pengguna ingin mengganti folder musik.</summary>
    public event Action? ChooseFolder;

    public void Attach(Settings settings, MediaService media)
    {
        _settings = settings;
        _player = new LocalPlayer(media);
        _library.Changed += Refresh;
        _settings.Changed += ApplySettings;
        ApplySettings();
    }

    /// <summary>Menyiapkan daftarnya setiap kali dibuka.</summary>
    public void Open()
    {
        SearchBox.Clear();
        Load();
        Dispatcher.BeginInvoke(ShowCurrentSong, DispatcherPriority.Loaded); // Baru bisa digulir setelah daftarnya tampil.
    }

    /// <summary>Membuka jendela Windows untuk memilih folder musik.</summary>
    public static void AskFolder(Window owner, Settings settings)
    {
        var dialog = new OpenFolderDialog { Title = "Pilih folder musik" };
        if (Directory.Exists(settings.MusicFolderPath)) dialog.InitialDirectory = settings.MusicFolderPath;
        if (dialog.ShowDialog(owner) == true) settings.Update(changed => changed.MusicFolder = dialog.FolderName);
    }

    private void ApplySettings()
    {
        ShuffleToggle.IsChecked = _player.Shuffle = _settings.ShuffleMusic;
        if (!_settings.ShowMusic) _player.Stop(); // Tombolnya hilang, jadi lagunya juga harus berhenti.
        if (IsVisible && _settings.MusicFolderPath != _library.Folder) Load();
    }

    /// <summary>Membaca ulang foldernya, supaya lagu yang baru ditambahkan ikut tampil.</summary>
    private void Load() => _ = _library.LoadAsync(_settings.MusicFolderPath);

    private void ShowCurrentSong()
    {
        if (_shown.FirstOrDefault(song => song.IsCurrent) is { } current) SongList.ScrollIntoView(current);
    }

    private void Refresh()
    {
        var words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var songs = words.Length == 0 ? _library.Songs : _library.Songs.Where(song => words.All(word => Matches(song, word))).ToList();
        if (!songs.SequenceEqual(_shown)) SongList.ItemsSource = _shown = songs; // Kalau sama, letak gulirannya dibiarkan.

        var message = _shown.Count > 0 ? ""
            : _library.IsLoading ? "Mencari lagu…"
            : _library.IsMissing ? $"Folder {_settings.MusicFolderName} tidak ditemukan"
            : _library.Songs.Count == 0 ? $"Belum ada lagu di folder {_settings.MusicFolderName}"
            : "Tidak ada lagu yang cocok";
        var hasNews = NoticeText.Text != message;
        NoticeText.Text = message;
        Notice.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeButton.Visibility = !_library.IsLoading && _library.Songs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (hasNews) Motion.Appear(message.Length > 0 ? Notice : SongList, y: 10);
    }

    private static bool Matches(Song song, string word) =>
        Contains(song.Title, word) || Contains(song.Artist, word) || Contains(Path.GetFileNameWithoutExtension(song.FilePath), word);

    /// <summary>Tanpa membedakan huruf besar dan tanda aksen, jadi "cafe" menemukan "Café".</summary>
    private static bool Contains(string text, string word) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void Play(Song song)
    {
        // Klik kedua dari klik ganda diabaikan, supaya lagunya tidak langsung dijeda lagi.
        var now = Environment.TickCount64;
        if (song.IsCurrent && now - _pressedAt < SystemInformation.DoubleClickTime) return;
        _pressedAt = now;

        if (song.IsCurrent) _player.Toggle();
        // Pencarian yang menyisakan satu lagu berarti "mulai dari sini", bukan "ulangi lagu ini terus".
        else _player.Play(_shown.Count > 1 ? _shown : _library.Songs, song);
    }

    private void Song_Click(object sender, RoutedEventArgs e) => Play((Song)((Button)sender).DataContext);

    private void SongList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource is not ListBoxItem { DataContext: Song song }) return;
        Play(song);
        e.Handled = true;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0: // Esc berikutnya menutup panel.
                SearchBox.Clear();
                break;
            case Key.Enter when _shown.Count > 0:
                Play(_shown[0]);
                break;
            case Key.Down when _shown.Count > 0:
                SongList.SelectedIndex = 0;
                SongList.ScrollIntoView(_shown[0]);
                SongList.UpdateLayout();
                (SongList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Shuffle_Changed(object sender, RoutedEventArgs e)
    {
        var shuffle = ShuffleToggle.IsChecked == true;
        if (shuffle != _settings.ShuffleMusic) _settings.Update(changed => changed.ShuffleMusic = shuffle);
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => ChooseFolder?.Invoke();
}
