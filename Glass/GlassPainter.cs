using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>
/// Menggambar badan kaca tebal: tengahnya buram, dan tepinya yang melengkung membelokkan yang ada di belakangnya seperti lensa.
/// </summary>
internal sealed class GlassPainter
{
    private const double Bezel = 13;       // Lebar tepi yang melengkung, dalam DIP.
    private const double Bend = 21;        // Sejauh ini cahayanya dibelokkan di tepi terluarnya, dalam DIP.
    private const double ShadowReach = 11; // Dalam DIP.
    private const int Fine = 8;            // Pembagian satu piksel di tabel tepinya.
    private const float LightX = -0.5f;    // Cahayanya datang dari kiri atas.
    private const float LightY = -0.866f;

    private readonly PixelCanvas _canvas = new(PixelFormats.Pbgra32);
    private float[] _shift = [];
    private uint[] _clearness = [];
    private float[] _gleam = [];
    private int _band;

    private int _width, _height, _reach;
    private float _upper, _lower;
    private (int X, int Y) _at;
    private double _pixel;

    /// <summary>Yang sekarang ada di belakangnya.</summary>
    public Backdrop? Behind { get; set; }

    /// <param name="size">Ukuran badannya, dalam DIP.</param>
    /// <param name="at">Letak pojok kiri atas badannya di layar, dalam piksel.</param>
    public void Show(DrawingContext drawing, Size size, CornerRadius corners, double pixel, (int X, int Y) at)
    {
        _pixel = pixel;
        (_width, _height) = ((int)Math.Round(size.Width / pixel), (int)Math.Round(size.Height / pixel));
        (_upper, _lower) = ((float)(corners.TopLeft / pixel), (float)(corners.BottomLeft / pixel));
        _reach = (int)Math.Round(ShadowReach / pixel);
        _at = at;
        var image = Paint();
        var edge = _reach * pixel;
        drawing.PushClip(new RectangleGeometry(new Rect(-edge, -edge, size.Width + 2 * edge, size.Height + 2 * edge)));
        drawing.DrawImage(image, new Rect(-edge, -edge, image.Width, image.Height));
        drawing.Pop();
    }

    /// <summary>Memperbarui gambar yang sudah terpasang, setelah widgetnya pindah atau yang di belakangnya berubah.</summary>
    public void Move((int X, int Y) at)
    {
        _at = at;
        if (_pixel > 0 && Behind is not null) Paint();
    }

    private ImageSource Paint()
    {
        PrepareEdge();
        _canvas.Begin(new Size((_width + 2 * _reach) * _pixel, (_height + 2 * _reach) * _pixel), _pixel);
        for (var y = 0; y < _canvas.Height; y++) DrawRow(_canvas.Row(y), y - _reach);
        return _canvas.End();
    }

    private void DrawRow(Span<uint> row, int y)
    {
        var behind = Behind!;
        var isLight = behind.Tone!.IsLight;
        DrawShadow(row, y, isLight);
        if (y < 0 || y >= _height) return;

        var inside = row.Slice(_reach, _width);
        var isEdgeRow = y < _band || y >= _height - _band;
        var side = isEdgeRow ? (_width + 1) / 2 : _band;
        if (!isEdgeRow) behind.CopyRow(_at.X + _band, _at.Y + y, inside[_band..^_band]);
        for (var x = 0; x < side; x++)
        {
            inside[x] = Edge(behind, x, y, inside[x], isLight);
            inside[_width - 1 - x] = Edge(behind, _width - 1 - x, y, inside[_width - 1 - x], isLight);
        }
    }

