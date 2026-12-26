using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Widget;

/// <summary>
/// Buku bersampul kulit yang terbuka di satu halaman, dengan pita pembatas. Selama mengecil yang tersisa hanya bukunya yang
/// tertutup dilihat dari atas, dan pitanya.
/// </summary>
internal sealed class BookSkin(ResourceDictionary colors) : Skin(colors)
{
    private const double Spine = 3;
    private const double RibbonWidth = 20;
    private const double TailWidth = 13; // Ujung pita yang masih terlihat selama bukunya terbuka.

    private static readonly FontFamily Serif = new("Sitka Text, Cambria, Georgia");
    private static readonly Typeface Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush Grain = CreateGrain();

    public override FontFamily Font => Serif;
    public override Thickness Frame => new(10, 1, 7, 5);
    public override (Size, Size) Bar => (new Size(48, 8), new Size(58, 9));
    public override (double, double, double) Hang => (28, 40, 9);

    public override void DrawBehind(DrawingContext drawing, ShellPose pose)
    {
        DrawRibbon(drawing, pose);
        if (pose.Openness < 1) DrawClosedBook(drawing, pose);
        if (pose.Openness <= 0) return;
        drawing.PushOpacity(pose.Openness);
        DrawPage(drawing, pose);
        drawing.Pop();
    }

    public override void DrawInFront(DrawingContext drawing, ShellPose pose)
    {
        if (pose.Turn < 1 && pose.Openness > 0) DrawTurningPage(drawing, pose);
        if (pose.Glow <= 0) return;
        drawing.PushOpacity(pose.Glow);
        DrawEdge(drawing, Paint("LitLeather"), Sharp(1, pose), new Rect(pose.Size), pose.Corners);
        drawing.Pop();
    }

    private void DrawClosedBook(DrawingContext drawing, ShellPose pose)
    {
        var book = new Rect(pose.Size);
        var cover = Sharp(2, pose);
        drawing.PushClip(Rounded(book, pose.Corners));
        drawing.DrawRectangle(Paint("Leather"), null, book);
        var pages = Inside(book, Spine, cover, Sharp(1, pose), cover);
        drawing.DrawRectangle(Paint("PageEdge"), null, pages);
        for (var y = pages.Top + 2 * pose.Pixel; y < pages.Bottom - pose.Pixel / 2; y += 2 * pose.Pixel)
        {
            drawing.DrawRectangle(Paint("PageLine"), null, new Rect(pages.Left, y, pages.Width, pose.Pixel));
        }
        drawing.Pop();
    }

    private void DrawPage(DrawingContext drawing, ShellPose pose)
    {
        var book = new Rect(pose.Size);
        var pixel = pose.Pixel;
        var cover = Sharp(1, pose);
        drawing.DrawGeometry(Paint("Leather"), null, Rounded(book, pose.Corners));

        // Tumpukan halaman di bawahnya terlihat di sisi kanan dan bawah.
        var pages = Inside(book, Spine, cover, 2 * cover, 2 * cover);
        var corners = Shrink(pose.Corners, cover);
        for (var i = 0; i < 4; i++)
        {
            var sheet = Inside(pages, 0, 0, i * pixel, i * pixel);
            drawing.DrawGeometry(Paint(i % 2 == 0 ? "PageLine" : "PageEdge"), null, Rounded(sheet, corners));
        }

        var page = Inside(pages, 0, 0, 4 * pixel, 4 * pixel);
        var paper = Rounded(page, corners);
        drawing.DrawGeometry(Paint("Paper"), null, paper);
        drawing.DrawGeometry(Grain, null, paper);
        // Halamannya melengkung masuk ke jilidan di kiri.
        var shade = Color.FromRgb(0x4A, 0x30, 0x16);
        drawing.DrawGeometry(Blend(new Point(page.Left, 0), new Point(page.Left + 26, 0),
            (Color.FromArgb(120, shade.R, shade.G, shade.B), 0), (Color.FromArgb(40, shade.R, shade.G, shade.B), 0.32), (Color.FromArgb(0, shade.R, shade.G, shade.B), 1)), null, paper);
    }

