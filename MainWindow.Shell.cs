using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Widget.Services;

namespace Widget;

/// <summary>Bagian widget yang terlihat (Shell): ukurannya, gerakannya, dan letaknya di layar.</summary>
public partial class MainWindow
{
    // Ruang kosong di sekeliling jendela, supaya pantulan animasi tidak terpotong dan garisnya bisa sampai ke tepi layar.
    private const double Slack = Placement.Margin + 2;

    private const long AwakeMs = 5_000;
    private const int StillWithin = 3; // Dalam piksel.
    private const double DragThreshold = 5;
    private const double ClosedHeight = 12; // Setinggi ini badannya masih berbentuk seperti saat mengecil, lalu berubah sampai OpenHeight.
    private const double OpenHeight = 34;

    private static readonly TimeSpan WakeDelay = TimeSpan.FromMilliseconds(110); // Kursor yang hanya lewat tidak membukanya.
    private static readonly TimeSpan RestDelay = TimeSpan.FromMilliseconds(1_200);

    private Spring _shell = null!; // Kiri, atas, lebar, dan tinggi Shell di dalam jendela. Semuanya diisi oleh PrepareShell.
    private Spring _window = null!; // Letak jendela di layar, dalam piksel.
    private Spring _hosts = null!; // Tinggi CalendarHost dan MusicHost.
    private ShellArt _art = null!;
    private DispatcherTimer _wakeTimer = null!;
    private DispatcherTimer _restTimer = null!;

    private Size _area;        // Area kerja layar tempat widget berada, dalam DIP.
    private Rect _frame;       // Letak jendela di area kerja itu, dalam DIP.
    private Position? _placed; // Posisi yang sudah diterapkan.
    private bool _isHovered;   // Tetap benar sebentar setelah kursor pergi.
    private bool _isBarTouched;
    private bool _isLit;       // Kursor sedang di atasnya.
    private long _awakeUntil;
    private Native.POINT? _idleCursor; // Letak kursor saat widgetnya muncul sendiri, selama kursornya belum bergerak.

    private enum Drag { None, Pressed, Moving }

    private Drag _drag;
    private Native.POINT _dragCursor;
    private Native.RECT _dragWindow;
    private int _dragX;

    private void PrepareShell()
    {
        _art = new ShellArt(ShellBack, ShellLight, ShellFront, Appearance.Skin);
        ShellBack.MouseLeftButtonUp += Open_Click; // Termasuk hiasan yang keluar dari badannya.
        _shell = new Spring(4, PlaceShell);
        _window = new Spring(2, at => Native.SetWindowPos(_handle, IntPtr.Zero, (int)Math.Round(at[0]), (int)Math.Round(at[1]), 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE));
        _hosts = new Spring(2, heights =>
        {
            SetHeight(CalendarHost, heights[0]);
            SetHeight(MusicHost, heights[1]);
        });
        _wakeTimer = new DispatcherTimer(WakeDelay, DispatcherPriority.Input, (_, _) => Wake(), Dispatcher) { IsEnabled = false };
        _restTimer = new DispatcherTimer(RestDelay, DispatcherPriority.Input, (_, _) => Rest(), Dispatcher) { IsEnabled = false };
        _matchTimer.Tick += (_, _) => MatchGlass();
        IsVisibleChanged += (_, _) => AimGlass();
    }

    private static void SetHeight(FrameworkElement host, double height)
    {
        host.Height = Math.Max(0, height);
        SetVisible(host, height > 0);
    }

    // ---- Tema ----

    /// <summary>Beberapa tema mengikuti jam atau setelan Windows, yang bisa berubah kapan saja.</summary>
    private void RefreshLook()
    {
        Appearance.Apply(_settings);
        PrepareGlass();
    }

    private void WearSkin()
    {
        _art.Skin = Appearance.Skin;
        PrepareGlass();
        ArrangeViews(); // Bingkainya bisa lebih tebal atau lebih tipis dari tema sebelumnya.
    }

