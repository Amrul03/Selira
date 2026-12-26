using System.Windows;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>Tempat suasana cuacanya digambar.</summary>
/// <param name="IsLight">Latarnya terang, jadi yang digambar harus lebih gelap supaya terlihat.</param>
/// <param name="IsSky">
/// Suasananya menjadi langit di luar tema Jendela. Selain itu hanya hiasan tipis di atas warna temanya.
/// </param>
/// <param name="IsGlass">Ada kaca di depannya, jadi butir hujannya menempel di sana.</param>
internal readonly record struct SceneBack(bool IsLight, bool IsSky = false, bool IsGlass = false);

/// <summary>
/// Menggambar suasana satu cuaca. Semua letaknya dihitung dari waktunya saja, jadi gerakannya boleh dihentikan dan
/// dilanjutkan kapan pun.
/// </summary>
internal sealed class WeatherPainter
{
    private const double SunAt = 0.64; // Di sela judul cuaca dan nama kotanya.
    private const double Slant = 0.15; // Hujannya sedikit miring tertiup angin.
    private const double SplashTime = 0.26;
    private const int MostDrops = 220;
    private const double SoftEdge = 16; // Hiasannya muncul perlahan di bawah garis pemisah panelnya.

    private static readonly Speck[] Specks = PlaceSpecks(MostDrops);
    private static readonly Ink White = new(Colors.White);

    private readonly SkyMix _mix;
    private readonly SceneBack _back;
    private readonly double _sun;
    private readonly double _stars;
    private readonly (Color, double)[] _sky;
    private readonly Ink _shine;
    private readonly Ink _cloud;
    private readonly Ink _rain;
    private readonly double _rainStrength;
    private readonly Ink _beadEdge;
    private readonly Ink _flake;
    private readonly Ink _mist;
    private readonly Ink _spark;
    private readonly Ink _flash;
    private readonly Ink _bolt;

    private readonly PixelCanvas _canvas;
    private SunShine? _sunShine;
    private Size _size;
    private double _pixel;

    /// <summary>Satu titik acak yang tetap: letak, tahap awal, dan jaraknya (0 jauh, 1 dekat).</summary>
    private readonly record struct Speck(double X, double Y, double Phase, double Depth);

    public WeatherPainter(SkyMix mix, bool isDay, SceneBack back)
    {
        (_mix, _back) = (mix, back);
        _canvas = new PixelCanvas(back.IsSky ? PixelFormats.Bgr32 : PixelFormats.Pbgra32);
        var clear = Math.Clamp(1 - mix.Cloud * 1.15, 0, 1);
        (_sun, _stars) = isDay ? (clear, 0.0) : (0.0, clear);
        var isWet = mix.Rain > 0;

        _sky = SkyColors(mix, back);
        _shine = back switch
        {
            { IsSky: true } => new Ink(Color.FromRgb(255, 247, 216), 0.92),
            { IsLight: true } => new Ink(Color.FromRgb(255, 194, 56), 0.6),
            _ => new Ink(Color.FromRgb(255, 206, 118), 0.42)
        };
        _cloud = back switch
        {
            { IsSky: true, IsLight: true } => isWet ? new Ink(Color.FromRgb(118, 138, 158), 0.42) : new Ink(Colors.White, 0.85),
            { IsSky: true } => new Ink(Color.FromRgb(150, 168, 198), isWet ? 0.2 : 0.26),
            { IsLight: true } => new Ink(Color.FromRgb(112, 142, 172), isWet ? 0.34 : 0.24),
            _ => new Ink(Color.FromRgb(196, 212, 236), isWet ? 0.17 : 0.15)
        };
        _rain = new Ink(back.IsLight ? back.IsSky ? Color.FromRgb(56, 86, 116) : Color.FromRgb(44, 104, 164) : Color.FromRgb(196, 222, 255));
        _rainStrength = (back is { IsLight: true, IsSky: true } ? 0.95 : 0.8) + 0.35 * mix.Rain;
        _beadEdge = new Ink(back.IsLight ? Color.FromRgb(60, 88, 118) : Color.FromRgb(190, 212, 240), back.IsLight ? 0.6 : 0.36);
        _flake = new Ink(back is { IsLight: true, IsSky: false } ? Color.FromRgb(120, 160, 205) : Colors.White, back.IsLight ? 0.75 : 0.8);
        _mist = back.IsLight && !back.IsSky ? new Ink(Color.FromRgb(116, 138, 160), 0.27) : new Ink(Color.FromRgb(226, 234, 244), back.IsLight ? 0.58 : 0.22);
        var isPale = back is { IsLight: true, IsSky: false };
        _spark = new Ink(isPale ? Color.FromRgb(190, 140, 40) : Color.FromRgb(255, 246, 220));
        _flash = isPale ? new Ink(Color.FromRgb(255, 226, 140), 0.4) : new Ink(Color.FromRgb(206, 222, 255), back.IsLight ? 0.75 : 0.3);
        _bolt = new Ink(back.IsLight ? Color.FromRgb(214, 150, 20) : Colors.White, 0.9);
    }

