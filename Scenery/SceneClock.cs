using System.Diagnostics;
using System.Windows.Threading;

namespace Widget;

/// <summary>
/// Waktu untuk suasana cuaca. Berjalan selama ada yang melihatnya, lalu melambat sampai diam, supaya widget yang selalu
/// terbuka tidak membebani laptop.
/// </summary>
internal sealed class SceneClock
{
    private const double Starting = 0.35; // Lamanya sampai bergerak penuh, dalam detik.
    private const double Settling = 1.2;  // Lamanya melambat sampai diam.
    private const double LongestStep = 0.1;

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private long _last;
    private long _until;

    public SceneClock() => _timer.Tick += (_, _) => Advance();

    /// <summary>Saatnya menggambar suasananya lagi.</summary>
    public event Action? Ticked;

    /// <summary>Lamanya sudah bergerak, dalam detik.</summary>
    public double Time { get; private set; }

    /// <summary>0 selama diam, 1 selama bergerak penuh.</summary>
    public double Flow { get; private set; }

    public TimeSpan Interval
    {
        set => _timer.Interval = value;
    }

    /// <param name="time">Diam lagi setelah selama ini. Kalau kosong, terus bergerak sampai diminta berhenti.</param>
    public void Play(TimeSpan? time)
    {
        if (!Motion.Enabled) return;
        var now = Stopwatch.GetTimestamp();
        _until = time is { } wait ? now + (long)(wait.TotalSeconds * Stopwatch.Frequency) : long.MaxValue;
        if (_timer.IsEnabled) return;
        _last = now;
        _timer.Start();
    }

    /// <summary>Berhenti seketika, karena tidak ada lagi yang melihatnya.</summary>
    public void Stop() => _timer.Stop();

    private void Advance()
    {
        var now = Stopwatch.GetTimestamp();
        var step = Math.Min((double)(now - _last) / Stopwatch.Frequency, LongestStep);
        _last = now;
        Flow = Math.Clamp(Flow + (now < _until ? step / Starting : -step / Settling), 0, 1);
        Time += step * Flow;
        if (Flow <= 0) _timer.Stop();
        Ticked?.Invoke();
    }
}
