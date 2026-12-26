using System.Windows.Media;

namespace Widget;

/// <summary>
/// Sekumpulan angka yang bergerak bersama ke tujuannya seperti ditarik pegas. Tujuannya boleh diganti di tengah jalan:
/// gerakannya menyambung dari kecepatan saat itu, jadi tidak tersentak. Hanya dipakai dari thread UI.
/// </summary>
internal sealed class Spring
{
    private const double LongestStep = 0.004; // Langkah hitungan yang pendek menjaga gerakannya tetap stabil.
    private const double LongestFrame = 0.05;
    private const double SmallestSpeed = 20; // Per satuan ketelitiannya.

    private static readonly List<Spring> Moving = [];
    private static TimeSpan? _lastFrame;

    private readonly Action<double[]> _apply;
    private readonly double[] _values;
    private readonly double[] _speeds;
    private readonly double[] _targets;
    private readonly double _precision;
    private double _stiffness;
    private double _friction;

    /// <param name="apply">Dipanggil dengan angka yang baru pada setiap bingkai selama bergerak.</param>
    /// <param name="precision">Jarak ke tujuan yang sudah dianggap sampai. Bawaannya cocok untuk ukuran di layar.</param>
    public Spring(int count, Action<double[]> apply, double precision = 0.05)
    {
        _apply = apply;
        _precision = precision;
        _values = new double[count];
        _speeds = new double[count];
        _targets = new double[count];
        SetPace(Pace.Quick);
    }

    /// <summary>Seconds kira-kira lamanya bergerak. Bounce 0 berhenti tepat di tujuan, 0.3 agak memantul.</summary>
    public readonly record struct Pace(double Seconds, double Bounce)
    {
        /// <summary>Tampilan kecil.</summary>
        public static readonly Pace Quick = new(0.36, 0.24);

        /// <summary>Panel; pantulan sebesar tampilan kecil akan terlihat berlebihan.</summary>
        public static readonly Pace Large = new(0.42, 0.12);

        /// <summary>Isi yang ikut bergeser, tanpa pantulan.</summary>
        public static readonly Pace Smooth = new(0.42, 0);

        /// <summary>Berpindah tempat di layar.</summary>
        public static readonly Pace Travel = new(0.55, 0.14);
    }

    public bool IsMoving => Moving.Contains(this);

    public void MoveTo(Pace pace, params double[] targets)
    {
        if (!Motion.Enabled)
        {
            JumpTo(targets);
            return;
        }
        SetPace(pace);
        targets.CopyTo(_targets, 0);
        Start();
    }

    /// <summary>Langsung berada di tujuan, tanpa gerakan.</summary>
    public void JumpTo(params double[] targets)
    {
        Moving.Remove(this);
        targets.CopyTo(_targets, 0);
        targets.CopyTo(_values, 0);
        Array.Clear(_speeds);
        _apply(_values);
    }

    /// <summary>Dorongan sesaat. Angkanya menjauh sebentar lalu kembali ke tujuannya.</summary>
    public void Push(params double[] speeds)
    {
        if (!Motion.Enabled) return;
        for (var i = 0; i < _speeds.Length; i++) _speeds[i] += speeds[i];
        Start();
    }

    /// <summary>Berhenti di tempat sekarang.</summary>
    public void Stop()
    {
        Moving.Remove(this);
        Array.Clear(_speeds);
    }

    /// <summary>Menerapkan ulang angka yang sekarang, setelah hal lain yang memengaruhinya berubah.</summary>
    public void Refresh() => _apply(_values);

    private void SetPace(Pace pace)
    {
        var frequency = 2 * Math.PI / pace.Seconds;
        _stiffness = frequency * frequency;
        _friction = 2 * (1 - pace.Bounce) * frequency;
    }

    private void Start()
    {
        if (IsMoving) return;
        if (Moving.Count == 0)
        {
            _lastFrame = null;
            CompositionTarget.Rendering -= OnFrame; // Kalau semua pegas dihentikan dari luar, langganannya masih ada.
            CompositionTarget.Rendering += OnFrame;
        }
        Moving.Add(this);
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return; // WPF kadang memanggil dua kali untuk bingkai yang sama.
        var seconds = _lastFrame is { } last ? Math.Min((time - last).TotalSeconds, LongestFrame) : 1 / 60.0;
        _lastFrame = time;
        foreach (var spring in Moving.ToArray()) spring.Advance(seconds);
        if (Moving.Count == 0) CompositionTarget.Rendering -= OnFrame;
    }

    private void Advance(double seconds)
    {
        for (var left = seconds; left > 0; left -= LongestStep)
        {
            var step = Math.Min(left, LongestStep);
            for (var i = 0; i < _values.Length; i++)
            {
                _speeds[i] += (_stiffness * (_targets[i] - _values[i]) - _friction * _speeds[i]) * step;
                _values[i] += _speeds[i] * step;
            }
        }

        var hasArrived = true;
        for (var i = 0; i < _values.Length; i++)
        {
            hasArrived &= Math.Abs(_targets[i] - _values[i]) < _precision && Math.Abs(_speeds[i]) < SmallestSpeed * _precision;
        }
        if (hasArrived)
        {
            Moving.Remove(this);
            _targets.CopyTo(_values, 0);
            Array.Clear(_speeds);
        }
        _apply(_values);
    }
}