    /// <summary>Jarak antargambarnya. Yang jatuh cepat perlu lebih sering digambar daripada awan yang melintas pelan.</summary>
    public TimeSpan Interval => TimeSpan.FromMilliseconds(_mix.Rain > 0 || _mix.Snow > 0 ? 30 : 60);

    /// <summary>Memasang gambarnya di tempat seluas itu.</summary>
    /// <param name="pixel">Lebar satu piksel layar, dalam DIP.</param>
    /// <param name="time">Lamanya bergerak, dalam detik.</param>
    /// <param name="flow">0 selama diam, 1 selama bergerak penuh.</param>
    public void Show(DrawingContext drawing, Size size, double pixel, double time, double flow)
    {
        if (size.Width < 1 || size.Height < 1) return;
        (_size, _pixel) = (size, pixel);
        var image = Paint(time, flow);
        drawing.PushClip(new RectangleGeometry(new Rect(size)));
        drawing.DrawImage(image, new Rect(0, 0, image.Width, image.Height));
        drawing.Pop();
    }

    /// <summary>Memperbarui gambar yang sudah terpasang, tanpa menggambar ulang yang ada di sekitarnya.</summary>
    public void Move(double time, double flow)
    {
        if (_pixel > 0) Paint(time, flow);
    }

    private ImageSource Paint(double time, double flow)
    {
        _canvas.Begin(_size, _pixel);
        _canvas.Fill(_sky);
        // Berubah perlahan selama widgetnya membesar dari tampilan kecil ke panel.
        var spacious = SkyShapes.Smooth(60, 130, _size.Height);
        if (_sun > 0) DrawSun(time);
        if (_stars > 0) DrawNight(time, spacious);
        if (_mix.Cloud > 0) DrawClouds(time, spacious);
        if (_mix.Fog > 0) DrawFog(time);
        if (_mix.HasThunder) DrawThunder(time);
        if (_mix.Rain > 0) DrawRain(time, flow);
        if (_mix.Rain > 0 && (_back.IsSky || _back.IsGlass)) DrawBeads(time);
        if (_mix.Snow > 0) DrawSnow(time);
        if (_sun > 0) DrawMotes(time, flow);
        if (!_back.IsSky && spacious > 0) _canvas.FadeTop(SoftEdge * spacious);
        return _canvas.End();
    }

    /// <summary>
    /// Di tema Jendela ini langitnya. Di tema lain hanya semburat warna, yang hilang ke tepi atas dan bawahnya supaya
    /// menyatu dengan sekitarnya.
    /// </summary>
    private static (Color, double)[] SkyColors(SkyMix mix, SceneBack back)
    {
        if (back.IsSky)
        {
            // Langit siang tidak boleh lebih gelap dari ini, karena tulisan di atasnya gelap.
            var gloom = Math.Max(mix.Rain, mix.Fog * 0.5);
            Color Tone(Color clear, Color cloudy, Color dark) => PixelCanvas.Mix(PixelCanvas.Mix(clear, cloudy, mix.Cloud), dark, gloom);
            return back.IsLight
                ? [(Tone(Color.FromRgb(150, 207, 245), Color.FromRgb(196, 214, 228), Color.FromRgb(184, 199, 212)), 0),
                   (Tone(Color.FromRgb(230, 245, 254), Color.FromRgb(232, 239, 245), Color.FromRgb(218, 227, 235)), 1)]
                : [(Tone(Color.FromRgb(13, 24, 54), Color.FromRgb(24, 33, 54), Color.FromRgb(20, 27, 43)), 0),
                   (Tone(Color.FromRgb(46, 70, 118), Color.FromRgb(50, 66, 98), Color.FromRgb(44, 57, 80)), 1)];
        }
        var tint = (mix, back.IsLight) switch
        {
            ({ Rain: > 0 }, true) => Color.FromArgb(40, 70, 120, 170),
            ({ Rain: > 0 }, false) => Color.FromArgb(46, 86, 126, 184),
            ({ Cloud: > 0.6 }, true) => Color.FromArgb(24, 90, 116, 142),
            ({ Cloud: > 0.6 }, false) => Color.FromArgb(22, 150, 172, 204),
            (_, true) => Color.FromArgb(34, 88, 172, 240),
            _ => Color.FromArgb(34, 84, 146, 226)
        };
        var none = Color.FromArgb(0, tint.R, tint.G, tint.B);
        return [(none, 0), (tint, 0.3), (tint, 0.62), (none, 1)];
    }

