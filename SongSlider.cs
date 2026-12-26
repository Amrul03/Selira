using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Widget.Services;

namespace Widget;

/// <summary>
/// Garis posisi lagu, dalam detik. Kalau pemutarnya bisa dilompati, garisnya bisa diklik, ditarik, atau digeser dengan
/// tombol panah. Selama ditarik, lagunya belum pindah.
/// </summary>
public sealed class SongSlider : Slider
{
    private const double JumpSeconds = 1.5; // Perubahan sejauh ini digerakkan, bukan langsung berpindah.

    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ShortestWait = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan KeyPause = TimeSpan.FromMilliseconds(200); // Tombol panah bisa ditekan berkali-kali.
    private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(5);

    /// <summary>Untuk tampilan kecil: garisnya tipis, dan pegangannya baru muncul saat disentuh kursor.</summary>
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(SongSlider), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>1 selama disentuh, 0 selama tidak, dan di antaranya selama berubah.</summary>
    private static readonly DependencyProperty EmphasisProperty = DependencyProperty.Register(
        "Emphasis", typeof(double), typeof(SongSlider), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyPropertyKey ElapsedKey = DependencyProperty.RegisterReadOnly(
        nameof(Elapsed), typeof(string), typeof(SongSlider), new PropertyMetadata(""));

    private static readonly DependencyPropertyKey LengthKey = DependencyProperty.RegisterReadOnly(
        nameof(Length), typeof(string), typeof(SongSlider), new PropertyMetadata(""));

    public static readonly DependencyProperty ElapsedProperty = ElapsedKey.DependencyProperty;
    public static readonly DependencyProperty LengthProperty = LengthKey.DependencyProperty;

    private readonly Spring _place; // Posisi yang digambar; menyusul nilainya kalau lagunya dilompati.
    private readonly DispatcherTimer _next;
    private readonly DispatcherTimer _keyPause;
    private readonly DispatcherTimer _noteTime;
    private readonly ToolTip _note;
    private MediaService _media = null!; // Diisi oleh Attach.
    private bool _isRefreshing;
    private bool _canGlide;
    private bool _isDragging;
    private bool _isWaiting; // Nilainya milik pengguna sampai pemutarnya benar-benar berpindah.
    private double _drawn;

    public SongSlider()
    {
        _place = new Spring(1, at =>
        {
            _drawn = at[0];
            InvalidateVisual();
        });
        _next = new DispatcherTimer(DispatcherPriority.Normal);
        _next.Tick += (_, _) => Refresh();
        _keyPause = new DispatcherTimer { Interval = KeyPause };
        _keyPause.Tick += (_, _) => Seek();
        _note = new ToolTip { PlacementTarget = this, Placement = PlacementMode.Bottom, VerticalOffset = 2 };
        _noteTime = new DispatcherTimer { Interval = NoteTime };
        _noteTime.Tick += (_, _) => HideNote();
        IsVisibleChanged += (_, _) =>
        {
            HideNote();
            _canGlide = false; // Saat baru muncul, garisnya langsung di tempatnya.
            Refresh();
            _canGlide = true;
        };
    }

    public bool IsCompact { get => (bool)GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }

    /// <summary>Waktu di tempat pegangannya, misalnya "1:26".</summary>
    public string Elapsed => (string)GetValue(ElapsedProperty);

    /// <summary>Durasi lagunya; kosong selama belum diketahui.</summary>
    public string Length => (string)GetValue(LengthProperty);

    public void Attach(MediaService media)
    {
        _media = media;
        _media.Changed += Refresh;
        _media.Moved += Refresh;
        Refresh();
    }

    /// <summary>Menyamakan garisnya dengan lagu, lalu menunggu sampai ada yang perlu digambar lagi.</summary>
    private void Refresh()
    {
        _next.Stop();
        var clock = _media.Clock;
        IsEnabled = IsHitTestVisible = _media.Current is { CanSeek: true } && clock.Duration is not null;
        Emphasize();
        if (!IsVisible || _isDragging || _isWaiting) return;

        var position = clock.Position ?? TimeSpan.Zero;
        _isRefreshing = true;
        Maximum = Math.Max(clock.Duration?.TotalSeconds ?? 0, 1);
        Value = position.TotalSeconds;
        _isRefreshing = false;
        SetValue(LengthKey, clock.Duration is { } duration ? Format(duration.TotalSeconds) : "");

        if (clock.Rate <= 0 || clock.Position is null) return;
        // Angka detiknya harus berganti tepat waktu.
        var wait = TimeSpan.FromSeconds(1 - position.TotalSeconds % 1) / clock.Rate;
        _next.Interval = wait < ShortestWait ? ShortestWait : wait < LongestWait ? wait : LongestWait;
        _next.Start();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        SetValue(ElapsedKey, Format(newValue));
        if (_isRefreshing && _canGlide && (_place.IsMoving || Math.Abs(newValue - _drawn) > JumpSeconds)) _place.MoveTo(Spring.Pace.Smooth, newValue);
        else _place.JumpTo(newValue);
        if (_isRefreshing || _isDragging) return;
        // Diubah dengan tombol panah atau oleh pembaca layar.
        _isWaiting = true;
        _keyPause.Stop();
        _keyPause.Start();
    }

    private async void Seek()
    {
        _keyPause.Stop();
        HideNote();
        _isWaiting = true;
        var hasMoved = await _media.SeekAsync(TimeSpan.FromSeconds(Value));
        _isWaiting = false;
        Refresh();
        if (hasMoved || !IsVisible) return;
        _note.Content = _media.IsAppleMusic ? "Buka jendela Apple Music dulu supaya lagunya bisa digeser" : "Pemutar ini sedang tidak bisa digeser";
        _note.IsOpen = true;
        _noteTime.Start();
    }

    private void HideNote()
    {
        _noteTime.Stop();
        _note.IsOpen = false;
    }

    private static string Format(double seconds)
    {
        var time = TimeSpan.FromSeconds((long)seconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    // ---- Mouse ----

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _isDragging = CaptureMouse();
        if (Focusable) Focus();
        FollowMouse(e);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging) FollowMouse(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        Seek(); // Harus sebelum mouse dilepas, karena OnLostMouseCapture menyamakan lagi garisnya dengan lagu.
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _isDragging = false; // Terputus di tengah jalan, misalnya karena berpindah aplikasi; lagunya tidak jadi dilompati.
        Refresh();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Emphasize();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Emphasize();
    }

    private void FollowMouse(MouseEventArgs e) => Value = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1) * Maximum;

    // ---- Gambar ----

    private void Emphasize()
    {
        var target = IsEnabled && (IsMouseOver || _isDragging) ? 1.0 : 0;
        if (target == (double)GetAnimationBaseValue(EmphasisProperty)) return;
        SetValue(EmphasisProperty, target);
        if (Motion.Enabled && IsVisible) BeginAnimation(EmphasisProperty, new DoubleAnimation(1 - target, target, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop });
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var (width, middle) = (ActualWidth, ActualHeight / 2);
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Supaya bisa diklik di sekitar garisnya.

        var emphasis = (double)GetValue(EmphasisProperty);
        var half = IsCompact ? 1.5 + emphasis : 2 + 0.5 * emphasis;
        var reached = width * Math.Clamp(_drawn / Maximum, 0, 1);
        drawing.DrawRoundedRectangle(Background, null, new Rect(0, middle - half, width, 2 * half), half, half);
        drawing.DrawRoundedRectangle(Foreground, null, new Rect(0, middle - half, reached, 2 * half), half, half);

        var knob = !IsEnabled ? 0 : IsCompact ? 5 * emphasis : 5 + 2 * emphasis;
        if (knob > 0) drawing.DrawEllipse(Foreground, null, new Point(reached, middle), knob, knob);
    }
}
