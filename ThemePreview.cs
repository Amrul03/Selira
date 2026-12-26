using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Widget;

/// <summary>Contoh kecil widget dengan satu tema, untuk jendela pengaturan. Digambar dengan bahan yang sama seperti aslinya.</summary>
internal sealed class ThemePreview : FrameworkElement
{
    private static readonly Size Sample = new(134, 58);
    private static readonly Size Room = new(142, 72); // Termasuk tempat hiasannya.
    private static readonly Drawing Scenery = CreateScenery();

    private Skin[] _skins = [];
    private double _radius;

    /// <param name="skins">Kalau ada dua, masing-masing mendapat separuh gambarnya.</param>
    public void Show(double radius, params Skin[] skins)
    {
        (_radius, _skins) = (radius, skins);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var scale = Math.Min(ActualWidth / Room.Width, ActualHeight / Room.Height);
        var (left, top) = ((ActualWidth - Sample.Width * scale) / 2, 2 * scale);
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, left, top));
        for (var i = 0; i < _skins.Length; i++)
        {
            var share = Room.Width / _skins.Length;
            drawing.PushClip(new RectangleGeometry(new Rect(share * i - (Room.Width - Sample.Width) / 2, -2, share, Room.Height)));
            Draw(drawing, _skins[i], scale);
            drawing.Pop();
        }
        drawing.Pop();
    }

    private void Draw(DrawingContext drawing, Skin skin, double scale)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var pose = new ShellPose
        {
            Size = Sample, Corners = new CornerRadius(_radius), Pixel = 1 / dpi.DpiScaleX / scale,
            HangLength = skin.Hang.Open, HangAt = 0.86
        };
        if (skin.IsSeeThrough) pose.Glass = PlaceGlass(pose.Pixel, skin.Scene.IsLight);
        skin.DrawBehind(drawing, pose);

        var typeface = new Typeface(skin.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var clock = new FormattedText("12:30", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 18, skin.Paint("Text"), dpi.PixelsPerDip);
        var frame = skin.Frame;
        var (left, right) = (frame.Left + 12, Sample.Width - frame.Right - 12);
        drawing.DrawText(clock, new Point(left, frame.Top + 6));
        var line = new Rect(left, Sample.Height - frame.Bottom - 15, right - left, 5);
        drawing.DrawRoundedRectangle(skin.Paint("Hover"), null, line, 2.5, 2.5);
        drawing.DrawRoundedRectangle(skin.Paint("Accent"), null, new Rect(line.Left, line.Top, line.Width * 0.45, line.Height), 2.5, 2.5);
        skin.DrawInFront(drawing, pose);
    }

    /// <summary>Kaca perlu sesuatu di belakangnya supaya terlihat bening.</summary>
    private static GlassPainter PlaceGlass(double pixel, bool isLight)
    {
        var visual = new DrawingVisual();
        using (var picture = visual.RenderOpen())
        {
            picture.PushTransform(new ScaleTransform(1 / pixel, 1 / pixel));
            picture.DrawDrawing(Scenery);
        }
        var area = new Int32Rect(0, 0, Pixels(Sample.Width), Pixels(Sample.Height));
        var target = new RenderTargetBitmap(area.Width, area.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new uint[area.Width * area.Height];
        target.CopyPixels(pixels, area.Width * sizeof(uint), 0);
        var behind = new Backdrop();
        behind.Fill(pixels, area, area, new GlassTone(isLight));
        return new GlassPainter { Behind = behind };

        int Pixels(double length) => (int)Math.Ceiling(length / pixel / Backdrop.Step) * Backdrop.Step;
    }

    private static Drawing CreateScenery()
    {
        var scenery = new DrawingGroup();
        using (var drawing = scenery.Open())
        {
            var sky = new LinearGradientBrush { EndPoint = new Point(1, 0.6) };
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x2F, 0x6F, 0xE0), 0));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x9A, 0x5B, 0xE0), 0.5));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(0xF2, 0x8A, 0x5C), 1));
            var area = new Rect(0, 0, Sample.Width + Backdrop.Step, Sample.Height + Backdrop.Step);
            drawing.PushClip(new RectangleGeometry(area));
            drawing.DrawRectangle(sky, null, area);
            // Garis-garis, supaya beloknya di tepi kacanya terlihat.
            var stripe = new Pen(new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), 5);
            for (var x = -40.0; x < area.Width; x += 19) drawing.DrawLine(stripe, new Point(x, area.Height + 4), new Point(x + 44, -4));
        }
        scenery.Freeze();
        return scenery;
    }
}
