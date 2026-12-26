using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>Satu kolom prakiraan cuaca per jam.</summary>
public sealed record HourForecast(string Time, Geometry Icon, string Temperature, string Description)
{
    public override string ToString() => $"{Time}, {Temperature} {Description}"; // Dibaca oleh pembaca layar.
}

/// <summary>Teks dan ikon yang ditampilkan widget.</summary>
public sealed class WidgetViewModel : INotifyPropertyChanged
{
    private const int HoursShown = 6;
    private const int BusyPercent = 90;

    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    private string _clock = "";
    private string _shortDate = "";
    private string _longDate = "";
    private DateTime _hour;
    private BatteryStatus _battery;
    private SystemStatus _load;
    private MediaState? _media;
    private City? _city;
    private WeatherReport? _weather;
    private bool _weatherFailed;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ---- Jam ----

    public string Clock { get => _clock; private set => Set(ref _clock, value); }

    public string ShortDate { get => _shortDate; private set => Set(ref _shortDate, value); }

    public string LongDate { get => _longDate; private set => Set(ref _longDate, value); }

    public void SetTime(DateTime now)
    {
        Clock = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        ShortDate = now.ToString("ddd, d MMM", Indonesian);
        LongDate = now.ToString("dddd, d MMMM", Indonesian);

        var hour = now.Date.AddHours(now.Hour);
        if (hour == _hour) return;
        _hour = hour;
        Raise(nameof(Hours)); // Jam yang sudah lewat tidak ditampilkan lagi.
    }

    // ---- Baterai ----

    public BatteryStatus Battery
    {
        get => _battery;
        set
        {
            if (!Set(ref _battery, value)) return;
            Raise(nameof(BatteryText));
            Raise(nameof(BatteryDetail));
            Raise(nameof(BatteryGlyph));
        }
    }

    public string BatteryText => Battery.Exists ? $"{Battery.Percent}%" : "";

    public string BatteryDetail => Battery switch
    {
        { Exists: false } => "Baterai tidak terdeteksi",
        { PluggedIn: true, Percent: 100 } => "100%, penuh",
        { PluggedIn: true, Charging: true } => $"{Battery.Percent}%, sedang diisi",
        { PluggedIn: true } => $"{Battery.Percent}%, tersambung ke charger",
        { Remaining: { } remaining } => $"{Battery.Percent}%, sisa {Describe(remaining)}",
        _ => $"{Battery.Percent}%"
    };

    /// <summary>Ikon baterai dari font Segoe Fluent Icons, sesuai isi dan status pengisian.</summary>
    public string BatteryGlyph
    {
        get
        {
            if (!Battery.Exists) return "";
            var level = (int)Math.Round(Battery.Percent / 10.0, MidpointRounding.AwayFromZero);
            var code = Battery.PluggedIn
                ? level switch { 9 => 0xE83E, 10 => 0xEA93, _ => 0xE85A + level }
                : level == 10 ? 0xE83F : 0xE850 + level;
            return ((char)code).ToString();
        }
    }

    // ---- CPU dan RAM ----

    public SystemStatus Load
    {
        get => _load;
        set
        {
            if (!Set(ref _load, value)) return;
            Raise(nameof(CpuText));
            Raise(nameof(IsCpuBusy));
            Raise(nameof(MemoryText));
            Raise(nameof(MemoryDetail));
            Raise(nameof(IsMemoryBusy));
        }
    }

    public string CpuText => $"{Load.Cpu}%";

    public string MemoryText => $"{Load.Memory}%";

    public string MemoryDetail => string.Create(Indonesian, $"{Load.UsedGb:0.0} dari {Load.TotalGb:0.0} GB");

    public bool IsCpuBusy => Load.Cpu >= BusyPercent;

    public bool IsMemoryBusy => Load.Memory >= BusyPercent;

    // ---- Musik ----

    public MediaState? Media
    {
        get => _media;
        set
        {
            if (!Set(ref _media, value)) return;
            Raise(nameof(IsPlaying));
            Raise(nameof(PlayGlyph));
            Raise(nameof(PlayLabel));
        }
    }

    public bool IsPlaying => Media is { IsPlaying: true };

    public string PlayGlyph => IsPlaying ? "\uE769" : "\uE768";

    public string PlayLabel => IsPlaying ? "Jeda" : "Putar";

    // ---- Cuaca ----

    public bool HasWeather => _weather is not null;

    public WeatherPoint? WeatherNow => _weather?.Now;

    public string CityName => _city?.Name ?? "";

    /// <summary>Kota lengkap dengan daerahnya, untuk jendela pengaturan.</summary>
    public string CityDetail => _city?.ToString() ?? "Kota belum dipilih";

    public string Temperature => _weather is null ? "" : Degrees(_weather.Now.Temperature);

    public string WeatherText => _weather is null ? "" : WeatherLook.Describe(_weather.Now.Code);

    public Geometry? WeatherIcon => _weather is null ? null : WeatherLook.Icon(_weather.Now.Code, _weather.Now.IsDay);

    /// <summary>Keterangan pengganti selama data cuacanya belum ada.</summary>
    public string WeatherMessage => _city is null ? "Pilih kota untuk melihat cuaca"
        : _weatherFailed ? "Cuaca belum bisa dimuat, dicoba lagi otomatis"
        : "Memuat cuaca…";

    /// <summary>Keterangan di bawah nama kota pada jendela pengaturan.</summary>
    public string WeatherSummary => _city is null ? "Cari dan pilih kotamu di bawah ini"
        : _weather is null ? WeatherMessage
        : $"Sekarang {Temperature}, {WeatherText.ToLower(Indonesian)}";

    /// <summary>Beberapa jam ke depan, dalam jam laptop supaya cocok dengan jam di widget.</summary>
    public IReadOnlyList<HourForecast> Hours => _weather is null ? [] : _weather.Hours
        .Where(point => point.Time.LocalDateTime > _hour)
        .Take(HoursShown)
        .Select(point => new HourForecast(
            point.Time.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            WeatherLook.Icon(point.Code, point.IsDay),
            Degrees(point.Temperature),
            WeatherLook.Describe(point.Code)))
        .ToList();

    public void SetWeather(City? city, WeatherReport? report, bool failed)
    {
        _city = city;
        _weather = report;
        _weatherFailed = failed;
        foreach (var name in new[]
        {
            nameof(HasWeather), nameof(CityName), nameof(CityDetail), nameof(Temperature),
            nameof(WeatherText), nameof(WeatherIcon), nameof(WeatherMessage), nameof(WeatherSummary), nameof(Hours)
        })
        {
            Raise(name);
        }
    }

    private static string Degrees(double value) => $"{(int)Math.Round(value, MidpointRounding.AwayFromZero)}°";

    private static string Describe(TimeSpan time)
    {
        var hours = (int)time.TotalHours;
        if (hours == 0) return $"{Math.Max(time.Minutes, 1)} menit";
        return time.Minutes == 0 ? $"{hours} jam" : $"{hours} jam {time.Minutes} menit";
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
