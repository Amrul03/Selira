using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Widget.Services;

/// <summary>Menjaga data cuaca kota terpilih tetap baru. Semua keadaan hanya disentuh dari thread UI.</summary>
public sealed class WeatherService
{
    private const long RefreshEveryMs = 30 * 60_000;
    private const long FirstRetryMs = 15_000;
    private const long LongestRetryMs = 2 * 60_000;
    private const long MaxAgeMs = 3 * 60 * 60_000;

    private City? _city;
    private CancellationTokenSource? _loading;
    private long _loadedAt;
    private long _nextLoadAt;
    private int _failures;

    /// <summary>Kota yang ditampilkan. Kosong berarti cuaca tidak dimuat sama sekali.</summary>
    public City? City
    {
        get => _city;
        set
        {
            if (_city == value) return;
            _city = value;
            _loading?.Cancel();
            _loading = null;
            _nextLoadAt = 0;
            _failures = 0;
            Report = null;
            Changed?.Invoke();
            Tick();
        }
    }

    public WeatherReport? Report { get; private set; }

    /// <summary>Percobaan terakhir gagal, misalnya karena tidak ada internet.</summary>
    public bool HasFailed => _failures > 0;

    public event Action? Changed;

    /// <summary>Dipanggil tiap detik; memuat ulang kalau sudah waktunya dan membuang data yang terlalu lama.</summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        if (Report is not null && now - _loadedAt > MaxAgeMs)
        {
            Report = null;
            Changed?.Invoke();
        }
        if (_city is not null && _loading is null && now >= _nextLoadAt) _ = LoadAsync(_city);
    }

    private async Task LoadAsync(City city)
    {
        var cancel = _loading = new CancellationTokenSource();
        try
        {
            var report = await OpenMeteo.GetWeatherAsync(city, cancel.Token);
            if (_loading != cancel) return; // Kotanya sudah diganti.
            Report = report;
            _failures = 0;
            _loadedAt = Environment.TickCount64;
            _nextLoadAt = _loadedAt + RefreshEveryMs;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            if (_loading != cancel) return;
            // Tidak ada internet itu biasa, misalnya sesaat setelah laptop dinyalakan, jadi cukup dicatat sekali.
            if (_failures++ == 0) Log.Error("memuat cuaca", e);
            _nextLoadAt = Environment.TickCount64 + RetryDelay(_failures);
        }
        _loading = null;
        Changed?.Invoke();
    }

    /// <summary>15 detik, 30 detik, 1 menit, dan seterusnya sampai 2 menit.</summary>
    public static long RetryDelay(int failures) => Math.Min(FirstRetryMs << Math.Min(failures - 1, 10), LongestRetryMs);
}
