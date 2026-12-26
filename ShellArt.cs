using System.Windows;

namespace Widget;

/// <summary>Menggerakkan badan widget: hiasan yang menggantung, tirai, halaman yang dibalik, dan cahayanya.</summary>
internal sealed class ShellArt
{
    private const double Fine = 0.002;   // Ketelitian untuk angka dari 0 sampai 1.
    private const double OpenHangAt = 88; // Letak hiasannya selama terbuka, dalam persen.

    private static readonly Spring.Pace Sway = new(0.85, 0.8);
    private static readonly Spring.Pace Drape = new(0.62, 0.1);
    private static readonly Spring.Pace Page = new(0.6, 0);

    private readonly ShellLayer _back;
    private readonly GlassLight _light;
    private readonly ShellLayer _front;
    private readonly ShellPose _pose = new();
    private readonly Spring _mood;
    private readonly Spring _hang;
    private readonly Spring _swing;
    private readonly Spring _curtain;
    private readonly Spring _turn;
    private Skin _skin;
    private bool _isOpen;
    private bool _isTouched;
    private bool _isPlaying;
    private bool _isLit;

    public ShellArt(ShellLayer back, GlassLight light, ShellLayer front, Skin skin)
    {
        (_back, _light, _front, _skin) = (back, light, front, skin);
        _mood = new Spring(2, mood =>
        {
            (_pose.Playing, _pose.Glow) = (Math.Clamp(mood[0], 0, 1), Math.Clamp(mood[1], 0, 1));
            Draw();
        }, Fine);
        _hang = new Spring(2, hang =>
        {
            (_pose.HangLength, _pose.HangAt) = (Math.Max(0, hang[0]), hang[1] / 100);
            Draw();
        });
        _swing = new Spring(1, angle =>
        {
            _pose.Swing = angle[0];
            Draw();
        }, 0.2);
        _curtain = new Spring(1, share =>
        {
            _pose.Curtain = share[0];
            Draw();
        }, Fine);
        _turn = new Spring(1, share =>
        {
            _pose.Turn = Math.Clamp(share[0], 0, 1);
            Draw();
        }, Fine);
        _curtain.JumpTo(1);
        _turn.JumpTo(1);
        Hang();
    }

    public Skin Skin
    {
        set
        {
            _skin = value;
            _pose.Glass = value.IsSeeThrough ? _pose.Glass ?? new GlassPainter() : null;
            _light.Suit(value.IsSeeThrough, Appearance.IsLight);
            Hang();
        }
    }

    /// <summary>Yang ada di belakang widget, untuk bahan yang tembus pandang. Kosong selama belum diketahui.</summary>
    public Backdrop? Behind
    {
        get => _pose.Glass?.Behind;
        set
        {
            if (_pose.Glass is not { } glass) return;
            var isUsual = glass.Behind is not null && value is not null;
            glass.Behind = value;
            if (isUsual) MoveGlass();
            else Draw();
        }
    }

    /// <summary>Menggambar ulang kacanya saja, setelah widgetnya pindah atau yang di belakangnya berubah.</summary>
    public void MoveGlass()
    {
        if (_pose.Glass is { Behind: not null } glass && _pose.Openness > 0) glass.Move(_back.Place);
    }

    /// <summary>Langit menurut cuacanya, untuk tema yang memperlihatkan langit.</summary>
    public WeatherPainter? Sky
    {
        set
        {
            _pose.Sky = value;
            _back.InvalidateVisual();
        }
    }

    public void MoveSky(SceneClock clock)
    {
        (_pose.SkyTime, _pose.SkyFlow) = (clock.Time, clock.Flow);
        _pose.Sky?.Move(clock.Time, clock.Flow);
    }

    /// <summary>Mengikuti letak dan ukuran badannya yang sekarang.</summary>
    /// <param name="corner">Pojok kiri atas badannya di dalam jendela.</param>
    public void Place(Point corner, CornerRadius corners, double openness, bool isAtBottom)
    {
        (_pose.Corners, _pose.Openness, _pose.IsAtBottom) = (corners, openness, isAtBottom);
        _light.Place(corner, corners);
        Draw();
    }

    /// <summary>Cahaya di dalam kacanya mengikuti kursor.</summary>
    public void Follow(Point cursor) => _light.Follow(cursor);

    public void Flash() => _light.Flash();

    /// <summary>Menyesuaikan hiasannya dengan keadaan widget: terbuka, mengecil, atau sedang disentuh kursor.</summary>
    public void Pose(bool isOpen, bool isTouched)
    {
        if ((isOpen, isTouched) == (_isOpen, _isTouched)) return;
        var hasSwitched = isOpen != _isOpen;
        (_isOpen, _isTouched) = (isOpen, isTouched);
        Hang();
        if (hasSwitched)
        {
            if (_back.IsVisible) _curtain.MoveTo(Drape, isOpen ? 0 : 1);
            else _curtain.JumpTo(isOpen ? 0 : 1);
            Swing(isOpen ? -150 : 90);
            if (isOpen) TurnPage();
        }
        else if (isTouched)
        {
            Swing(130);
        }
    }

    public void SetMood(bool isPlaying, bool isLit)
    {
        if ((isPlaying, isLit) == (_isPlaying, _isLit)) return;
        (_isPlaying, _isLit) = (isPlaying, isLit);
        _light.Turn(isLit);
        double[] mood = [isPlaying ? 1 : 0, isLit ? 1 : 0];
        if (_back.IsVisible) _mood.MoveTo(Spring.Pace.Smooth, mood);
        else _mood.JumpTo(mood);
    }

    /// <summary>Bereaksi terhadap lagu yang berganti atau widget yang baru dipindahkan.</summary>
    public void React(int direction)
    {
        Swing(150 * direction);
        if (!_isOpen || !_back.IsVisible) return;
        _curtain.Push(0.5);
        TurnPage();
    }

    /// <summary>Hiasannya tertinggal di belakang selama widgetnya digeser.</summary>
    public void Drag(double distance) => Swing(Math.Clamp(distance * 14, -120, 120));

    private void Hang()
    {
        var (resting, touched, open) = _skin.Hang;
        double[] hang = [_isOpen ? open : _isTouched ? touched : resting, _isOpen ? OpenHangAt : 50];
        if (_back.IsVisible) _hang.MoveTo(Spring.Pace.Quick, hang);
        else _hang.JumpTo(hang);
    }

    private void Swing(double push)
    {
        if (!_back.IsVisible || _skin.Hang.Resting <= 0) return;
        _swing.MoveTo(Sway, 0);
        _swing.Push(push);
    }

    private void TurnPage()
    {
        if (!_back.IsVisible) return;
        _turn.JumpTo(0);
        _turn.MoveTo(Page, 1);
    }

    private void Draw()
    {
        _back.Show(_skin, _pose);
        _front.Show(_skin, _pose);
    }
}
