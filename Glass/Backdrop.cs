using System.Numerics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>
/// Cara kacanya mengubah warna yang lewat. Hanya warna yang mengganggu tulisan yang ditutupi: yang terlalu gelap di kaca
/// terang, dan yang terlalu terang di kaca gelap. Sisanya tetap bening.
/// </summary>
internal sealed class GlassTone
{
    private const float Vivid = 1.6f; // Warnanya dibuat lebih hidup, karena buram dan lapisannya membuatnya pucat.
    private const float EdgeShare = 0.6f; // Tidak ada tulisan di tepinya, jadi di sana kacanya lebih bening.

    private static readonly Vector4 Weights = new(0.0722f, 0.7152f, 0.2126f, 0); // Biru, hijau, merah.

    private readonly Vector4 _tint;
    private readonly float[] _veil = new float[256];

    public GlassTone(bool isLight)
    {
        IsLight = isLight;
        // Batas ini membuat tulisannya tetap terbaca di atas warna apa pun.
        var (tint, limit, least) = isLight ? (Color.FromRgb(250, 252, 255), 0.66, 0.28) : (Color.FromRgb(13, 19, 33), 0.36, 0.24);
        _tint = new Vector4(tint.B, tint.G, tint.R, 0);
        var target = Vector4.Dot(_tint, Weights) / 255;
        for (var i = 0; i < _veil.Length; i++)
        {
            var bright = i / 255.0;
            var isTooStrong = isLight ? bright < limit : bright > limit;
            var needed = isTooStrong ? (limit - bright) / (target - bright) : 0;
            // Peralihannya dihaluskan, supaya tidak muncul garis di tempat kacanya mulai menutup.
            _veil[i] = (float)Math.Sqrt(needed * needed + least * least * (1 - needed));
        }
    }

