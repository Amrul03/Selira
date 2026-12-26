using System.Windows.Input;

namespace Widget;

/// <summary>
/// Mengubah putaran roda atau usapan touchpad menjadi langkah. Satu gerakan menghasilkan paling banyak satu langkah, karena
/// touchpad masih mengirim sisa gerakannya setelah jarinya diangkat.
/// </summary>
internal sealed class WheelGesture
{
    private const long PauseMs = 180; // Diam selama ini berarti gerakan berikutnya sudah gerakan baru.
    private const int Enough = Mouse.MouseWheelDeltaForOneLine / 2;

    private int _distance;
    private long _movedAt = long.MinValue / 2;
    private bool _isSpent;

    /// <returns>1 atau -1 sesuai arahnya, atau 0 kalau belum menjadi langkah.</returns>
    public int Add(int delta, long now)
    {
        if (now - _movedAt > PauseMs) (_distance, _isSpent) = (0, false);
        _movedAt = now;
        _distance += delta;
        if (_isSpent || Math.Abs(_distance) < Enough) return 0;
        _isSpent = true;
        return Math.Sign(_distance);
    }
}
