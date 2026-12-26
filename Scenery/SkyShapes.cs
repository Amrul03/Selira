namespace Widget;

/// <summary>Bentuk-bentuk di langit. Dihitung sekali untuk setiap ukuran.</summary>
internal static class SkyShapes
{
    private const double CloudWidth = 200;
    private const double CloudHeight = 96;
    private const double CloudBase = 82; // Alasnya rata.

    /// <summary>Lebar awan dibanding tingginya.</summary>
    public const double CloudShape = CloudWidth / CloudHeight;

    // Tiap awan adalah gabungan beberapa lingkaran: tengah dan jari-jarinya.
    private static readonly (double X, double Y, double Radius)[][] Clouds =
    [
        [(36, 66, 22), (68, 50, 30), (106, 41, 36), (144, 54, 29), (168, 67, 20)],
        [(32, 68, 19), (60, 55, 26), (92, 58, 24), (126, 44, 34), (160, 62, 25)],
        [(40, 64, 23), (78, 46, 33), (112, 57, 25), (140, 60, 23), (166, 69, 17)]
    ];

    private static readonly Dictionary<(int Shape, int Height), Mask> Made = [];

    /// <param name="height">Tingginya, dalam piksel.</param>
    public static Mask Cloud(int variant, int height)
    {
        variant %= Clouds.Length;
        return Get(variant, height, (int)(height * CloudShape), (x, y) =>
        {
            var (across, down) = (x * CloudWidth, y * CloudHeight);
            var outside = Clouds[variant].Min(puff => Distance(across - puff.X, down - puff.Y) - puff.Radius);
            var body = Smooth(5, -11, Math.Max(outside, down - CloudBase));
            return body * (1 - 0.35 * y); // Bagian atasnya lebih terkena cahaya.
        });
    }

    /// <summary>Bulan sabit; bagian gelapnya tidak digambar.</summary>
    public static Mask Moon(int height) => Get(-1, height, height, (x, y) =>
    {
        var lit = 0.39 - Distance(x - 0.45, y - 0.53);
        var dark = Distance(x - 0.64, y - 0.41) - 0.35;
        return Smooth(0, 1.6 / height, Math.Min(lit, dark));
    });

    /// <summary>0 di <paramref name="from"/>, 1 di <paramref name="to"/>, dan melengkung halus di antaranya.</summary>
    public static double Smooth(double from, double to, double value)
    {
        var share = Math.Clamp((value - from) / (to - from), 0, 1);
        return share * share * (3 - 2 * share);
    }

    private static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);

    private static Mask Get(int shape, int height, int width, Func<double, double, double> strength)
    {
        if (!Made.TryGetValue((shape, height), out var mask)) mask = Made[(shape, height)] = new Mask(width, height, strength);
        return mask;
    }
}

/// <summary>Cahaya matahari dari atas kanvas: semburatnya, dan dua lapis berkas yang berputar berlawanan arah.</summary>
internal sealed class SunShine
{
    private const int Turn = 4096; // Banyaknya arah dalam satu putaran.
    private const double RaysReach = 1.5; // Berkasnya lebih panjang dari semburatnya.

    private static readonly byte[][] Beams = [CreateBeams(40), CreateBeams(41)];

    // Arah dan jarak setiap piksel dari mataharinya, untuk separuh kanannya. Separuh kirinya cerminannya.
    private ushort[] _angles = [];
    private ushort[] _distances = [];
    private int _columns;
    private double _above; // Tinggi matahari di atas kanvasnya, dalam piksel.

    /// <param name="x">Letak mendatarnya, dalam DIP.</param>
    /// <param name="above">Tingginya di atas kanvas, dalam DIP.</param>
    /// <param name="reach">Jauhnya semburat cahayanya, dalam DIP.</param>
    public void Draw(PixelCanvas canvas, double x, double above, double reach, Ink ink, double strength, double rays, double time)
    {
        var radius = (int)(reach * RaysReach * canvas.Scale);
        Prepare(radius, above * canvas.Scale);
        var glow = new int[radius + 1];
        var fall = new int[radius + 1];
        for (var i = 0; i <= radius; i++)
        {
            var share = (double)i / radius;
            var inner = Math.Min(1, share * RaysReach);
            glow[i] = (int)(255 * strength * (inner < 0.4 ? 1 - 1.55 * inner : 0.633 * (1 - inner)));
            fall[i] = (int)(255 * strength * rays * Math.Pow(1 - share, 1.4));
        }

        var levels = ink.Levels;
        var middle = (int)(x * canvas.Scale);
        // Berkedip pelan bergantian.
        var (first, second) = ((int)(256 * (0.8 + 0.2 * Math.Sin(time * 0.8))), (int)(256 * (0.8 + 0.2 * Math.Sin(time * 0.6 + 2))));
        var (forward, backward) = (Turned(time * 2.6), Turned(-time * 1.9));
        var (one, two) = (Beams[0], Beams[1]);
        for (var y = 0; y < Math.Min(canvas.Height, radius); y++)
        {
            var row = canvas.Row(y);
            var angles = _angles.AsSpan(y * _columns, _columns);
            var distances = _distances.AsSpan(y * _columns, _columns);
            for (var at = Math.Max(0, middle - radius); at < Math.Min(row.Length, middle + radius); at++)
            {
                var column = Math.Abs(at - middle);
                int distance = distances[column];
                if (distance > radius) continue;
                var angle = at < middle ? Turn / 2 - angles[column] : angles[column];
                var beam = Math.Min(255, one[(angle + forward) & (Turn - 1)] * first + two[(angle + backward) & (Turn - 1)] * second >> 8);
                var level = glow[distance];
                level += beam * fall[distance] * (255 - level) >> 16;
                row[at] = PixelCanvas.Over(row[at], levels[Math.Min(level, 255)]);
            }
        }

        static int Turned(double degrees) => (int)(degrees / 360 * Turn) & (Turn - 1);
    }

    private void Prepare(int radius, double above)
    {
        if (_columns > radius && _above == above) return;
        (_columns, _above) = (radius + 1, above);
        _angles = new ushort[_columns * _columns];
        _distances = new ushort[_columns * _columns];
        for (var y = 0; y < _columns; y++)
        {
            var down = y + 0.5 + above;
            for (var x = 0; x < _columns; x++)
            {
                _angles[y * _columns + x] = (ushort)(Math.Atan2(down, x + 0.5) / Math.Tau * Turn);
                _distances[y * _columns + x] = (ushort)Math.Min(ushort.MaxValue, Math.Sqrt(x * x + down * down));
            }
        }
    }

    /// <summary>Terang berkasnya di setiap arah, dari gabungan beberapa gelombang.</summary>
    private static byte[] CreateBeams(int seed)
    {
        var random = new Random(seed);
        var waves = new[] { 5, 8, 13, 19 }.Select(count => (Count: count, Phase: random.NextDouble() * Math.Tau)).ToArray();
        return Enumerable.Range(0, Turn).Select(i =>
            (byte)(255 * SkyShapes.Smooth(-0.1, 0.62, waves.Average(wave => Math.Cos(wave.Count * Math.Tau * i / Turn + wave.Phase))))).ToArray();
    }
}
