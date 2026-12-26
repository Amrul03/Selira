using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Widget;

/// <summary>Tema yang sedang dipakai: warna semua jendela, bahan badan widgetnya, dan lengkungan sudut di bagian dalamnya.</summary>
internal static class Appearance
{
    /// <summary>File adalah nama berkas warnanya di folder Themes. Tema kustom tidak punya; warnanya dihitung oleh Palette.</summary>
    private sealed record Theme(string? File, Color Surface = default, Color Accent = default);

    private static Theme? _current;

    /// <summary>Terjadi tepat sebelum temanya berganti.</summary>
    public static event Action? Changing;

    /// <summary>Terjadi setelah temanya berganti.</summary>
    public static event Action? Changed;

    public static bool IsLight { get; private set; }

    /// <summary>Yang ada di belakang widget terang. Kosong selama belum diketahui. Hanya berpengaruh pada tema Kaca.</summary>
    public static bool? IsLightBehind { get; set; }

    public static Skin Skin { get; private set; } = new PlainSkin(Application.Current.Resources.MergedDictionaries[0]);

    public static void Apply(Settings settings)
    {
        var resources = Application.Current.Resources;
        var radius = new CornerRadius(Math.Max(3, Math.Round(settings.CornerRadius * 0.6)));
        if (!radius.Equals(resources["InnerRadius"])) resources["InnerRadius"] = radius;

        var theme = ThemeOf(settings.Theme, settings);
        if (theme == _current) return;
        Changing?.Invoke();
        _current = theme;
        var colors = LoadColors(theme);
        Skin = CreateSkin(theme, colors);
        IsLight = Palette.IsLight(((SolidColorBrush)colors["Surface"]).Color);
        colors["TextFont"] = Skin.Font;
        (colors["SectionMargin"], colors["SectionPadding"], colors["SectionLine"]) = Skin.Section;
        colors["SectionBrush"] ??= colors["Divider"];
        // Kamus pertama di App.xaml berisi warna; menggantinya memperbarui semua yang memakai DynamicResource.
        resources.MergedDictionaries[0] = colors;
        Changed?.Invoke();
    }

    /// <summary>Bahan untuk tema tersebut, tanpa memakainya.</summary>
    public static Skin Preview(ThemeChoice choice, Settings settings)
    {
        var theme = ThemeOf(choice, settings);
        return CreateSkin(theme, LoadColors(theme));
    }

    private static Theme ThemeOf(ThemeChoice choice, Settings settings) => choice switch
    {
        ThemeChoice.Custom => new Theme(null, settings.CustomSurfaceColor, settings.CustomAccentColor),
        ThemeChoice.Auto => new Theme(WindowsUsesLight() ? "Light" : "Dark"),
        ThemeChoice.Glass => new Theme(IsLightBehind ?? WindowsUsesLight() ? "GlassLight" : "GlassDark"),
        ThemeChoice.Window => new Theme(DateTime.Now.Hour is >= 6 and < 18 ? "Day" : "Night"),
        _ => new Theme(choice.ToString())
    };

    private static Skin CreateSkin(Theme theme, ResourceDictionary colors) => theme.File switch
    {
        "Book" => new BookSkin(colors),
        "Day" or "Night" => new WindowSkin(colors),
        "GlassLight" or "GlassDark" => new GlassSkin(colors),
        _ => new PlainSkin(colors)
    };

    private static ResourceDictionary LoadColors(Theme theme)
    {
        if (theme.File is not null) return new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{theme.File}.xaml") };
        var colors = new ResourceDictionary();
        foreach (var (name, color) in Palette.Create(theme.Surface, theme.Accent))
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            colors[name] = brush;
        }
        return colors;
    }

    private static bool WindowsUsesLight() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;
}