    // ---- Cerah ----

    private void DrawSun(double time)
    {
        var rays = _back.IsSky ? 0.72 : _back.IsLight ? 0.62 : 0.76;
        (_sunShine ??= new SunShine()).Draw(_canvas, _size.Width * SunAt, above: 6, Math.Clamp(_size.Height * 1.35, 74, 210), _shine, _sun, rays, time);
    }

    /// <summary>Butiran kecil yang melayang naik di dalam cahayanya.</summary>
    private void DrawMotes(double time, double flow)
    {
        var count = Math.Clamp((int)(_size.Width * _size.Height / 5_000), 4, 16);
        for (var i = 0; i < count; i++)
        {
            var speck = Specks[i];
            var life = Fraction(speck.Phase + time / (7 + 5 * speck.Depth));
            var spot = new Point(_size.Width * (0.32 + 0.64 * speck.X) + 7 * Math.Sin(time * 0.7 + i), _size.Height * (1.05 - 1.1 * life));
            _canvas.Dot(spot, 0.8 + 1.1 * speck.Depth, _spark, Math.Sin(Math.PI * life) * (0.35 + 0.4 * speck.Depth) * _sun * flow);
        }
    }

    private void DrawNight(double time, double spacious)
    {
        var count = Math.Clamp((int)(_size.Width * _size.Height / 1_900), 9, 46);
        for (var i = 0; i < count; i++)
        {
            var speck = Specks[i];
            var twinkle = 0.62 + 0.38 * Math.Sin(time * (0.8 + 1.7 * speck.Phase) + 40 * speck.Phase);
            _canvas.Dot(new Point(_size.Width * speck.X, _size.Height * (0.04 + 0.86 * speck.Y)), 0.45 + 0.6 * speck.Depth, _spark,
                twinkle * _stars * (_back.IsLight ? 0.75 : 0.9));
        }

        if (spacious > 0)
        {
            // Di langit ukurannya besar dan redup, supaya tidak tampak seperti tombol. Selain itu di sela tulisannya.
            var radius = _back.IsSky ? 40 : 18;
            var middle = _back.IsSky ? new Point(_size.Width * 0.8, _size.Height * 0.36) : new Point(_size.Width * 0.68, 25);
            var moon = SkyShapes.Moon((int)(2 * radius * _canvas.Scale));
            _canvas.Stamp(moon, middle.X - radius, middle.Y - radius, _spark, spacious * _stars * (_back.IsLight ? 0.3 : 0.24));
        }

        // Sesekali bintang jatuh.
        const double every = 9, lasts = 0.75;
        var round = Math.Floor(time / every);
        var share = (time - round * every - 3) / lasts;
        if (share is <= 0 or >= 1) return;
        var from = new Point(_size.Width * (0.2 + 0.6 * Fraction(round * 0.618)), _size.Height * 0.08);
        var length = Math.Min(70, _size.Height * 0.8);
        var head = from + new Vector(length * share * 1.6, length * share * 0.55);
        _canvas.Line(head - new Vector(length * 0.5 * share, length * 0.17 * share), head, 1.3, _spark, 0, Math.Sin(Math.PI * share) * _stars);
    }

    // ---- Awan dan kabut ----

