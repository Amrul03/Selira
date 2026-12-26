using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Widget;

/// <summary>Satu warna dalam 256 tingkat kepekatan, siap ditumpuk ke kanvas.</summary>
internal sealed class Ink
{
    private readonly uint[] _levels = new uint[256];

    /// <param name="strength">Kepekatan tertingginya, dari 0 sampai 1.</param>
    public Ink(Color color, double strength = 1)
    {
        for (var i = 0; i < _levels.Length; i++) _levels[i] = Pack(color, i / 255.0 * strength);
    }

    public uint[] Levels => _levels;

    /// <summary>Warna dalam format Pbgra32, yaitu yang merah, hijau, dan birunya sudah dikalikan kepekatannya.</summary>
    public static uint Pack(Color color, double strength = 1)
    {
        var alpha = color.A * strength;
        uint Channel(byte value) => (uint)Math.Round(value * alpha / 255);
        return (uint)Math.Round(alpha) << 24 | Channel(color.R) << 16 | Channel(color.G) << 8 | Channel(color.B);
    }
}

/// <summary>Sebuah bentuk bertepi lembut: kepekatannya di setiap piksel, dihitung sekali lalu dipakai berulang kali.</summary>
internal sealed class Mask
{
    public Mask(int width, int height, Func<double, double, double> strength)
    {
        (Width, Height, Levels) = (width, height, new byte[width * height]);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) Levels[y * width + x] = (byte)(255 * Math.Clamp(strength((x + 0.5) / width, (y + 0.5) / height), 0, 1));
        }
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Levels { get; }
}

/// <summary>
/// Kanvas yang pikselnya diisi langsung, karena WPF terlalu lambat untuk ratusan garis kecil yang berpindah di setiap
/// bingkai. Letak dan ukuran diberikan dalam DIP, kecuali di Row.
/// </summary>
internal sealed class PixelCanvas(PixelFormat format)
{
    private uint[] _pixels = [];
    private WriteableBitmap? _image;
    private int _stride;

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>Banyaknya piksel dalam satu DIP.</summary>
    public double Scale { get; private set; }

    /// <summary>Menyiapkan tempat seluas itu. Isinya masih gambar yang lama, jadi harus diisi penuh dulu.</summary>
    /// <param name="pixel">Lebar satu piksel layar, dalam DIP.</param>
    public void Begin(Size size, double pixel)
    {
        if (Scale != 1 / pixel) _image = null;
        Scale = 1 / pixel;
        (Width, Height) = ((int)Math.Ceiling(size.Width * Scale - 0.01), (int)Math.Ceiling(size.Height * Scale - 0.01));
        if (_image is not null && _image.PixelWidth >= Width && _image.PixelHeight >= Height) return;
        // Dilebihkan, supaya tidak dibuat ulang terus selama widgetnya membesar.
        _stride = (Width + 63) / 64 * 64;
        var rows = (Height + 255) / 256 * 256;
        _pixels = new uint[_stride * rows];
        _image = new WriteableBitmap(_stride, rows, 96 * Scale, 96 * Scale, format, null);
    }

    /// <summary>Memperbarui gambar yang sudah dipasang di layar.</summary>
    public WriteableBitmap End()
    {
        _image!.WritePixels(new Int32Rect(0, 0, Width, Height), _pixels, _stride * sizeof(uint), 0, 0);
        return _image;
    }

    public Span<uint> Row(int y) => _pixels.AsSpan(y * _stride, Width);

    /// <summary>Menumpuk warna di atas yang sudah ada.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Over(uint below, uint above)
    {
        var rest = 256 - (above >> 24);
        return above + (((below & 0x00FF00FF) * rest >> 8) & 0x00FF00FF) + (((below >> 8) & 0x00FF00FF) * rest & 0xFF00FF00);
    }

    /// <summary>Mengisi seluruhnya dengan gradasi dari atas ke bawah.</summary>
    public void Fill(params (Color Color, double At)[] stops)
    {
        for (var y = 0; y < Height; y++)
        {
            var at = (y + 0.5) / Height;
            var next = 1;
            while (next < stops.Length - 1 && stops[next].At < at) next++;
            var (from, to) = (stops[next - 1], stops[next]);
            Row(y).Fill(Ink.Pack(Mix(from.Color, to.Color, (at - from.At) / (to.At - from.At))));
        }
    }

    /// <summary>Melapisi seluruhnya dengan satu warna.</summary>
    public void Cover(Ink ink, double strength)
    {
        var above = ink.Levels[Level(strength)];
        for (var y = 0; y < Height; y++)
        {
            foreach (ref var pixel in Row(y)) pixel = Over(pixel, above);
        }
    }

