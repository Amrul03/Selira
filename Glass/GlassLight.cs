using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>
/// Cahaya lembut di dalam kacanya, yang mengikuti kursor dan ikut menerangi tepi di dekatnya. Terpisah dari badannya, jadi
/// selama kursornya bergerak hanya bagian kecil ini yang digambar ulang.
/// </summary>
internal sealed class GlassLight : FrameworkElement
{
    private const double Reach = 96;   // Dalam DIP.
    private const double RimWidth = 5; // Dalam DIP.
    private const float Strongest = 0.8f;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(15); // Cukup halus, juga di layar yang lebih cepat dari 60 Hz.
    private static readonly Spring.Pace Trailing = new(0.24, 0);
    private static readonly Spring.Pace Fading = new(0.4, 0);

    private readonly PixelCanvas _canvas = new(PixelFormats.Pbgra32);
    private readonly Spring _at;
    private readonly Spring _power;
    private Point? _cursor;   // Seperti letak lainnya di sini, diukur dari pojok jendelanya.
    private Point _middle;    // Sedikit tertinggal dari kursornya, supaya terasa cair.
    private double _strength; // 0 selama tidak disentuh, 1 selama disentuh, dan lebih dari itu sebentar setelah diklik.
    private Point _body;
    private CornerRadius _corners;
    private bool _isUsed;
    private bool _isBright;
    private bool _isLit;
    private long _drawnAt;

    public GlassLight()
    {
        IsHitTestVisible = false;
        _at = new Spring(2, at =>
        {
            _middle = new Point(at[0], at[1]);
            Redraw();
        }, 0.5);
        _power = new Spring(1, power =>
        {
            _strength = Math.Max(0, power[0]);
            Redraw();
        }, 0.01);
    }

    /// <param name="isUsed">Hanya kaca yang menyimpan cahaya; bahan lain tidak memakainya.</param>
    /// <param name="isBright">Kacanya sudah terang, jadi cahayanya harus lebih kuat supaya terlihat.</param>
    public void Suit(bool isUsed, bool isBright)
    {
        (_isUsed, _isBright) = (isUsed, isBright);
        InvalidateVisual();
    }

    /// <summary>Mengikuti letak dan bentuk badannya yang sekarang.</summary>
    public void Place(Point body, CornerRadius corners)
    {
        (_body, _corners) = (body, corners);
        if (_isUsed && _strength > 0) InvalidateVisual();
    }

    public void Follow(Point cursor)
    {
        if (!_isUsed) return;
        var isNew = _cursor is null || _strength <= 0;
        _cursor = cursor;
        if (isNew) _at.JumpTo(cursor.X, cursor.Y);
        else _at.MoveTo(Trailing, cursor.X, cursor.Y);
    }

    public void Turn(bool isLit)
    {
        if (isLit == _isLit) return;
        _isLit = isLit;
        if (_isUsed && IsVisible) _power.MoveTo(Fading, isLit ? 1 : 0);
        else _power.JumpTo(isLit ? 1 : 0);
    }

    /// <summary>Menyala lebih terang sebentar, karena baru diklik.</summary>
    public void Flash()
    {
        if (_isUsed && _isLit) _power.Push(48);
    }

    private void Redraw()
    {
        if ((_at.IsMoving || _power.IsMoving) && Stopwatch.GetElapsedTime(_drawnAt) < Pause) return;
        _drawnAt = Stopwatch.GetTimestamp();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (!_isUsed || _cursor is null || _strength <= 0) return;
        var pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (width, height) = ((int)Math.Round(ActualWidth / pixel), (int)Math.Round(ActualHeight / pixel));
        var (x, y) = ((float)((_middle.X - _body.X) / pixel), (float)((_middle.Y - _body.Y) / pixel));
        var reach = (float)(Reach / pixel);
        var (left, right) = (Math.Max(0, (int)(x - reach)), Math.Min(width, (int)(x + reach) + 1));
        var (top, bottom) = (Math.Max(0, (int)(y - reach)), Math.Min(height, (int)(y + reach) + 1));
        if (left >= right || top >= bottom) return;

        var area = new Rect(left * pixel, top * pixel, (right - left) * pixel, (bottom - top) * pixel);
        _canvas.Begin(area.Size, pixel);
        for (var row = 0; row < _canvas.Height; row++) DrawRow(_canvas.Row(row), left, top + row, width, height, x, y, reach, pixel);
        var image = _canvas.End();
        drawing.PushClip(new RectangleGeometry(area));
        drawing.DrawImage(image, new Rect(area.X, area.Y, image.Width, image.Height));
        drawing.Pop();
    }

    private void DrawRow(Span<uint> row, int left, int y, int width, int height, float middleX, float middleY, float reach, double pixel)
    {
        var inside = (float)_strength * (_isBright ? 0.38f : 0.18f);
        var rim = (float)_strength * (_isBright ? 0.75f : 0.6f);
        var rimWidth = (float)(RimWidth / pixel);
        var down = Math.Min(y, height - 1 - y) + 0.5f;
        var radius = (float)((y < height / 2 ? _corners.TopLeft : _corners.BottomLeft) / pixel);
        var awayY = y + 0.5f - middleY;
        for (var i = 0; i < row.Length; i++)
        {
            var x = left + i;
            var awayX = x + 0.5f - middleX;
            var near = 1 - (awayX * awayX + awayY * awayY) / (reach * reach);
            if (near <= 0)
            {
                row[i] = 0;
                continue;
            }

            var across = Math.Min(x, width - 1 - x) + 0.5f;
            var depth = Math.Min(across, down);
            var cover = 1f;
            if (across < radius && down < radius)
            {
                depth = radius - MathF.Sqrt((radius - across) * (radius - across) + (radius - down) * (radius - down));
                cover = Math.Clamp(depth + 0.5f, 0, 1);
            }
            var edge = Math.Clamp(1 - depth / rimWidth, 0, 1);
            var strength = near * (near * inside + edge * edge * rim);
            row[i] = (uint)(255 * cover * Math.Min(strength, Strongest) + 0.5f) * 0x01010101; // Putih.
        }
    }
}
