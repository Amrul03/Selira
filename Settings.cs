using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>
/// Auto mengikuti mode gelap atau terang di Windows. Window mengikuti siang dan malam, dan Glass mengikuti terang gelapnya
/// yang ada di belakang widget. Custom memakai CustomSurface dan CustomAccent.
/// </summary>
public enum ThemeChoice { Dark, Light, Auto, Custom, Book, Window, Glass }

/// <summary>Pengaturan yang disimpan di %APPDATA%\Widget\settings.json.</summary>
public sealed class Settings
{
    public const double MaxCornerRadius = 22;

    private const string DefaultSurface = "#18233A";
    private const string DefaultAccent = "#2FB8A6";

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Widget");

    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;

    /// <summary>Warna latar tema kustom, misalnya "#18233A". Warna lainnya diturunkan dari sini dan dari warna aksen.</summary>
    public string CustomSurface { get; set; } = DefaultSurface;

    public string CustomAccent { get; set; } = DefaultAccent;

    [JsonIgnore]
    public Color CustomSurfaceColor => Palette.Parse(CustomSurface) ?? Palette.Parse(DefaultSurface)!.Value;

    [JsonIgnore]
    public Color CustomAccentColor => Palette.Parse(CustomAccent) ?? Palette.Parse(DefaultAccent)!.Value;

    /// <summary>Lengkungan sudut dalam piksel.</summary>
    public double CornerRadius { get; set; } = 10;

    /// <summary>Mengecil menjadi garis tipis selama tidak dipakai.</summary>
    public bool AutoMinimize { get; set; } = true;

    /// <summary>Selama mengecil, tampil beberapa detik saat ada yang berubah, misalnya lagunya berganti.</summary>
    public bool PeekOnChange { get; set; } = true;

    public bool ShowWeather { get; set; } = true;

    /// <summary>Hujan, awan, cahaya matahari, dan lainnya bergerak di belakang isi widget sesuai cuacanya.</summary>
    public bool ShowWeatherEffects { get; set; } = true;

    public bool ShowTasks { get; set; } = true;

    /// <summary>Membunyikan suara pengingat bawaan Windows saat waktunya tiba.</summary>
    public bool ReminderSound { get; set; } = true;

    /// <summary>Halaman yang terakhir dibuka di tempat cuaca dan tugas.</summary>
    public InfoPage InfoPage { get; set; }

    public bool ShowMusic { get; set; } = true;

    /// <summary>Mencari dan menampilkan lirik lagu yang sedang diputar.</summary>
    public bool ShowLyrics { get; set; } = true;

    /// <summary>Lirik langsung terbuka bersama panelnya, sesuai pilihan terakhir pengguna.</summary>
    public bool LyricsOpen { get; set; } = true;

    /// <summary>Koreksi waktu lirik dalam milidetik untuk setiap pemutar; positif berarti liriknya tampil lebih cepat.</summary>
    public Dictionary<string, int> LyricsOffsets { get; set; } = [];

    public bool ShowSystem { get; set; } = true;

    public bool ShowBattery { get; set; } = true;

    /// <summary>Folder lagu untuk pemutar lokal; kosong berarti folder Music bawaan Windows.</summary>
    public string? MusicFolder { get; set; }

    [JsonIgnore]
    public string MusicFolderPath => MusicFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

    /// <summary>Nama foldernya saja; untuk seluruh drive tetap seperti "D:\".</summary>
    [JsonIgnore]
    public string MusicFolderName => new DirectoryInfo(MusicFolderPath).Name;

    public bool ShuffleMusic { get; set; }

    /// <summary>Kota untuk cuaca; kosong sampai pengguna memilihnya.</summary>
    public City? City { get; set; }

    public Position Position { get; set; } = new();

    /// <summary>Terjadi setelah Update.</summary>
    public event Action? Changed;

    /// <summary>Membaca pengaturan. Berkas dibuat saat pertama kali jalan supaya bisa diedit.</summary>
    public static Settings Load()
    {
        if (File.Exists(FilePath)) return Read() ?? new Settings();
        var defaults = new Settings();
        JsonFile.Write(FilePath, defaults);
        return defaults;
    }

    /// <summary>Menerapkan satu perubahan dan menyimpannya, tanpa menimpa isi lain yang mungkin baru diedit di berkasnya.</summary>
    public void Update(Action<Settings> change)
    {
        change(this);
        var saved = File.Exists(FilePath) ? Read() : this;
        if (saved is null)
        {
            JsonFile.SetAside(FilePath);
            saved = this;
        }
        if (saved != this) change(saved);
        JsonFile.Write(FilePath, saved);
        Changed?.Invoke();
    }

    private static Settings? Read()
    {
        if (JsonFile.Read<Settings>(FilePath) is not { } settings) return null;
        settings.CornerRadius = Math.Clamp(settings.CornerRadius, 0, MaxCornerRadius);
        var position = settings.Position ?? new Position();
        settings.Position = position with
        {
            CenterRatio = Math.Clamp(position.CenterRatio, 0, 1),
            Offset = Math.Max(position.Offset, 0)
        };
        if (!Path.IsPathFullyQualified(settings.MusicFolder ?? "")) settings.MusicFolder = null;
        settings.LyricsOffsets = (settings.LyricsOffsets ?? []).ToDictionary(
            one => one.Key, one => Math.Clamp(one.Value, -LyricsService.MostOffsetMs, LyricsService.MostOffsetMs));
        if (settings.City is { } city)
        {
            var isValid = !string.IsNullOrWhiteSpace(city.Name) && Math.Abs(city.Latitude) <= 90 && Math.Abs(city.Longitude) <= 180;
            settings.City = isValid ? city with { Region = city.Region ?? "" } : null;
        }
        return settings;
    }
}