    /// <summary>Bayangan halaman yang dibalik, menyapu dari kanan ke jilidannya.</summary>
    private static void DrawTurningPage(DrawingContext drawing, ShellPose pose)
    {
        var page = Inside(new Rect(pose.Size), Spine, 1, 6, 5);
        if (page.Width <= 0 || page.Height <= 0) return;
        var width = Math.Min(150, page.Width * 0.45);
        var fold = Between(page.Right, page.Left - width, pose.Turn);
        var strength = pose.Openness * Math.Min(1, 4 * (1 - pose.Turn));
        Color Tone(byte alpha, byte r, byte g, byte b) => Color.FromArgb((byte)(alpha * strength), r, g, b);

        drawing.PushClip(Frozen(new RectangleGeometry(page)));
        // Sisi halaman yang terangkat: gelap di lipatannya, lalu terang di punggung lengkungnya.
        drawing.DrawRectangle(Blend(new Point(fold, 0), new Point(fold + width, 0),
            (Tone(0, 74, 48, 22), 0), (Tone(70, 74, 48, 22), 0.16), (Tone(225, 236, 224, 196), 0.2), (Tone(240, 252, 247, 234), 0.5), (Tone(200, 226, 212, 180), 0.8), (Tone(90, 74, 48, 22), 0.84), (Tone(0, 74, 48, 22), 1)),
            null, new Rect(fold, page.Top, width, page.Height));
        drawing.Pop();
    }

    private void DrawRibbon(DrawingContext drawing, ShellPose pose)
    {
        if (pose.HangLength <= 0) return;
        var down = pose.IsAtBottom ? -1 : 1;
        var root = pose.IsAtBottom ? 0 : pose.Size.Height; // Tepi buku tempat pitanya keluar.
        var middle = pose.Size.Width * pose.HangAt;
        var half = Between(RibbonWidth, TailWidth, pose.Openness) / 2;
        var end = root + down * pose.HangLength;
        var notch = Math.Min(half * 0.75, pose.HangLength * 0.45);
        if (pose.Openness < 0.5)
        {
            drawing.DrawRectangle(Touchable, null, new Rect(new Point(middle - 24, root), new Point(middle + 24, end + down * 4)));
        }

        drawing.PushTransform(new RotateTransform(pose.Swing * 0.35 * down, middle, root));
        var ribbon = new StreamGeometry();
        using (var path = ribbon.Open())
        {
            path.BeginFigure(new Point(middle - half, root - down * 3), isFilled: true, isClosed: true);
            path.PolyLineTo([new(middle + half, root - down * 3), new(middle + half, end), new(middle, end - down * notch), new(middle - half, end)],
                isStroked: false, isSmoothJoin: false);
        }
        drawing.DrawGeometry(Paint("Ribbon"), null, Frozen(ribbon));
        // Bayangan buku di pangkal pitanya.
        drawing.DrawGeometry(Blend(new Point(0, root), new Point(0, root + down * 7), (Color.FromArgb(105, 40, 8, 8), 0), (Color.FromArgb(0, 40, 8, 8), 1)), null, ribbon);
        var seam = pose.Pixel;
        foreach (var x in new[] { middle - half + 2 * seam, middle + half - 3 * seam })
        {
            var stitch = new Rect(new Point(x, root), new Point(x + seam, end - down * (notch * 0.35)));
            drawing.DrawRectangle(Paint("Stitch"), null, stitch);
        }

        if (pose.Playing > 0 && pose.Openness < 1)
        {
            var note = new FormattedText("\uEC4F", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, 12, Paint("RibbonNote"), 1 / pose.Pixel);
            drawing.PushOpacity(pose.Playing * (1 - pose.Openness));
            drawing.DrawText(note, new Point(middle - note.Width / 2, root + down * (pose.HangLength - notch) / 2 - note.Height / 2));
            drawing.Pop();
        }
        drawing.Pop();
    }

    /// <summary>Bintik dan serat halus yang membuat halamannya tidak tampak rata seperti layar.</summary>
    private static Brush CreateGrain()
    {
        const int size = 128;
        var random = new Random(7);
        var alphas = new int[size * size];
        for (var i = 0; i < alphas.Length; i++) alphas[i] = random.Next(0, 13);
        for (var fiber = 0; fiber < 34; fiber++)
        {
            var (x, y, angle) = (random.NextDouble() * size, random.NextDouble() * size, random.NextDouble() * Math.PI);
            for (var step = 0; step < 6 + random.Next(12); step++)
            {
                alphas[((int)y & size - 1) * size + ((int)x & size - 1)] += 15;
                (x, y, angle) = (x + Math.Cos(angle), y + Math.Sin(angle), angle + (random.NextDouble() - 0.5) * 0.7);
            }
        }

        var pixels = new byte[size * size * 4];
        for (var i = 0; i < alphas.Length; i++) (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = (0x28, 0x4A, 0x6E, (byte)alphas[i]);
        var picture = Frozen(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4));
        return Frozen(new ImageBrush(picture) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, size * 0.8, size * 0.8) });
    }
}
