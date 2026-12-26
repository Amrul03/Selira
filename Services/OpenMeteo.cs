using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Widget.Services;

/// <summary>Kota yang dipilih pengguna. Region (daerah dan negara) membedakan kota yang namanya sama.</summary>
public sealed record City(string Name, string Region, double Latitude, double Longitude)
{
    public override string ToString() => Region.Length > 0 ? $"{Name}, {Region}" : Name;
}

/// <summary>Cuaca pada satu waktu. Code adalah kode cuaca WMO.</summary>
public sealed record WeatherPoint(DateTimeOffset Time, double Temperature, int Code, bool IsDay);

/// <summary>Cuaca sekarang dan prakiraan per jam, mulai dari jam yang sedang berjalan.</summary>
public sealed record WeatherReport(WeatherPoint Now, IReadOnlyList<WeatherPoint> Hours);

/// <summary>Cuaca dan pencarian kota dari Open-Meteo.com: gratis untuk pemakaian pribadi dan tanpa API key.</summary>
public static class OpenMeteo
{
    private const int ForecastHours = 12;
    private const int MaxCities = 6;
    private const int MaxHomeCities = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Widget/0.2");
        return client;
    });

    public static async Task<WeatherReport> GetWeatherAsync(City city, CancellationToken cancel)
    {
        // Yang dikirim hanya koordinat kota, dibulatkan ke sekitar 1 km.
        var url = string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={city.Latitude:0.00}&longitude={city.Longitude:0.00}" +
            $"&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day" +
            $"&forecast_hours={ForecastHours}&timeformat=unixtime");
        return ParseWeather(await GetAsync(url, cancel));
    }

    /// <summary>Mencari kota. Kota di negara pengguna (kode dua huruf, misalnya "ID") didahulukan.</summary>
    public static async Task<IReadOnlyList<City>> FindCitiesAsync(string name, string? homeCountry, CancellationToken cancel)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count={MaxCities}&language=id";
        if (string.IsNullOrEmpty(homeCountry)) return ParseCities(await GetAsync(url, cancel));

        var replies = await Task.WhenAll(
            GetAsync($"{url}&countryCode={homeCountry}", cancel),
            GetAsync(url, cancel));
        return MergeCities(ParseCities(replies[0]), ParseCities(replies[1]));
    }

    public static IReadOnlyList<City> MergeCities(IReadOnlyList<City> home, IReadOnlyList<City> world) =>
        home.Take(MaxHomeCities).Concat(world).Concat(home).Distinct().Take(MaxCities).ToList();

    /// <summary>Dijalankan di luar thread UI, karena menyiapkan koneksi pertama cukup berat.</summary>
    private static Task<string> GetAsync(string url, CancellationToken cancel) =>
        Task.Run(() => Http.Value.GetStringAsync(url, cancel), cancel);

    public static WeatherReport ParseWeather(string json)
    {
        var reply = JsonSerializer.Deserialize<ForecastReply>(json, Json);
        if (reply?.Current is not { Temperature: { } temperature, Code: { } code } current) throw new JsonException("Data cuaca tidak lengkap.");

        var hours = new List<WeatherPoint>();
        if (reply.Hourly is { Time: { } times, Temperature: { } temperatures, Code: { } codes, IsDay: { } days })
        {
            var count = new[] { times.Length, temperatures.Length, codes.Length, days.Length }.Min();
            for (var i = 0; i < count; i++)
            {
                // Sebagian jam bisa kosong; lewati saja.
                if (temperatures[i] is { } hourTemperature && codes[i] is { } hourCode)
                {
                    hours.Add(new WeatherPoint(DateTimeOffset.FromUnixTimeSeconds(times[i]), hourTemperature, hourCode, days[i] != 0));
                }
            }
        }
        return new WeatherReport(new WeatherPoint(DateTimeOffset.FromUnixTimeSeconds(current.Time), temperature, code, current.IsDay != 0), hours);
    }

    public static IReadOnlyList<City> ParseCities(string json)
    {
        var results = JsonSerializer.Deserialize<SearchReply>(json, Json)?.Results ?? []; // Tidak ada kalau kotanya tidak ditemukan.
        return results
            .Where(place => !string.IsNullOrWhiteSpace(place.Name))
            .Select(place => new City(place.Name!, Describe(place), place.Latitude, place.Longitude))
            .ToList();
    }

    private static string Describe(Place place)
    {
        // "Kota Bandung" berada di "Kotamadya Bandung"; menyebut keduanya tidak menambah informasi.
        var parts = new[] { place.Admin2, place.Admin1, place.Country };
        return string.Join(", ", parts.Where(part => !string.IsNullOrWhiteSpace(part) && Bare(part) != Bare(place.Name!)).Distinct());
    }

    private static string Bare(string name) => name.Replace("Kotamadya ", "").Replace("Kabupaten ", "").Replace("Kota ", "");

    private sealed record ForecastReply(CurrentData? Current, HourlyData? Hourly);

    private sealed record CurrentData(
        long Time,
        [property: JsonPropertyName("temperature_2m")] double? Temperature,
        [property: JsonPropertyName("weather_code")] int? Code,
        [property: JsonPropertyName("is_day")] int? IsDay);

    private sealed record HourlyData(
        long[]? Time,
        [property: JsonPropertyName("temperature_2m")] double?[]? Temperature,
        [property: JsonPropertyName("weather_code")] int?[]? Code,
        [property: JsonPropertyName("is_day")] int?[]? IsDay);

    private sealed record SearchReply(Place[]? Results);

    private sealed record Place(string? Name, string? Admin1, string? Admin2, string? Country, double Latitude, double Longitude);
}