    // ---- Mengecil dan melebar ----

    private bool IsInUse => !_settings.AutoMinimize || _isHovered || _menu.IsOpen || _drag == Drag.Moving
        || Environment.TickCount64 < _awakeUntil;

    /// <summary>Tetap tampil sebentar walaupun kursornya tidak di sini.</summary>
    private void StayAwake() => _awakeUntil = Environment.TickCount64 + AwakeMs;

    /// <summary>Muncul sebentar karena ada yang berubah. Kalau sedang disentuh, pengguna sudah melihatnya.</summary>
    private void Peek()
    {
        if (!_settings.PeekOnChange || _isHovered) return;
        if (_view == BarView && Native.GetCursorPos(out var cursor)) _idleCursor = cursor;
        StayAwake();
    }

    /// <summary>
    /// Widgetnya bisa muncul tepat di bawah kursor yang sedang diam. Itu bukan menyentuh, dan tanpa pemeriksaan ini widgetnya
    /// tidak akan mengecil lagi sampai kursornya dipindahkan.
    /// </summary>
    private bool IsCursorIdle()
    {
        if (_idleCursor is not { } before) return false;
        if (Native.GetCursorPos(out var now) && Math.Abs(now.X - before.X) <= StillWithin && Math.Abs(now.Y - before.Y) <= StillWithin) return true;
        _idleCursor = null;
        return false;
    }

    private void Reach_MouseEnter(object sender, MouseEventArgs e) => Touch();

    private void Touch()
    {
        if (IsCursorIdle()) return;
        _restTimer.Stop();
        Light(true);
        if (_view == BarView)
        {
            _isBarTouched = true;
            MoveShell(Spring.Pace.Quick);
            _wakeTimer.Start();
            return;
        }
        if (!_isHovered && _view != PanelView) Nudge(110, 40);
        _isHovered = true;
    }

    private void Reach_MouseLeave(object sender, MouseEventArgs e)
    {
        _wakeTimer.Stop();
        Light(false);
        if (_isBarTouched)
        {
            _isBarTouched = false;
            MoveShell(Spring.Pace.Quick);
        }
        RestSoon();
    }

    private void Light(bool isLit)
    {
        _isLit = isLit;
        _art.SetMood(_model.IsPlaying, isLit);
        PlayScene();
    }

    private void Wake()
    {
        _wakeTimer.Stop();
        _isHovered = true;
        UpdateView();
    }

    private void RestSoon()
    {
        _restTimer.Stop();
        _restTimer.Start();
    }

    private void Rest()
    {
        _restTimer.Stop();
        _isHovered = Reach.IsMouseOver && !IsCursorIdle();
        UpdateView();
    }

    // ---- Berganti tampilan ----

    private void SwitchTo(FrameworkElement next)
    {
        var previous = _view;
        _view = next;
        _isBarTouched = false;
        SetActive(previous, false);
        SetActive(next, true);
        Introduce(next);
        MoveShell(previous == PanelView || next == PanelView ? Spring.Pace.Large : Spring.Pace.Quick);
        PlayScene();
    }