    private uint Edge(Backdrop behind, int x, int y, uint below, bool isLight)
    {
        var (isLeft, isTop) = (x < _width / 2f, y < _height / 2f);
        var across = (isLeft ? x : _width - 1 - x) + 0.5f;
        var down = (isTop ? y : _height - 1 - y) + 0.5f;
        var radius = isTop ? _upper : _lower;

        // Lengkungan lensanya lebih besar dari lengkungan sudutnya, supaya beloknya tidak patah di sudut.
        var round = Math.Min(Math.Max(radius, _band * 1.35f), Math.Min(_width, _height) / 2f);
        float depth, inX, inY;
        if (across < round && down < round && radius > 0)
        {
            var (awayX, awayY) = (round - across, round - down);
            var length = MathF.Sqrt(awayX * awayX + awayY * awayY);
            (depth, inX, inY) = (Math.Max(0, round - length), awayX / length, awayY / length);
        }
        else
        {
            (depth, inX, inY) = across < down ? (across, 1f, 0f) : (down, 0f, 1f);
        }
        if (!isLeft) inX = -inX;
        if (!isTop) inY = -inY;

        var color = behind.Frost(_at.X + x, _at.Y + y);
        var step = (int)(depth * Fine);
        if (step < _shift.Length)
        {
            var shift = _shift[step];
            var (fromX, fromY) = (_at.X + x + 0.5f, _at.Y + y + 0.5f);
            // Tiap warna dibelokkan sedikit berbeda, seperti pada kaca sungguhan.
            var red = behind.Clear(fromX + inX * shift * 0.93f, fromY + inY * shift * 0.93f);
            var green = behind.Clear(fromX + inX * shift, fromY + inY * shift);
            var blue = behind.Clear(fromX + inX * shift * 1.07f, fromY + inY * shift * 1.07f);
            var bent = red & 0x00FF0000 | green & 0x0000FF00 | blue & 0x000000FF;
            color = Backdrop.Blend(color, bent, _clearness[step]);

            // Tepinya berkilau di sisi yang menghadap cahaya, dan sedikit di seberangnya.
            var facing = -(inX * LightX + inY * LightY);
            var gleam = _gleam[step] * (facing > 0 ? 0.35f + 0.65f * facing : 0.35f - 0.4f * facing);
            color = 0xFF000000 | Backdrop.Blend(color, 0xFFFFFF, (uint)(256 * gleam * (isLight ? 0.6f : 0.42f)));
        }

        if (across >= radius || down >= radius) return color;
        var (cornerX, cornerY) = (radius - across, radius - down);
        var cover = Math.Clamp(radius - MathF.Sqrt(cornerX * cornerX + cornerY * cornerY) + 0.5f, 0, 1);
        return cover >= 1 ? color : PixelCanvas.Over(below, Fade(color, (uint)(256 * cover)));
    }

    private static uint Fade(uint color, uint share) =>
        ((color & 0x00FF00FF) * share >> 8 & 0x00FF00FF) | ((color >> 8 & 0x00FF00FF) * share & 0xFF00FF00);

    private void DrawShadow(Span<uint> row, int y, bool isLight)
    {
        const float drop = 2; // Bayangannya sedikit turun.
        var strength = isLight ? 56f : 84f;
        var round = 12f;
        for (var x = 0; x < row.Length; x++)
        {
            var at = x - _reach;
            if (at == 0 && y >= 0 && y < _height) at = SkipInside(ref x);
            var awayX = Math.Max(Math.Abs(at + 0.5f - _width / 2f) - _width / 2f + round, 0);
            var awayY = Math.Max(Math.Abs(y + 0.5f - drop - _height / 2f) - _height / 2f + round, 0);
            var away = MathF.Sqrt(awayX * awayX + awayY * awayY) - round;
            var share = Math.Clamp(1 - (away + 3) / (_reach + 1), 0, 1);
            var alpha = (uint)(strength * share * share);
            row[x] = alpha << 24 | alpha * 10 / 255 << 16 | alpha * 14 / 255 << 8 | alpha * 28 / 255;
        }

        // Yang tertutup badannya tidak perlu dibayangi, kecuali sudutnya yang melengkung.
        int SkipInside(ref int x) => x - _reach;
    }

    /// <summary>Sifat tepinya di setiap kedalaman, dari luar ke dalam.</summary>
    private void PrepareEdge()
    {
        var band = Math.Max(1, Math.Min((int)Math.Round(Bezel / _pixel), Math.Min(_width, _height) / 2));
        if (band == _band) return;
        _band = band;
        _shift = new float[band * Fine];
        _clearness = new uint[band * Fine];
        _gleam = new float[band * Fine];
        for (var i = 0; i < _shift.Length; i++)
        {
            var depth = (i + 0.5) / _shift.Length; // 0 di tepi luarnya, 1 di tempat kacanya mulai rata.
            var slope = 1 - Math.Sqrt(1 - (1 - depth) * (1 - depth)); // Penampangnya seperempat lingkaran.
            _shift[i] = (float)(Bend / _pixel * slope * band / (Bezel / _pixel));
            _clearness[i] = (uint)(256 * Math.Sin(Math.PI / 2 * Math.Pow(1 - depth, 0.8)));
            _gleam[i] = (float)Math.Pow(1 - depth, 3);
        }
    }
}