    private void DrawClouds(double time, double spacious)
    {
        // Awan kecil untuk tampilan kecil dan awan besar untuk panel, yang bergantian selama widgetnya membesar.
        if (spacious < 1) DrawRow(4, 30, 11, 1 - spacious);
        if (spacious > 0) DrawRow(6, 58, 38, spacious);

        void DrawRow(int most, double smallest, double extra, double strength)
        {
            var count = (int)Math.Ceiling(_mix.Cloud * most);
            for (var i = 0; i < count; i++)
            {
                var speck = Specks[i + 7];
                var height = smallest + extra * speck.Depth;
                var width = height * SkyShapes.CloudShape;
                // Melintas pelan, lalu masuk lagi dari sisi kiri.
                var span = _size.Width + width;
                var x = Fraction((i + 0.35 * speck.X) / count + time * (3.5 + 4 * speck.Depth) / span) * span - width;
                var y = _size.Height * (_mix.Rain > 0 || _mix.Snow > 0 ? -0.22 + 0.2 * speck.Y : -0.12 + 0.5 * speck.Y);
                _canvas.Stamp(SkyShapes.Cloud(i, (int)(height * _canvas.Scale)), x, y, _cloud, strength * (0.65 + 0.35 * speck.Depth));
            }
        }
    }

    /// <summary>Beberapa lapis kabut yang bergeser pelan ke kiri dan ke kanan.</summary>
    private void DrawFog(double time)
    {
        var levels = _mist.Levels;
        var across = new int[_canvas.Width];
        for (var i = 0; i < 4; i++)
        {
            var speck = Specks[i + 20];
            var middle = 0.5 + 0.42 * Math.Sin(time * (0.09 + 0.07 * speck.Depth) + 9 * speck.Phase);
            for (var x = 0; x < across.Length; x++) across[x] = (int)(256 * Bump(((x + 0.5) / across.Length - middle) / 0.6));
            var strength = _mix.Fog * (0.7 + 0.3 * Math.Sin(time * 0.35 + i));
            for (var y = 0; y < _canvas.Height; y++)
            {
                var down = (int)(255 * strength * Bump(((y + 0.5) / _canvas.Height - 0.2 - 0.24 * i) / 0.28));
                if (down <= 0) continue;
                var row = _canvas.Row(y);
                for (var x = 0; x < across.Length; x++) row[x] = PixelCanvas.Over(row[x], levels[across[x] * down >> 8]);
            }
        }

        static double Bump(double away) => Math.Abs(away) >= 1 ? 0 : (1 - away * away) * (1 - away * away);
    }

    // ---- Hujan, petir, dan salju ----

    private void DrawRain(double time, double flow)
    {
        var isDrizzle = _mix.Rain < 0.35;
        var count = Math.Min(MostDrops, (int)(_size.Width * _size.Height / 480 * _mix.Rain + _size.Width / 30));
        // Selama diam, hujannya tinggal samar seperti di dalam gambar.
        var strength = _rainStrength * (0.45 + 0.55 * flow);
        for (var i = 0; i < count; i++)
        {
            var speck = Specks[i];
            var speed = isDrizzle ? 110 + 90 * speck.Depth : 230 + 250 * speck.Depth;
            var length = isDrizzle ? 3 + 3 * speck.Depth : (8 + 13 * speck.Depth) * (0.75 + 0.45 * _mix.Rain);
            var fall = (_size.Height + length) / speed;
            var cycle = fall * (1.1 + 0.4 * speck.Phase);
            var now = time / cycle + speck.Phase;
            var (round, passed) = (Math.Floor(now), Fraction(now) * cycle);
            // Setiap kali jatuh di tempat yang lain.
            double Column(double turn) => Fraction(speck.X + turn * 0.618) * (_size.Width + 20) - 6;
            if (passed < fall)
            {
                var (x, y) = (Column(round), passed * speed);
                var bright = strength * (0.26 + 0.4 * speck.Depth);
                _canvas.Line(new Point(x - Slant * (y - length), y - length), new Point(x - Slant * y, y), 0.8 + 0.7 * speck.Depth, _rain, 0.35 * bright, bright);
            }
            if (isDrizzle || speck.Depth < 0.45) continue;

            // Pecah di tepi bawah menjadi dua percikan kecil, sementara tetes berikutnya sudah jatuh.
            var share = (passed < fall ? passed + cycle - fall : passed - fall) / SplashTime;
            if (share >= 1) continue;
            var foot = Column(passed < fall ? round - 1 : round) - Slant * _size.Height;
            foreach (var side in new[] { -1, 1 })
            {
                var spot = new Point(foot + side * (1.5 + 5 * share), _size.Height - 1 - 10 * share * (1 - share) * (1 + speck.Phase));
                _canvas.Dot(spot, 0.9, _rain, 0.6 * (1 - share) * flow);
            }
        }
    }

