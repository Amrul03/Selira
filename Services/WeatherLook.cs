using System.Windows.Media;

namespace Widget.Services;

/// <summary>Isi langit untuk satu cuaca, masing-masing dari 0 (tidak ada) sampai 1.</summary>
public readonly record struct SkyMix(double Cloud, double Rain = 0, double Snow = 0, double Fog = 0, bool HasThunder = false);

/// <summary>Nama dan gambar untuk kode cuaca WMO.</summary>
public static class WeatherLook
{
    // Garis pada kotak 24 x 24, digambar dengan ujung membulat supaya serasi dengan ikon Windows.
    private const string Cloud = "M7.2,15.5 H17 A4,4 0 0 0 17.7,7.56 A5.9,5.9 0 0 0 6.3,8.1 A3.75,3.75 0 0 0 7.2,15.5 Z ";
    private const string SmallCloud = "M9.6,19.8 H17.4 A3.5,3.5 0 0 0 18,12.85 A5,5 0 0 0 8.5,13.5 A3.2,3.2 0 0 0 9.6,19.8 Z ";

    private static readonly Geometry Sun = Draw(
        "M16.2,12 A4.2,4.2 0 1 1 7.8,12 A4.2,4.2 0 1 1 16.2,12 Z M12,2.8 V4.8 M12,19.2 V21.2 M2.8,12 H4.8 M19.2,12 H21.2 " +
        "M5.5,5.5 L6.9,6.9 M17.1,17.1 L18.5,18.5 M5.5,18.5 L6.9,17.1 M17.1,6.9 L18.5,5.5");

    private static readonly Geometry Moon = Draw("M20,14.2 A8.3,8.3 0 1 1 9.8,4 A7.4,7.4 0 0 0 20,14.2 Z");

    private static readonly Geometry CloudySun = Draw(SmallCloud +
        "M6.7,11.7 A3.4,3.4 0 1 1 11.8,7.55 M2,8.9 H3.5 M4,4.2 L5,5.2 M8.7,2.2 V3.7 M13.4,4.2 L12.4,5.2");

    private static readonly Geometry CloudyMoon = Draw(SmallCloud + "M21.2,6.7 A3.2,3.2 0 1 1 17.1,2.6 A3.1,3.1 0 0 0 21.2,6.7 Z");

    private static readonly Geometry Overcast = Draw(
        "M7.2,18.5 H17 A4,4 0 0 0 17.7,10.56 A5.9,5.9 0 0 0 6.3,11.1 A3.75,3.75 0 0 0 7.2,18.5 Z");

    private static readonly Geometry Fog = Draw(
        "M6.2,14 A3.6,3.6 0 0 1 6.3,7.1 A5.9,5.9 0 0 1 17.7,6.56 A3.9,3.9 0 0 1 18.4,14 M4.5,17.4 H19.5 M7.5,20.6 H16.5");

    private static readonly Geometry Drizzle = Draw(Cloud + "M8.6,18.6 V18.9 M12.2,20.8 V21.1 M15.8,18.6 V18.9");

    private static readonly Geometry Rain = Draw(Cloud + "M8.9,18.3 L7.9,21.3 M12.7,18.3 L11.7,21.3 M16.5,18.3 L15.5,21.3");

    private static readonly Geometry Snow = Draw(Cloud +
        "M8.8,18.2 V21.4 M7.4,19 L10.2,20.6 M7.4,20.6 L10.2,19 M15.4,18.2 V21.4 M14,19 L16.8,20.6 M14,20.6 L16.8,19");

    private static readonly Geometry Thunder = Draw(
        "M8.8,15.5 H7.2 A3.75,3.75 0 0 1 6.3,8.1 A5.9,5.9 0 0 1 17.7,7.56 A4,4 0 0 1 17,15.5 H16 " +
        "M13,11.8 L10.2,16.6 H13.8 L11.2,21.3");

    public static string Describe(int code) => code switch
    {
        0 => "Cerah",
        1 => "Umumnya cerah",
        2 => "Cerah berawan",
        3 => "Berawan",
        45 or 48 => "Kabut",
        51 or 53 or 55 => "Gerimis",
        56 or 57 => "Gerimis beku",
        61 or 80 => "Hujan ringan",
        63 or 81 => "Hujan sedang",
        65 or 82 => "Hujan lebat",
        66 or 67 => "Hujan beku",
        71 or 85 => "Salju ringan",
        73 or 77 => "Salju",
        75 or 86 => "Salju lebat",
        95 => "Hujan petir",
        96 or 99 => "Hujan petir dan es",
        _ => ""
    };

    public static SkyMix MixOf(int code) => code switch
    {
        0 => new SkyMix(0),
        1 => new SkyMix(0.2),
        2 => new SkyMix(0.5),
        45 or 48 => new SkyMix(0.65, Fog: 1),
        51 or 56 => new SkyMix(0.75, Rain: 0.15),
        53 => new SkyMix(0.8, Rain: 0.2),
        55 or 57 => new SkyMix(0.8, Rain: 0.28),
        61 or 66 or 80 => new SkyMix(0.9, Rain: 0.45),
        63 or 81 => new SkyMix(0.95, Rain: 0.7),
        65 or 67 or 82 => new SkyMix(1, Rain: 1),
        71 or 85 => new SkyMix(0.75, Snow: 0.4),
        73 or 77 => new SkyMix(0.85, Snow: 0.7),
        75 or 86 => new SkyMix(1, Snow: 1),
        95 => new SkyMix(1, Rain: 0.85, HasThunder: true),
        96 or 99 => new SkyMix(1, Rain: 1, HasThunder: true),
        _ => new SkyMix(1)
    };

    /// <summary>Perubahannya terasa di luar rumah, misalnya mulai hujan. Bertambahnya awan tidak dihitung.</summary>
    public static bool IsNews(int before, int now) => KindOf(before) != KindOf(now);

    /// <summary>Kalimat singkat untuk cuaca yang baru berubah.</summary>
    public static string DescribeChange(int before, int now) => KindOf(before) is Kind.Rain or Kind.Thunder && KindOf(now) == Kind.Dry
        ? "Hujan sudah reda"
        : $"Sekarang {Describe(now).ToLowerInvariant()}";

    private enum Kind { Dry, Fog, Rain, Snow, Thunder }

    private static Kind KindOf(int code) => code switch
    {
        45 or 48 => Kind.Fog,
        >= 51 and <= 67 or >= 80 and <= 82 => Kind.Rain,
        >= 71 and <= 77 or 85 or 86 => Kind.Snow,
        >= 95 => Kind.Thunder,
        _ => Kind.Dry
    };

    public static Geometry Icon(int code, bool isDay) => code switch
    {
        0 or 1 => isDay ? Sun : Moon,
        2 => isDay ? CloudySun : CloudyMoon,
        45 or 48 => Fog,
        51 or 53 or 55 or 56 or 57 => Drizzle,
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => Rain,
        71 or 73 or 75 or 77 or 85 or 86 => Snow,
        95 or 96 or 99 => Thunder,
        _ => Overcast
    };

    private static Geometry Draw(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
