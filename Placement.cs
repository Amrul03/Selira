using System.Windows;

namespace Widget;

/// <summary>
/// Posisi widget, disimpan relatif terhadap layar supaya tetap pas saat resolusi atau skala berubah.
/// CenterRatio 0.5 = tengah layar; Offset = jarak dari tepi atas (atau dari tepi bawah bila FromBottom).
/// </summary>
public sealed record Position(double CenterRatio = 0.5, bool FromBottom = false, double Offset = Placement.Margin, string? Monitor = null);

/// <summary>Hitungan letak widget. Semua nilai dalam DIP, relatif terhadap pojok kiri atas area kerja.</summary>
public static class Placement
{
    /// <summary>Jarak minimal dari tepi layar.</summary>
    public const double Margin = 10;

    private const double SnapDistance = 24;

    // Di bawah, taskbar yang tersembunyi baru muncul kalau kursor menyentuh tepi layar, jadi tepinya tidak boleh tertutup.
    private const double BarGapBelow = 4;

    /// <summary>
    /// Kotak berukuran <paramref name="size"/> untuk posisi tersebut. Widget melebar dari tengahnya, tumbuh ke bawah
    /// (atau ke atas bila menempel di bawah), dan digeser seperlunya supaya tidak keluar layar.
    /// </summary>
    public static Rect Fit(Size size, Size area, Position position)
    {
        var left = area.Width * position.CenterRatio - size.Width / 2;
        var top = position.FromBottom ? area.Height - position.Offset - size.Height : position.Offset;
        return new Rect(Clamp(left, area.Width - size.Width), Clamp(top, area.Height - size.Height), size.Width, size.Height);
    }

    /// <summary>
    /// Kotak untuk widget yang sedang mengecil, di tengah tempat tampilan berukuran <paramref name="view"/>. Kalau widgetnya
    /// berada di tepi atas atau bawah, garisnya menempel ke tepi itu, dengan sisa tempat setinggi <paramref name="below"/>
    /// untuk yang menggantung di bawahnya.
    /// </summary>
    public static Rect FitBar(Size bar, double below, Size view, Size area, Position position)
    {
        var home = Fit(view, area, position);
        var isAtEdge = position.Offset <= Margin;
        var top = position.FromBottom
            ? (isAtEdge ? area.Height - BarGapBelow : home.Bottom) - below - bar.Height
            : isAtEdge ? 0 : home.Top;
        return new Rect(home.Left + (home.Width - bar.Width) / 2, top, bar.Width, bar.Height);
    }

    /// <summary>
    /// Celah di antara widget yang terbuka dan tempat garisnya, kalau widgetnya berada di tepi atas atau bawah. Tingginya 0
    /// kalau tidak ada.
    /// </summary>
    public static (double Top, double Height) EdgeGap(Rect widget, Size area, Position position)
    {
        if (position.Offset > Margin) return default;
        return position.FromBottom
            ? (widget.Bottom, Math.Max(0, area.Height - BarGapBelow - widget.Bottom))
            : (0, Math.Max(0, widget.Top));
    }

    /// <summary>
    /// Kebalikan dari Fit: posisi yang perlu disimpan setelah widget digeser ke <paramref name="rect"/>. Kalau sudah dekat
    /// tepi atas atau bawah, widget ditarik ke tepi itu.
    /// </summary>
    public static Position FromRect(Rect rect, Size area, string? monitor)
    {
        var left = Clamp(rect.Left, area.Width - rect.Width);
        var top = Clamp(rect.Top, area.Height - rect.Height);
        var fromBottom = top + rect.Height / 2 > area.Height / 2;
        var offset = fromBottom ? area.Height - top - rect.Height : top;
        return new Position((left + rect.Width / 2) / area.Width, fromBottom, offset < SnapDistance ? Margin : offset, monitor);
    }

    private static double Clamp(double value, double max) => Math.Max(Margin, Math.Min(value, max - Margin));
}