    /// <summary>Lingkaran atau elips, yang kepekatannya bisa berbeda antara bagian atas dan bawahnya.</summary>
    public void Ellipse(Point middle, double radiusX, double radiusY, Ink ink, double top, double bottom)
    {
        var (cx, cy, rx, ry) = (middle.X * Scale, middle.Y * Scale, radiusX * Scale, radiusY * Scale);
        var levels = ink.Levels;
        var (left, right) = Range(cx - rx, cx + rx, Width);
        var (first, last) = Range(cy - ry, cy + ry, Height);
        for (var y = first; y < last; y++)
        {
            var row = Row(y);
            var down = (y + 0.5 - cy) / ry;
            var strength = top + (bottom - top) * Math.Clamp((down + 1) / 2, 0, 1);
            for (var x = left; x < right; x++)
            {
                var across = (x + 0.5 - cx) / rx;
                var inside = (1 - Math.Sqrt(across * across + down * down)) * Math.Min(rx, ry) + 0.5;
                if (inside > 0) row[x] = Over(row[x], levels[Level(Math.Min(inside, 1) * strength)]);
            }
        }
    }

    public void Dot(Point middle, double radius, Ink ink, double strength) => Ellipse(middle, radius, radius, ink, strength, strength);

    /// <summary>Garis yang kepekatannya berubah dari pangkal ke ujungnya.</summary>
    public void Line(Point from, Point to, double thickness, Ink ink, double start, double end)
    {
        var (x0, y0) = (from.X * Scale, from.Y * Scale);
        var (dx, dy) = (to.X * Scale - x0, to.Y * Scale - y0);
        var length = dx * dx + dy * dy;
        if (length <= 0) return;
        var reach = thickness * Scale / 2 + 0.5;
        var levels = ink.Levels;
        var (left, right) = Range(Math.Min(x0, x0 + dx) - reach, Math.Max(x0, x0 + dx) + reach, Width);
        var (top, bottom) = Range(Math.Min(y0, y0 + dy) - reach, Math.Max(y0, y0 + dy) + reach, Height);
        for (var y = top; y < bottom; y++)
        {
            var row = Row(y);
            for (var x = left; x < right; x++)
            {
                var (px, py) = (x + 0.5 - x0, y + 0.5 - y0);
                var along = Math.Clamp((px * dx + py * dy) / length, 0, 1);
                var (awayX, awayY) = (px - along * dx, py - along * dy);
                var inside = reach - Math.Sqrt(awayX * awayX + awayY * awayY);
                if (inside > 0) row[x] = Over(row[x], levels[Level(Math.Min(inside, 1) * (start + (end - start) * along))]);
            }
        }
    }

    /// <summary>Menempelkan bentuk yang sudah dihitung. Letak mendatarnya boleh di antara dua piksel, supaya geraknya halus.</summary>
    public void Stamp(Mask mask, double left, double top, Ink ink, double strength)
    {
        var levels = ink.Levels;
        var x0 = (int)Math.Floor(left * Scale);
        var y0 = (int)Math.Round(top * Scale);
        var shift = (int)((left * Scale - x0) * 256);
        var share = Level(strength) + 1;
        var (first, last) = (Math.Max(0, -x0), Math.Min(mask.Width, Width - x0));
        for (var y = Math.Max(0, -y0); y < mask.Height && y + y0 < Height; y++)
        {
            var row = Row(y + y0);
            var line = mask.Levels.AsSpan(y * mask.Width, mask.Width);
            for (var x = first; x < last; x++)
            {
                var level = line[x] * (256 - shift) + (x > 0 ? line[x - 1] * shift : 0);
                if (level > 0) row[x + x0] = Over(row[x + x0], levels[level * share >> 16]);
            }
        }
    }

    /// <summary>Tepi atasnya muncul perlahan sejauh ini.</summary>
    public void FadeTop(double depth)
    {
        var rows = Math.Min(Height, (int)(depth * Scale));
        for (var y = 0; y < rows; y++)
        {
            var share = (uint)(256 * (y + 1) / (rows + 1));
            foreach (ref var pixel in Row(y))
            {
                pixel = (((pixel & 0x00FF00FF) * share >> 8) & 0x00FF00FF) | (((pixel >> 8) & 0x00FF00FF) * share & 0xFF00FF00);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Level(double strength) => (int)(Math.Clamp(strength, 0, 1) * 255);

    public static Color Mix(Color from, Color to, double share)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * Math.Clamp(share, 0, 1));
        return Color.FromArgb(Channel(from.A, to.A), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static (int, int) Range(double from, double to, int limit) => (Math.Max(0, (int)Math.Floor(from)), Math.Min(limit, (int)Math.Ceiling(to) + 1));
}