    /// <summary>Butir air di kacanya: menempel, membesar, lalu meluncur turun dan meninggalkan jejak basah.</summary>
    private void DrawBeads(double time)
    {
        var count = Math.Clamp((int)(_size.Width * _size.Height / 3_600 * (0.35 + 0.65 * _mix.Rain)), 5, 34);
        for (var i = 0; i < count; i++)
        {
            const double slides = 0.72; // Selama ini hanya menempel.
            var speck = Specks[MostDrops - 1 - i];
            var now = time / (6 + 8 * speck.Phase) + speck.X * 7;
            var (round, life) = (Math.Floor(now), Fraction(now));
            var radius = (1.3 + 1.9 * speck.Depth) * Math.Min(1, 0.35 + life * 2.2);
            var share = Math.Clamp((life - slides) / (1 - slides), 0, 1);
            var top = _size.Height * (0.04 + 0.75 * Fraction(speck.Y + round * 0.382));
            var x = _size.Width * Fraction(speck.X * 3.7 + round * 0.618) + 1.2 * Math.Sin(share * 9 + i) * share;
            var y = top + (14 + 50 * speck.Depth) * share * share;
            var strength = Math.Min(1, life * 12) * (1 - share * share);
            var tall = radius * (1.12 + 0.35 * share);
            if (share > 0) _canvas.Line(new Point(x, top), new Point(x, y), radius * 0.9, White, 0, strength * (_back.IsLight ? 0.45 : 0.14));
            // Butir air membalik yang ada di belakangnya, jadi bagian bawahnya lebih terang dari atasnya.
            _canvas.Ellipse(new Point(x, y), radius + 0.3, tall + 0.3, _beadEdge, strength, strength * 0.5);
            _canvas.Ellipse(new Point(x, y + 0.2), radius - 0.3, tall - 0.4, White, strength * 0.12, strength * (_back.IsLight ? 0.95 : 0.55));
            _canvas.Dot(new Point(x - radius * 0.32, y - radius * 0.42), radius * 0.26, White, strength);
        }
    }

    /// <summary>Sekali setiap beberapa detik langitnya menyala dua kali berturut-turut.</summary>
    private void DrawThunder(double time)
    {
        const double every = 6.5;
        var round = Math.Floor(time / every);
        var passed = time - round * every - 1.6 - 1.8 * Fraction(round * 0.618);
        if (passed is < 0 or > 1.1) return;
        var light = Math.Exp(-passed * 9) + (passed > 0.2 ? 0.75 * Math.Exp(-(passed - 0.2) * 7) : 0);
        _canvas.Cover(_flash, light);
        if (light < 0.12) return;

        var at = new Point(_size.Width * (0.42 + 0.4 * Fraction(round * 0.618 + 0.3)), -2);
        for (var i = 1; i <= 6; i++)
        {
            var speck = Specks[(int)(Math.Abs(round) * 7 + i) % MostDrops];
            var next = new Point(at.X + (i % 2 == 0 ? 9 : -12) * (0.6 + 0.7 * speck.X), _size.Height * 0.8 * i / 6);
            _canvas.Line(at, next, 1.9 - 0.2 * i, _bolt, light, light);
            if (i == 3) _canvas.Line(next, next + new Vector(13, _size.Height * 0.16), 0.9, _bolt, light, 0); // Cabangnya.
            at = next;
        }
    }

    private void DrawSnow(double time)
    {
        var count = Math.Min(MostDrops, (int)(_size.Width * _size.Height / 800 * _mix.Snow) + 6);
        for (var i = 0; i < count; i++)
        {
            var speck = Specks[i];
            var y = Fraction(speck.Y + time * (13 + 20 * speck.Depth) / (_size.Height + 8)) * (_size.Height + 8) - 4;
            var x = _size.Width * speck.X + 7 * Math.Sin(time * (0.5 + speck.Phase) + 20 * speck.Phase);
            _canvas.Dot(new Point(x, y), 0.8 + 1.5 * speck.Depth, _flake, 0.45 + 0.55 * speck.Depth);
        }
    }

    private static Speck[] PlaceSpecks(int count)
    {
        var random = new Random(23);
        // Letak mendatarnya disebar rata (urutan nisbah emas), karena acak murni meninggalkan tempat kosong yang mencolok.
        return Enumerable.Range(1, count).Select(i => new Speck(Fraction(i * 0.618034), random.NextDouble(), random.NextDouble(), random.NextDouble())).ToArray();
    }

    private static double Fraction(double value) => value - Math.Floor(value);
}