    public bool IsLight { get; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Brightness(Vector4 color) => Vector4.Dot(color, Weights);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Middle(Vector4 color) => Apply(color, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Edge(Vector4 color) => Apply(color, EdgeShare);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint Apply(Vector4 color, float share)
    {
        var bright = Vector4.Dot(color, Weights);
        var gray = new Vector4(bright);
        color = gray + (color - gray) * Livelier(color, bright);
        color += (_tint - color) * (_veil[(int)bright] * share);
        return 0xFF000000 | (uint)(color.Z + 0.5f) << 16 | (uint)(color.Y + 0.5f) << 8 | (uint)(color.X + 0.5f);
    }

    /// <summary>Sebesar Vivid, kecuali kalau salah satu warnanya sudah mentok. Lebih dari itu, birunya berubah menjadi hijau.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Livelier(Vector4 color, float bright)
    {
        var above = Math.Max(color.X, Math.Max(color.Y, color.Z)) - bright;
        var under = bright - Math.Min(color.X, Math.Min(color.Y, color.Z));
        var most = Vivid;
        if (above * most > 255 - bright) most = (255 - bright) / above;
        if (under * most > bright) most = bright / under;
        return most;
    }
}

/// <summary>
/// Potongan layar di belakang widget setelah melewati kacanya. Dihitung di thread lain, dan tidak berubah lagi selama
/// dipakai GlassPainter.
/// </summary>
internal sealed class Backdrop
{
    /// <summary>Ukuran potongannya harus kelipatan ini.</summary>
    public const int Step = 4;

    private const uint Pair = 0x00FF00FF; // Merah dan biru dihitung bersama, hijau sendiri.
    private const int BlurReach = 3;      // Dalam piksel gambar yang sudah dikecilkan sebesar Step.
    private const int BlurRounds = 3;

    private uint[] _bent = [];  // Setengah ukuran dan masih cukup tajam, untuk dibiaskan di tepi kacanya.
    private uint[] _frost = []; // Ukuran penuh dan buram, untuk bagian tengahnya.
    private Vector4[] _small = [];
    private Vector4[] _spare = [];
    private uint[] _toned = [];
    private uint[] _line = [];

    /// <summary>Letaknya di layar, dalam piksel.</summary>
    public Int32Rect Area { get; private set; }

    /// <summary>Terangnya yang tertutup badan widget, dari 0 sampai 1.</summary>
    public double Brightness { get; private set; }

    public GlassTone? Tone { get; private set; }

    /// <param name="pixels">Isi potongannya, dalam format Bgr32.</param>
    /// <param name="body">Bagian yang tertutup badan widget.</param>
    public void Fill(ReadOnlySpan<uint> pixels, Int32Rect area, Int32Rect body, GlassTone tone)
    {
        (Area, Tone) = (area, tone);
        var (width, height) = (area.Width / Step, area.Height / Step);
        Resize(ref _bent, width * height * 4);
        Resize(ref _frost, area.Width * area.Height);
        Resize(ref _small, width * height);
        Resize(ref _spare, width * height);
        Resize(ref _toned, width * height);
        Resize(ref _line, width);

        Halve(pixels, area.Width, area.Height, _bent);
        Reduce(width, height, tone);
        Brightness = Measure(width, height, body);
        for (var i = 0; i < BlurRounds; i++)
        {
            BlurAndTurn(_small, _spare, width, height);
            BlurAndTurn(_spare, _small, height, width);
        }
        for (var i = 0; i < width * height; i++) _toned[i] = tone.Middle(_small[i]);
        Enlarge(width, height);
    }

    /// <summary>Sebaris yang terlihat lewat bagian tengah kacanya, mulai dari titik itu di layar.</summary>
    public void CopyRow(int x, int y, Span<uint> row)
    {
        var line = _frost.AsSpan(Math.Clamp(y - Area.Y, 0, Area.Height - 1) * Area.Width, Area.Width);
        x -= Area.X;
        // Di luar potongannya, warna tepinya diteruskan.
        var before = Math.Clamp(-x, 0, row.Length);
        var count = Math.Clamp(Area.Width - Math.Max(x, 0), 0, row.Length - before);
        row[..before].Fill(line[0]);
        if (count > 0) line.Slice(Math.Max(x, 0), count).CopyTo(row[before..]);
        row[(before + count)..].Fill(line[^1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Frost(int x, int y) =>
        _frost[Math.Clamp(y - Area.Y, 0, Area.Height - 1) * Area.Width + Math.Clamp(x - Area.X, 0, Area.Width - 1)];

    /// <summary>Warna di titik itu di layar, sebelum diburamkan.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Clear(float x, float y)
    {
        var (width, height) = (Area.Width / 2, Area.Height / 2);
        // Dalam perseratus dua ratus lima puluh enam piksel, supaya cukup dihitung dengan bilangan bulat.
        var column = Math.Clamp((int)((x - Area.X) * 128) - 128, 0, (width - 2) * 256 + 255);
        var row = Math.Clamp((int)((y - Area.Y) * 128) - 128, 0, (height - 2) * 256 + 255);
        var at = (row >> 8) * width + (column >> 8);
        var (right, below) = ((uint)(column & 255), (uint)(row & 255));
        return 0xFF000000 | Blend(Blend(_bent[at], _bent[at + 1], right), Blend(_bent[at + width], _bent[at + width + 1], right), below);
    }

    /// <param name="share">Bagian warna kedua, dari 0 sampai 256.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Blend(uint one, uint two, uint share)
    {
        var rest = 256 - share;
        var pair = ((one & Pair) * rest + (two & Pair) * share) >> 8 & Pair;
        var green = ((one >> 8 & 0xFF) * rest + (two >> 8 & 0xFF) * share) & 0xFF00;
        return pair | green;
    }

    private static void Resize<T>(ref T[] items, int count)
    {
        if (items.Length < count) items = new T[count];
    }

    private static void Halve(ReadOnlySpan<uint> pixels, int width, int height, uint[] half)
    {
        for (var y = 0; y < height / 2; y++)
        {
            var upper = pixels.Slice(2 * y * width, width);
            var lower = pixels.Slice((2 * y + 1) * width, width);
            var row = half.AsSpan(y * (width / 2), width / 2);
            for (var x = 0; x < row.Length; x++)
            {
                var (a, b, c, d) = (upper[2 * x], upper[2 * x + 1], lower[2 * x], lower[2 * x + 1]);
                var pair = (a & Pair) + (b & Pair) + (c & Pair) + (d & Pair);
                var green = (a >> 8 & 0xFF) + (b >> 8 & 0xFF) + (c >> 8 & 0xFF) + (d >> 8 & 0xFF);
                row[x] = pair >> 2 & Pair | green >> 2 << 8;
            }
        }
    }

    /// <summary>Mengecilkan lagi untuk diburamkan, sambil mewarnai gambar setengah ukurannya.</summary>
    private void Reduce(int width, int height, GlassTone tone)
    {
        for (var y = 0; y < height; y++)
        {
            var upper = _bent.AsSpan(4 * y * width, 2 * width);
            var lower = _bent.AsSpan((4 * y + 2) * width, 2 * width);
            for (var x = 0; x < width; x++)
            {
                var (a, b, c, d) = (Unpack(upper[2 * x]), Unpack(upper[2 * x + 1]), Unpack(lower[2 * x]), Unpack(lower[2 * x + 1]));
                _small[y * width + x] = (a + b + c + d) * 0.25f;
                (upper[2 * x], upper[2 * x + 1], lower[2 * x], lower[2 * x + 1]) = (tone.Edge(a), tone.Edge(b), tone.Edge(c), tone.Edge(d));
            }
        }
    }

    private double Measure(int width, int height, Int32Rect body)
    {
        var (left, top) = (Math.Clamp((body.X - Area.X) / Step, 0, width - 1), Math.Clamp((body.Y - Area.Y) / Step, 0, height - 1));
        var (right, bottom) = (Math.Clamp(left + body.Width / Step, left + 1, width), Math.Clamp(top + body.Height / Step, top + 1, height));
        var sum = 0f;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++) sum += GlassTone.Brightness(_small[y * width + x]);
        }
        return sum / 255 / ((right - left) * (bottom - top));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Unpack(uint color) => new(color & 0xFF, color >> 8 & 0xFF, color >> 16 & 0xFF, 0);

    /// <summary>Meratakan setiap piksel dengan tetangga mendatarnya. Hasilnya diputar, jadi berikutnya giliran yang tegak.</summary>
    private static void BlurAndTurn(Vector4[] from, Vector4[] to, int width, int height)
    {
        const float part = 1f / (2 * BlurReach + 1);
        for (var y = 0; y < height; y++)
        {
            var row = from.AsSpan(y * width, width);
            var sum = row[0] * (BlurReach + 1);
            for (var i = 1; i <= BlurReach; i++) sum += row[Math.Min(i, width - 1)];
            for (var x = 0; x < width; x++)
            {
                to[x * height + y] = sum * part;
                sum += row[Math.Min(x + BlurReach + 1, width - 1)] - row[Math.Max(x - BlurReach, 0)];
            }
        }
    }

    /// <summary>Mengembalikan gambar kecilnya ke ukuran penuh. Karena sudah buram, tidak ada yang hilang.</summary>
    private void Enlarge(int width, int height)
    {
        // Letak empat piksel di antara dua piksel gambar kecilnya.
        ReadOnlySpan<uint> shares = [160, 224, 32, 96];
        for (var y = 0; y < height * Step; y++)
        {
            var upper = (y + Step / 2) / Step - 1;
            var above = _toned.AsSpan(Math.Max(upper, 0) * width, width);
            var below = _toned.AsSpan(Math.Min(upper + 1, height - 1) * width, width);
            var line = _line.AsSpan(0, width);
            for (var x = 0; x < line.Length; x++) line[x] = Blend(above[x], below[x], shares[y % Step]);

            var row = _frost.AsSpan(y * width * Step, width * Step);
            for (var x = 0; x < line.Length; x++)
            {
                var (left, middle, right) = (line[Math.Max(x - 1, 0)], line[x], line[Math.Min(x + 1, line.Length - 1)]);
                row[4 * x] = 0xFF000000 | Blend(left, middle, shares[0]);
                row[4 * x + 1] = 0xFF000000 | Blend(left, middle, shares[1]);
                row[4 * x + 2] = 0xFF000000 | Blend(middle, right, shares[2]);
                row[4 * x + 3] = 0xFF000000 | Blend(middle, right, shares[3]);
            }
        }
    }
}