    private void SetActive(FrameworkElement view, bool active)
    {
        view.IsHitTestVisible = active;
        if (active) view.Visibility = Visibility.Visible;

        if (!IsVisible || !Motion.Enabled)
        {
            view.BeginAnimation(OpacityProperty, null);
            view.Opacity = active ? 1 : 0;
            if (!active) view.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(active ? 1 : 0, TimeSpan.FromMilliseconds(active ? 150 : 90));
        if (!active)
        {
            fade.Completed += (_, _) =>
            {
                if (_view != view) view.Visibility = Visibility.Collapsed;
            };
        }
        view.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Isi tampilan yang baru dibuka masuk satu per satu.</summary>
    private void Introduce(FrameworkElement view)
    {
        if (view == IdleView)
        {
            var delay = 0;
            foreach (var part in new FrameworkElement[] { IdleClock, IdleDate, IdleWeather, IdleBattery })
            {
                if (part.Visibility == Visibility.Visible) Motion.Appear(part, y: 10, delay: delay += 35);
            }
        }
        else if (view == SongView)
        {
            Motion.Pop(SongCover, delay: 30);
            Motion.Appear(SongTitle, x: -14, delay: 50);
            Motion.Appear(SongArtist, x: -14, delay: 90);
            Motion.Appear(SongClock, x: 12, delay: 90);
            Motion.Pop(SongPrevious, delay: 90);
            Motion.Pop(SongPlay, delay: 120);
            Motion.Pop(SongNext, delay: 150);
            Motion.Appear(SongSeek, y: 6, delay: 120);
        }
        else if (view == NoticeView)
        {
            Motion.Pop(NoticeIcon, delay: 40);
            Motion.Appear(NoticeText, x: -14, delay: 70);
            if (_notice is not { Kind: NoticeKind.Reminder }) return;
            Motion.Ring(NoticeGlyph, delay: 160);
            Motion.Pop(NoticeDone, from: 0.8, delay: 130);
            Motion.Pop(NoticeSnooze, from: 0.8, delay: 170);
        }
        else if (view == PanelView)
        {
            var delay = 0;
            foreach (FrameworkElement section in PanelView.Children)
            {
                if (section.Visibility == Visibility.Visible) Motion.Appear(section, y: -14, delay: delay += 35);
            }
            InfoSection.Introduce(delay);
        }
    }

    /// <summary>Judul dan sampul lagu yang baru masuk dari kanan (1) atau dari kiri (-1).</summary>
    private void IntroduceSong(int direction)
    {
        if (_view == BarView) Nudge(6 * SizeOf(BarView).Width, 60);
        _art.React(-direction);
        UIElement[] parts = _view == PanelView ? [PanelCover, PanelTitle, PanelArtist] : [SongCover, SongTitle, SongArtist];
        for (var i = 0; i < parts.Length; i++) Motion.Appear(parts[i], x: 30 * direction, delay: 30 * i);
    }

    // ---- Ukuran dan letak di dalam jendela ----

    private Size SizeOf(FrameworkElement view)
    {
        var skin = Appearance.Skin;
        if (view == BarView) return _isBarTouched ? skin.Bar.Touched : skin.Bar.Resting;
        var height = view == PanelView ? _panelHeight : view.Height;
        return new Size(view.Width + skin.Frame.Left + skin.Frame.Right, height + skin.Frame.Top + skin.Frame.Bottom);
    }

    /// <summary>Letak bagian yang terlihat di dalam jendela, untuk tampilan tersebut.</summary>
    private Rect ShellRect(FrameworkElement view)
    {
        var rect = view == BarView
            ? Placement.FitBar(SizeOf(view), Appearance.Skin.HangsDown ? Appearance.Skin.Hang.Touched : 0, SizeOf(IdleView), _area, _settings.Position)
            : Placement.Fit(SizeOf(view), _area, _settings.Position);
        rect.Offset(-_frame.Left, -_frame.Top);
        return rect;
    }

    private void MoveShell(Spring.Pace pace)
    {
        _art.Pose(isOpen: _view != BarView, _isBarTouched);
        var rect = ShellRect(_view);
        if (_drag == Drag.Moving) rect.Inflate(5, 3); // Terangkat selama digeser.
        pace = pace with { Bounce = pace.Bounce + Appearance.Skin.Bounce };
        if (IsVisible) _shell.MoveTo(pace, rect.Left, rect.Top, rect.Width, rect.Height);
        else _shell.JumpTo(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    /// <summary>Membuat widget mengembang sebentar lalu kembali, sebagai reaksi kecil.</summary>
    private void Nudge(double width, double height) =>
        _shell.Push(-width / 2, _settings.Position.FromBottom ? -height : 0, width, height);

    private void PlaceShell(double[] rect)
    {
        var (left, top, width, height) = (rect[0], rect[1], Math.Max(0, rect[2]), Math.Max(0, rect[3]));
        Shell.Margin = new Thickness(left, top, 0, 0);
        Shell.Width = width;
        Shell.Height = height;

        // Hanya perlu kalau widgetnya terbuka karena kursor; selain itu celahnya tetap milik jendela di belakang.
        var widget = new Rect(_frame.Left + left, _frame.Top + top, width, height);
        var gap = _settings.AutoMinimize ? Placement.EdgeGap(widget, _area, _settings.Position) : default;
        EdgeGap.Margin = new Thickness(left, gap.Top - _frame.Top, 0, 0);
        EdgeGap.Width = width;
        EdgeGap.Height = gap.Height;

        // Bingkainya baru ada setelah badannya terbuka.
        var openness = Math.Clamp((height - ClosedHeight) / (OpenHeight - ClosedHeight), 0, 1);
        var frame = Appearance.Skin.Frame;
        Views.Margin = new Thickness(frame.Left * openness, frame.Top * openness, frame.Right * openness, frame.Bottom * openness);

        // Sudut di sisi yang menempel ke tepi layar diluruskan, jadi widget tampak keluar dari tepi itu.
        var radius = Math.Min(_settings.CornerRadius, Math.Min(width, height) / 2);
        var steepness = Math.Max(1, radius / Placement.Margin); // Sudutnya harus sudah penuh di jarak terdekatnya dari tepi.
        var upper = Math.Clamp(widget.Top * steepness, 0, radius);
        var lower = Math.Clamp((_area.Height - widget.Bottom) * steepness, 0, radius);
        Views.Clip = new RectangleGeometry(new Rect(0, 0,
            Math.Max(0, width - Views.Margin.Left - Views.Margin.Right), Math.Max(0, height - Views.Margin.Top - Views.Margin.Bottom)), radius, radius);
        _art.Place(new Point(left, top), new CornerRadius(upper, upper, lower, lower), openness, _settings.Position.FromBottom);
        AimGlass();
    }

    // ---- Letak di layar ----

    private void MoveTo(Position position) => _settings.Update(settings => settings.Position = position);

    /// <summary>Menaruh jendela di layar sesuai posisi tersimpan dan mengembalikannya ke urutan teratas.</summary>
    private void ApplyPosition(bool animate)
    {
        var monitor = MonitorInfo.Find(_settings.Position.Monitor);
        animate &= IsVisible && MonitorInfo.FromWindow(_handle).Handle == monitor.Handle;
        Native.GetWindowRect(_handle, out var window);
        var (oldLeft, oldTop) = (window.Left + Shell.Margin.Left * monitor.Scale, window.Top + Shell.Margin.Top * monitor.Scale);

        _placed = _settings.Position;
        _area = monitor.AreaSize;
        _frame = Placement.Fit(new Size(Width - 2 * Slack, Height - 2 * Slack), _area, _settings.Position);
        _frame.Inflate(Slack, Slack);
        var shell = ShellRect(_view);
        _shell.JumpTo(shell.Left, shell.Top, shell.Width, shell.Height);

        var (left, top) = (monitor.WorkArea.Left + _frame.Left * monitor.Scale, monitor.WorkArea.Top + _frame.Top * monitor.Scale);
        if (animate)
        {
            // Letak Shell di dalam jendelanya bisa ikut berubah, jadi jendela berangkat dari titik yang membuat Shell
            // tampak masih di tempat lamanya.
            _window.JumpTo(oldLeft - shell.Left * monitor.Scale, oldTop - shell.Top * monitor.Scale);
            _window.MoveTo(Spring.Pace.Travel, left, top);
        }
        else
        {
            _window.JumpTo(left, top);
        }
        Native.SetWindowPos(_handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ---- Menggeser widget ----

    private void Reach_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Native.GetCursorPos(out _dragCursor);
        _drag = Drag.Pressed;
        _art.Flash();
    }

    private void Reach_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_idleCursor is not null) Touch(); // Kursor yang tadinya diam mulai bergerak di atas widget.
        _art.Follow(e.GetPosition(this));
        if (_drag == Drag.None) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _drag = Drag.None;
            return;
        }

        Native.GetCursorPos(out var cursor);
        if (_drag == Drag.Pressed)
        {
            if (Mouse.Captured is Thumb or RepeatButton or Slider or TextBox) // Semuanya punya geserannya sendiri.
            {
                _drag = Drag.None;
                return;
            }
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var (across, down) = ((cursor.X - _dragCursor.X) / scale, (cursor.Y - _dragCursor.Y) / scale);
            if (Math.Abs(across) < DragThreshold && Math.Abs(down) < DragThreshold) return;
            if (Math.Abs(across) > Math.Abs(down) && InfoSection.TryDrag(across))
            {
                _drag = Drag.None;
                return;
            }
            _window.Stop(); // Kalau masih meluncur, mulai dari tempatnya sekarang.
            Native.GetWindowRect(_handle, out _dragWindow);
            _dragX = _dragCursor.X; // Dihitung sejak ditekan, supaya bagian yang dipegang tetap berada di bawah kursornya.
            _placed = null; // Supaya letaknya tetap dirapikan walaupun dilepas di posisi yang sama.
            _drag = Drag.Moving;
            Shell.CaptureMouse(); // Mengambil alih dari tombol di bawah kursor, sehingga geseran tidak dihitung klik.
            UpdateView();
            MoveShell(Spring.Pace.Quick);
        }
        _art.Drag(cursor.X - _dragX);
        _dragX = cursor.X;
        Native.SetWindowPos(_handle, IntPtr.Zero,
            _dragWindow.Left + cursor.X - _dragCursor.X, _dragWindow.Top + cursor.Y - _dragCursor.Y, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private void Reach_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == Drag.Moving)
        {
            e.Handled = true;
            Shell.ReleaseMouseCapture(); // Memicu Reach_LostMouseCapture.
        }
        _drag = Drag.None;
    }

    private void Reach_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_drag != Drag.Moving || e.OriginalSource != Shell) return;
        _drag = Drag.None;

        Native.GetWindowRect(_handle, out var window);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var shell = ShellRect(_view);
        var left = window.Left + shell.Left * scale;
        var top = window.Top + shell.Top * scale;
        var monitor = MonitorInfo.FromPoint(left + shell.Width * scale / 2, top + shell.Height * scale / 2);
        var dropped = new Rect(
            (left - monitor.WorkArea.Left) / monitor.Scale,
            (top - monitor.WorkArea.Top) / monitor.Scale,
            shell.Width,
            shell.Height);
        MoveTo(Placement.FromRect(dropped, monitor.AreaSize, monitor.Name));
        Nudge(-160, -60); // Mendarat.
    }

    // ---- Pesan dari Windows ----

    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WM_WINDOWPOSCHANGED:
                FollowGlass();
                break;
            case Native.WM_DISPLAYCHANGE:
            case Native.WM_DPICHANGED:
            case Native.WM_SETTINGCHANGE when wParam == Native.SPI_SETWORKAREA:
                Dispatcher.BeginInvoke(() =>
                {
                    if (_drag != Drag.Moving) ApplyPosition(animate: false);
                });
                break;
            case Native.WM_SETTINGCHANGE when Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet":
                Dispatcher.BeginInvoke(RefreshLook); // Mode gelap atau terang, atau efek transparan di Windows diganti.
                break;
            case Native.WM_MOUSEHWHEEL when _panelOpen && InfoSection.CanSwipe:
                InfoSection.Swipe((short)(wParam.ToInt64() >> 16));
                handled = true;
                break;
            case Native.WM_POWERBROADCAST:
                Dispatcher.BeginInvoke(ReadBattery);
                break;
            case Native.WM_TIMECHANGE:
                TimeZoneInfo.ClearCachedData();
                Dispatcher.BeginInvoke(Tick);
                break;
        }
        return IntPtr.Zero;
    }
}
