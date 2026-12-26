using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>Keadaan badan widget pada satu saat. Titik (0, 0) adalah pojok kiri atas badannya.</summary>
internal sealed class ShellPose
{
    public Size Size;
    public CornerRadius Corners;
    public double Pixel = 1;        // Lebar satu piksel layar, dalam DIP.
    public double Openness = 1;     // 0 selama mengecil, 1 selama terbuka.
    public bool IsAtBottom;         // Berada di bagian bawah layar, jadi tumbuh ke atas.
    public GlassPainter? Glass;     // Hanya ada untuk bahan yang tembus pandang.
    public (int X, int Y) At;       // Letak badannya di layar, dalam piksel. Hanya diisi untuk bahan yang tembus pandang.
    public double HangLength;       // Panjang hiasan yang keluar dari badannya.
    public double HangAt = 0.5;     // Letak hiasannya: 0 di kiri, 1 di kanan.
    public double Swing;            // Kemiringan hiasannya, dalam derajat.
    public double Curtain;          // 1 tertutup, 0 terbuka.
    public double Turn = 1;         // Halaman yang sedang dibalik: 0 baru mulai, 1 selesai.
    public double Playing;          // 1 selama ada lagu yang diputar.
    public double Glow;             // 1 selama disentuh kursor.
    public WeatherPainter? Sky;     // Langit menurut cuacanya, kalau cuacanya diketahui.
    public double SkyTime;
    public double SkyFlow;
}

/// <summary>
/// Bahan badan widget menurut temanya. Setiap bahan menggambar badannya sendiri, dan menentukan bentuknya selama mengecil,
/// bingkai di sekeliling isinya, dan hiasannya.
/// </summary>
internal abstract class Skin(ResourceDictionary colors)
{
    /// <summary>Tempat tambahan yang cukup untuk bingkai dan hiasan terbuka dari bahan apa pun.</summary>
    public static readonly Size Room = new(30, 20);

    private static readonly FontFamily UsualFont = new("Segoe UI Variable Text, Segoe UI");

    public virtual FontFamily Font => UsualFont;

    /// <summary>Bingkai di sekeliling isi widget selama terbuka.</summary>
    public virtual Thickness Frame => default;

    /// <summary>Ukuran badannya selama mengecil, dan saat disentuh kursor.</summary>
    public virtual (Size Resting, Size Touched) Bar => (new Size(120, 6), new Size(150, 11));

    /// <summary>Panjang hiasannya selama mengecil, saat disentuh kursor, dan selama terbuka.</summary>
    public virtual (double Resting, double Touched, double Open) Hang => default;

    /// <summary>Hiasannya selalu ke bawah. Kalau tidak, hiasannya ke atas selama widgetnya di bagian bawah layar.</summary>
    public virtual bool HangsDown => false;

    /// <summary>Tambahan pantulan waktu badannya berubah ukuran, untuk bahan yang lentur.</summary>
    public virtual double Bounce => 0;

    /// <summary>Bahannya memperlihatkan yang ada di belakang widget.</summary>
    public virtual bool IsSeeThrough => false;

    /// <summary>Letak dan tebal garis pemisah di antara bagian-bagian panel.</summary>
    public virtual (Thickness Margin, Thickness Padding, Thickness Line) Section => (new Thickness(18, 0, 18, 0), default, new Thickness(0, 1, 0, 0));

    /// <summary>Tempat suasana cuacanya digambar.</summary>
    public virtual SceneBack Scene => new(Palette.IsLight(((SolidColorBrush)Paint("Surface")).Color));

    public abstract void DrawBehind(DrawingContext drawing, ShellPose pose);

    public abstract void DrawInFront(DrawingContext drawing, ShellPose pose);

    public Brush Paint(string name) => (Brush)colors[name];

    // ---- Alat gambar ----

