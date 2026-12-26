using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widget;

/// <summary>Kacanya: mengikuti yang ada di belakang widget selama tema Kaca dipakai.</summary>
public partial class MainWindow
{
    private const int GlassRoom = 32;  // Tambahan di sekeliling badannya, dalam piksel, karena buram dan beloknya mengambil warna dari sana.
    private const int GlassSpare = GlassCamera.Room - GlassRoom - Backdrop.Step; // Selama badannya belum keluar dari sini, yang diambil tidak perlu diganti.

    private static readonly TimeSpan MatchDelay = TimeSpan.FromMilliseconds(450);

    private readonly DispatcherTimer _matchTimer = new(DispatcherPriority.Background) { Interval = MatchDelay };
    private GlassCamera? _camera; // Hanya ada selama tema Kaca dipakai.
    private Int32Rect _aimed;
    private double _brightness;

    private void PrepareGlass()
    {
        var isNeeded = Appearance.Skin.IsSeeThrough && GlassCamera.IsAvailable;
        if (isNeeded == _camera is not null) return;
        _camera?.Dispose();
        _camera = isNeeded ? new GlassCamera(_handle, ShowBehind) : null;
        _art.Behind = null;
        AimGlass();
    }

    /// <summary>Mengambil gambar di tempat widgetnya sekarang dan di tempat tujuannya, kecuali selama mengecil.</summary>
    private void AimGlass()
    {
        if (_camera is null) return;
        if (!IsVisible || (_view == BarView && !_isBarTouched && !_shell.IsMoving))
        {
            _camera.Rest();
            _matchTimer.Stop();
            _art.Behind = null; // Yang lama sudah tidak cocok lagi waktu widgetnya dibuka nanti.
            return;
        }

        Native.GetWindowRect(_handle, out var window);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var goal = ShellRect(_view);
        var body = ToScreen(goal);
        var needed = ToScreen(Rect.Union(goal, new Rect(Shell.Margin.Left, Shell.Margin.Top, Shell.Width, Shell.Height)));
        var isEnough = _aimed.X <= needed.X && _aimed.Y <= needed.Y
            && _aimed.X + _aimed.Width >= needed.X + needed.Width && _aimed.Y + _aimed.Height >= needed.Y + needed.Height;
        var isTooMuch = (long)_aimed.Width * _aimed.Height > 2L * (needed.Width + 2 * GlassRoom) * (needed.Height + 2 * GlassRoom);
        if (!isEnough || isTooMuch) _aimed = Widen(needed);
        _camera.Aim(new Int32Rect(window.Left, window.Top, window.Width, window.Height), _aimed, body, Appearance.IsLight);

        Int32Rect ToScreen(Rect rect)
        {
            var (left, top) = ((int)Math.Floor(window.Left + rect.Left * scale), (int)Math.Floor(window.Top + rect.Top * scale));
            return new Int32Rect(left, top, (int)Math.Ceiling(rect.Width * scale) + 1, (int)Math.Ceiling(rect.Height * scale) + 1);
        }
    }

    /// <summary>
    /// Menambah tempat di sekelilingnya, sampai batas layarnya. Letaknya selalu kelipatan yang sama, supaya buramnya tidak
    /// bergetar selama widgetnya digeser.
    /// </summary>
    private static Int32Rect Widen(Int32Rect rect)
    {
        const int step = Backdrop.Step, room = GlassRoom + GlassSpare;
        var screens = Native.AllScreens();
        var left = Math.Max(screens.Left, Down(rect.X - room));
        var top = Math.Max(screens.Top, Down(rect.Y - room));
        var right = Math.Min(screens.Right, rect.X + rect.Width + room);
        var bottom = Math.Min(screens.Bottom, rect.Y + rect.Height + room);
        return new Int32Rect(left, top, Math.Max(step, Down(right - left)), Math.Max(step, Down(bottom - top)));

        static int Down(int value) => (int)Math.Floor(value / (double)step) * step;
    }

    /// <summary>Jendelanya baru dipindahkan, jadi yang ada di belakang kacanya juga lain.</summary>
    private void FollowGlass()
    {
        if (_camera is null || !IsVisible) return;
        AimGlass();
        _art.MoveGlass();
    }

    private void ShowBehind(Backdrop? behind)
    {
        var isFirst = _art.Behind is null;
        _art.Behind = behind;
        if (behind is null) return;
        _brightness = behind.Brightness;

        // Ada jarak di antara kedua batasnya, supaya temanya tidak bolak-balik di atas yang sedang-sedang saja.
        var isFitting = isFirst ? Appearance.IsLight == _brightness > 0.5 : Appearance.IsLight ? _brightness > 0.42 : _brightness < 0.58;
        if (isFitting) _matchTimer.Stop();
        else if (isFirst) MatchGlass(); // Widgetnya baru mulai membuka, jadi pergantiannya tidak akan terlihat.
        else if (!_matchTimer.IsEnabled) _matchTimer.Start();
    }

    /// <summary>Memakai kaca terang di atas yang terang, dan kaca gelap di atas yang gelap. Di sanalah kacanya paling bening.</summary>
    private void MatchGlass()
    {
        _matchTimer.Stop();
        Appearance.IsLightBehind = _brightness > 0.5;
        Appearance.Apply(_settings);
    }
}
