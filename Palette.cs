using System.Globalization;
using System.Windows.Media;

namespace Widget;

/// <summary>
/// Menurunkan semua warna tema kustom dari dua warna pilihan pengguna: latar dan aksen. Perbandingan campurannya
/// meniru Dark.xaml dan Light.xaml, lalu digeser seperlunya supaya teks tetap terbaca di warna latar apa pun.
/// </summary>
internal static class Palette
{
    // Kontras minimal menurut WCAG: teks biasa 4,5; bentuk seperti sakelar dan penanda 3.
    private const double ReadableText = 4.5;
    private const double VisibleShape = 3;

    // Teks putih di atas warna aksen dipertahankan sampai batas ini; di bawahnya dipakai teks gelap.
    private const double ReadableWhite = 3.5;

    private const double LightPressed = 0.16;
    private const double DarkPressed = 0.24;

    private static readonly Color Ink = Color.FromRgb(0x1B, 0x1B, 0x1B);

    /// <summary>Membaca "#18233A", dengan atau tanpa tanda pagar; null kalau bukan warna.</summary>
    public static Color? Parse(string? text)
    {
        var digits = text?.Trim().TrimStart('#') ?? "";
        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return null;
        return Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public static string Format(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Apakah latar ini cukup terang sehingga teksnya harus gelap.</summary>
    public static bool IsLight(Color surface) => Contrast(surface, Colors.Black) > Contrast(surface, Colors.White);

    public static IReadOnlyDictionary<string, Color> Create(Color surface, Color accent)
    {
        var light = IsLight(surface);
        var text = !light ? Colors.White : Contrast(surface, Ink) >= ReadableText ? Ink : Colors.Black;
        Color Blend(double share) => Mix(surface, text, share);

        // Latar lainnya dicampur ke arah warna teks. Kalau itu membuat teksnya sulit dibaca, arahnya dibalik.
        var away = light ? Colors.White : Colors.Black;
        var toward = Contrast(Blend(light ? LightPressed : DarkPressed), text) >= ReadableText ? text : away;
        Color Shade(double share) => Mix(surface, toward, share);

        var raised = light ? Mix(surface, Colors.White, 0.6) : Shade(0.055);
        var field = Shade(light ? 0.055 : 0.08);
        var hover = Shade(light ? 0.09 : 0.16);
        var mark = MoveUntil(accent, text, VisibleShape, [surface, raised, field]);
        var onMark = Contrast(mark, Colors.White) >= ReadableWhite ? Colors.White : Ink;
        Color[] behindText = [surface, raised, field, hover];

        return new Dictionary<string, Color>
        {
            ["Surface"] = surface,
            ["Raised"] = raised,
            ["Field"] = field,
            ["Outline"] = Color.FromArgb(light ? (byte)0x33 : (byte)0x2E, text.R, text.G, text.B),
            ["Divider"] = Blend(light ? 0.12 : 0.145),
            ["Hover"] = hover,
            ["Pressed"] = Shade(light ? LightPressed : DarkPressed),
            ["Text"] = text,
            ["Dim"] = MoveUntil(Blend(light ? 0.7 : 0.67), text, ReadableText, behindText),
            ["Faint"] = Blend(light ? 0.43 : 0.37),
            ["Warning"] = MoveUntil(light ? Color.FromRgb(0xB3, 0x26, 0x1E) : Color.FromRgb(0xF0, 0x95, 0x95), text, ReadableText, behindText),
            ["Accent"] = mark,
            ["OnAccent"] = onMark,
            ["CoverBack"] = mark,
            ["CoverIcon"] = onMark
        };
    }

    /// <summary>Menggeser warna sedikit demi sedikit ke arah tujuan sampai cukup kontras di semua latar tersebut.</summary>
    private static Color MoveUntil(Color color, Color target, double contrast, Color[] backgrounds)
    {
        var moved = color;
        for (var share = 0.0; share < 1; share += 0.05)
        {
            moved = Mix(color, target, share);
            if (backgrounds.All(background => Contrast(moved, background) >= contrast)) return moved;
        }
        return target;
    }

    internal static double Contrast(Color a, Color b)
    {
        var (first, second) = (Luminance(a), Luminance(b));
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static Color Mix(Color from, Color to, double share)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * share);
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
