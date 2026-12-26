using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Widget.Services;

/// <summary>Satu file musik. Sampai keterangannya terbaca, yang tampil adalah nama filenya.</summary>
public sealed class Song(string filePath) : INotifyPropertyChanged
{
    // Isi file OneDrive yang belum diunduh; membacanya akan memicu unduhan.
    private const FileAttributes NotOnDisk = FileAttributes.Offline | (FileAttributes)0x400000;

    private Task? _tags;
    private string _title = Path.GetFileNameWithoutExtension(filePath);
    private string _artist = "";
    private string _album = "";
    private TimeSpan _duration;
    private bool _isCurrent;
    private bool _isPlaying;
    private bool _isBroken;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FilePath { get; } = filePath;

    public string Title { get => _title; private set => Set(ref _title, value); }

    public string Artist { get => _artist; private set => Set(ref _artist, value); }

    public string Album { get => _album; private set => Set(ref _album, value); }

    /// <summary>Nol kalau tidak diketahui.</summary>
    public TimeSpan Duration { get => _duration; private set => Set(ref _duration, value); }

    /// <summary>Lagu yang sedang dimuat di pemutar lokal, walaupun dijeda.</summary>
    public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }

    public bool IsPlaying { get => _isPlaying; set => Set(ref _isPlaying, value); }

    /// <summary>File yang tadi gagal diputar.</summary>
    public bool IsBroken { get => _isBroken; set => Set(ref _isBroken, value); }

    public bool HasTags => _tags is { IsCompleted: true };

    /// <summary>Membaca judul, artis, dan keterangan lain dari dalam file, cukup sekali.</summary>
    public Task LoadTagsAsync() => _tags ??= ReadTagsAsync();

    private async Task ReadTagsAsync()
    {
        var tags = await Task.Run(async () =>
        {
            try
            {
                if ((File.GetAttributes(FilePath) & NotOnDisk) != 0) return null;
                var file = await StorageFile.GetFileFromPathAsync(FilePath);
                return await file.Properties.GetMusicPropertiesAsync();
            }
            catch (Exception)
            {
                return null; // Rusak atau baru saja dihapus; nama filenya tetap tampil.
            }
        });
        if (tags is null) return;
        if (tags.Title.Trim() is { Length: > 0 } title) Title = title;
        Artist = tags.Artist.Trim();
        Album = tags.Album.Trim();
        Duration = tags.Duration;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Daftar lagu di satu folder beserta subfoldernya. Hanya disentuh dari thread UI.</summary>
public sealed class MusicLibrary
{
    private const int DeepestFolder = 16; // Penjaga dari folder yang menunjuk ke dirinya sendiri.
    private static readonly TimeSpan TagsReportInterval = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma", ".ogg", ".opus"
    };

    private CancellationTokenSource? _loading;

    public string Folder { get; private set; } = "";

    public IReadOnlyList<Song> Songs { get; private set; } = [];

    public bool IsLoading { get; private set; }

    /// <summary>Foldernya tidak ada, misalnya karena sudah dihapus atau ada di drive yang dicabut.</summary>
    public bool IsMissing { get; private set; }

    /// <summary>Terjadi saat isi daftarnya berubah, dan saat judul atau artis baru terbaca.</summary>
    public event Action? Changed;

    /// <summary>Membaca ulang isi folder. Lagu yang sudah dikenal tetap memakai objek yang sama.</summary>
    public async Task LoadAsync(string folder)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var known = Songs.ToDictionary(song => song.FilePath);
        if (folder != Folder) Songs = [];
        Folder = folder;
        IsLoading = true;
        Changed?.Invoke();

        var files = await Task.Run(() => FindFiles(folder, loading.Token));
        if (loading != _loading) return;
        Songs = (files ?? []).Select(file => known.GetValueOrDefault(file) ?? new Song(file)).ToList();
        IsMissing = files is null;
        IsLoading = false;
        Changed?.Invoke();

        var sinceReport = Stopwatch.StartNew();
        foreach (var song in Songs.Where(song => !song.HasTags))
        {
            await song.LoadTagsAsync();
            if (loading != _loading) return;
            if (sinceReport.Elapsed < TagsReportInterval) continue;
            Changed?.Invoke();
            sinceReport.Restart();
        }
        Changed?.Invoke();
    }

    private static List<string>? FindFiles(string folder, CancellationToken cancel)
    {
        if (!Directory.Exists(folder)) return null;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = DeepestFolder, IgnoreInaccessible = true
        };
        var files = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                if (cancel.IsCancellationRequested) return files;
                if (Extensions.Contains(Path.GetExtension(file))) files.Add(file);
            }
        }
        catch (IOException e)
        {
            Log.Error("membaca folder musik", e); // Misalnya drive dicabut di tengah jalan; yang sudah ketemu tetap dipakai.
        }
        files.Sort(CompareFiles);
        return files;
    }

    /// <summary>Per folder, lalu menurut nama file, dengan urutan angka seperti di File Explorer.</summary>
    internal static int CompareFiles(string first, string second)
    {
        var byFolder = Native.StrCmpLogicalW(Path.GetDirectoryName(first)!, Path.GetDirectoryName(second)!);
        return byFolder != 0 ? byFolder : Native.StrCmpLogicalW(Path.GetFileName(first), Path.GetFileName(second));
    }
}