    /// <summary>Hampir tidak terlihat, tetapi tidak sepenuhnya transparan, supaya tetap terkena kursor.</summary>
    protected static readonly Brush Touchable = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));

    protected static double Between(double from, double to, double share) => from + (to - from) * share;

    /// <summary>Tebal yang pas dengan piksel layar, supaya garisnya tajam.</summary>
    protected static double Sharp(double thickness, ShellPose pose) => Math.Max(1, Math.Round(thickness / pose.Pixel)) * pose.Pixel;

    protected static CornerRadius Shrink(CornerRadius corners, double by) => new(
        Math.Max(0, corners.TopLeft - by), Math.Max(0, corners.TopRight - by), Math.Max(0, corners.BottomRight - by), Math.Max(0, corners.BottomLeft - by));

    /// <summary>Kotak itu setelah dikurangi tepinya; kosong kalau tidak ada yang tersisa.</summary>
    protected static Rect Inside(Rect rect, double left, double top, double right, double bottom) => new(
        rect.Left + left, rect.Top + top, Math.Max(0, rect.Width - left - right), Math.Max(0, rect.Height - top - bottom));

    protected static Geometry Rounded(Rect rect, CornerRadius corners)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(rect.Left + corners.TopLeft, rect.Top), isFilled: true, isClosed: true);
            path.LineTo(new Point(rect.Right - corners.TopRight, rect.Top), isStroked: true, isSmoothJoin: false);
            Turn(corners.TopRight, rect.Right, rect.Top + corners.TopRight);
            path.LineTo(new Point(rect.Right, rect.Bottom - corners.BottomRight), isStroked: true, isSmoothJoin: false);
            Turn(corners.BottomRight, rect.Right - corners.BottomRight, rect.Bottom);
            path.LineTo(new Point(rect.Left + corners.BottomLeft, rect.Bottom), isStroked: true, isSmoothJoin: false);
            Turn(corners.BottomLeft, rect.Left, rect.Bottom - corners.BottomLeft);
            path.LineTo(new Point(rect.Left, rect.Top + corners.TopLeft), isStroked: true, isSmoothJoin: false);
            Turn(corners.TopLeft, rect.Left + corners.TopLeft, rect.Top);

            void Turn(double radius, double x, double y)
            {
                if (radius > 0) path.ArcTo(new Point(x, y), new Size(radius, radius), 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }
        }
        return Frozen(geometry);
    }

    /// <summary>Garis di tepi dalam kotaknya.</summary>
    protected static void DrawEdge(DrawingContext drawing, Brush brush, double thickness, Rect rect, CornerRadius corners)
    {
        var half = thickness / 2;
        drawing.DrawGeometry(null, new Pen(brush, thickness), Rounded(Inside(rect, half, half, half, half), Shrink(corners, half)));
    }

    /// <summary>Gradasi di antara dua titik, tanpa bergantung pada ukuran yang diwarnai.</summary>
    protected static LinearGradientBrush Blend(Point from, Point to, params (Color Color, double At)[] stops)
    {
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = from, EndPoint = to };
        foreach (var (color, at) in stops) brush.GradientStops.Add(new GradientStop(color, at));
        return brush;
    }

    protected static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }
}

/// <summary>Satu warna rata, untuk tema gelap, terang, dan kustom.</summary>
internal sealed class PlainSkin(ResourceDictionary colors) : Skin(colors)
{
    public override void DrawBehind(DrawingContext drawing, ShellPose pose)
    {
        var body = Rounded(new Rect(pose.Size), pose.Corners);
        drawing.DrawGeometry(Paint("Surface"), null, body);
        if (pose.Openness >= 1) return;
        // Warna aksen selama mengecil, supaya garisnya tetap terlihat di latar apa pun. Lebih terang kalau ada lagu.
        drawing.PushOpacity((1 - pose.Openness) * Between(0.45, 1, pose.Playing));
        drawing.DrawGeometry(Paint("Accent"), null, body);
        drawing.Pop();
    }

    public override void DrawInFront(DrawingContext drawing, ShellPose pose)
    {
        var line = Sharp(1, pose);
        DrawEdge(drawing, Paint("Outline"), line, new Rect(pose.Size), pose.Corners);
        if (pose.Glow <= 0) return;
        drawing.PushOpacity(pose.Glow);
        DrawEdge(drawing, Paint("Accent"), line, new Rect(pose.Size), pose.Corners);
        drawing.Pop();
    }
}
