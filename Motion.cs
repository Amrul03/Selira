using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Widget;

/// <summary>
/// Animasi yang dipakai bersama. Properti lampirannya dipakai dari XAML: nilainya cukup diubah oleh Trigger atau Binding,
/// dan perubahannya otomatis menjadi gerakan. Semuanya langsung ke hasil akhir kalau animasi dimatikan di Windows.
/// </summary>
public static class Motion
{
    private static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction Overshoot = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.9 });
    private static readonly IEasingFunction Swinging = Frozen(new SineEase { EasingMode = EasingMode.EaseInOut });

    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    // ---- Properti untuk XAML ----

    /// <summary>Memunculkan atau memudarkan. Kalau dibiarkan kosong, elemennya tidak disentuh.</summary>
    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(bool?), typeof(Motion), new PropertyMetadata(null, OnShownChanged));

    /// <summary>Ukuran relatif. Membesar kembali setelah ditekan dibuat sedikit memantul.</summary>
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale", typeof(double), typeof(Motion), new PropertyMetadata(1.0, OnScaleChanged));

    /// <summary>Geseran mendatar.</summary>
    public static readonly DependencyProperty ShiftProperty = DependencyProperty.RegisterAttached(
        "Shift", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnShiftChanged));

    /// <summary>Pengganti Height, supaya bagian yang membuka dan menutup melakukannya dengan bergerak.</summary>
    public static readonly DependencyProperty UnfoldProperty = DependencyProperty.RegisterAttached(
        "Unfold", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnUnfoldChanged));

    /// <summary>Pengganti Value pada ProgressBar, supaya bilahnya bergerak ke nilai baru.</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnValueChanged));

    /// <summary>Membuat elemennya muncul memantul setiap kali nilai yang diikat berganti, misalnya ikon.</summary>
    public static readonly DependencyProperty PopOnProperty = DependencyProperty.RegisterAttached(
        "PopOn", typeof(object), typeof(Motion), new PropertyMetadata(null, (target, e) =>
        {
            if (HasNews(e)) Pop((UIElement)target);
        }));

    /// <summary>Membuat elemennya naik ke tempatnya setiap kali nilai yang diikat berganti, misalnya teks.</summary>
    public static readonly DependencyProperty RiseOnProperty = DependencyProperty.RegisterAttached(
        "RiseOn", typeof(object), typeof(Motion), new PropertyMetadata(null, (target, e) =>
        {
            if (HasNews(e)) Appear((UIElement)target, y: 7);
        }));

    public static bool? GetShown(DependencyObject target) => (bool?)target.GetValue(ShownProperty);
    public static void SetShown(DependencyObject target, bool? value) => target.SetValue(ShownProperty, value);
    public static double GetScale(DependencyObject target) => (double)target.GetValue(ScaleProperty);
    public static void SetScale(DependencyObject target, double value) => target.SetValue(ScaleProperty, value);
    public static double GetShift(DependencyObject target) => (double)target.GetValue(ShiftProperty);
    public static void SetShift(DependencyObject target, double value) => target.SetValue(ShiftProperty, value);
    public static double GetUnfold(DependencyObject target) => (double)target.GetValue(UnfoldProperty);
    public static void SetUnfold(DependencyObject target, double value) => target.SetValue(UnfoldProperty, value);
    public static double GetValue(DependencyObject target) => (double)target.GetValue(ValueProperty);
    public static void SetValue(DependencyObject target, double value) => target.SetValue(ValueProperty, value);
    public static object? GetPopOn(DependencyObject target) => target.GetValue(PopOnProperty);
    public static void SetPopOn(DependencyObject target, object? value) => target.SetValue(PopOnProperty, value);
    public static object? GetRiseOn(DependencyObject target) => target.GetValue(RiseOnProperty);
    public static void SetRiseOn(DependencyObject target, object? value) => target.SetValue(RiseOnProperty, value);

    /// <summary>WPF juga melapor kalau teksnya diganti dengan teks lain yang isinya sama.</summary>
    private static bool HasNews(DependencyPropertyChangedEventArgs e) => e.OldValue is not null && !Equals(e.OldValue, e.NewValue);

    private static void OnShownChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var element = (UIElement)target;
        var isShown = (bool?)e.NewValue == true;
        // Yang pertama kali diatur adalah keadaan awalnya, bukan perubahan.
        Go(element, UIElement.OpacityProperty, isShown ? 1 : 0, isShown ? 130 : 220, EaseOut, element.IsVisible && e.OldValue is not null);
    }

    private static void OnScaleChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var element = (UIElement)target;
        var (from, to) = ((double)e.OldValue, (double)e.NewValue);
        var transform = TransformOf<ScaleTransform>(element);
        var (time, easing) = to > from ? (340, Overshoot) : (110, EaseOut);
        Go(transform, ScaleTransform.ScaleXProperty, to, time, easing, element.IsVisible);
        Go(transform, ScaleTransform.ScaleYProperty, to, time, easing, element.IsVisible);
    }

    private static void OnShiftChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var element = (UIElement)target;
        Go(TransformOf<TranslateTransform>(element), TranslateTransform.XProperty, (double)e.NewValue, 260, Overshoot, element.IsVisible);
    }

    private static void OnUnfoldChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var element = (FrameworkElement)target;
        var height = (double)e.NewValue;
        if (height > 0) element.Visibility = Visibility.Visible;
        Go(element, FrameworkElement.HeightProperty, height, 280, EaseOut, element.IsVisible && !double.IsNaN((double)e.OldValue), () =>
        {
            // Yang sudah tertutup juga harus dilewati oleh tombol Tab dan pembaca layar.
            if (GetUnfold(element) <= 0) element.Visibility = Visibility.Collapsed;
        });
    }

    private static void OnValueChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var bar = (RangeBase)target;
        Go(bar, RangeBase.ValueProperty, (double)e.NewValue, 500, EaseOut, bar.IsVisible);
    }

    // ---- Dipakai dari kode ----

    /// <summary>Muncul sambil bergeser ke tempatnya dari jarak <paramref name="x"/> dan <paramref name="y"/>.</summary>
    public static void Appear(UIElement element, double x = 0, double y = 0, int delay = 0)
    {
        if (!Enabled || !element.IsVisible) return;
        var transform = TransformOf<TranslateTransform>(element);
        Arrive(element, UIElement.OpacityProperty, 0, 1, delay, 200, EaseOut);
        Arrive(transform, TranslateTransform.XProperty, x, 0, delay, 340, EaseOut);
        Arrive(transform, TranslateTransform.YProperty, y, 0, delay, 340, EaseOut);
    }

    /// <summary>Muncul dengan membesar dan sedikit memantul.</summary>
    public static void Pop(UIElement element, double from = 0.55, int delay = 0)
    {
        if (!Enabled || !element.IsVisible) return;
        var transform = TransformOf<ScaleTransform>(element);
        Arrive(element, UIElement.OpacityProperty, 0, 1, delay, 130, EaseOut);
        Arrive(transform, ScaleTransform.ScaleXProperty, from, 1, delay, 380, Overshoot);
        Arrive(transform, ScaleTransform.ScaleYProperty, from, 1, delay, 380, Overshoot);
    }

    /// <summary>Berayun seperti lonceng yang dibunyikan.</summary>
    public static void Ring(UIElement element, int delay = 0)
    {
        if (!Enabled || !element.IsVisible) return;
        var swing = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay), FillBehavior = FillBehavior.Stop };
        double[] angles = [18, -16, 13, -10, 7, -4, 2, 0];
        for (var i = 0; i < angles.Length; i++)
        {
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i], TimeSpan.FromMilliseconds(110 * (i + 1)), Swinging));
        }
        TransformOf<RotateTransform>(element).BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    public static void FadeTo(UIElement element, double opacity) =>
        Go(element, UIElement.OpacityProperty, opacity, 180, EaseOut, element.IsVisible);

    /// <summary>
    /// Menaruh gambar tampilan sekarang di atas isinya lalu memudarkannya. Dipanggil tepat sebelum temanya diganti,
    /// supaya semua warnanya berganti dengan halus.
    /// </summary>
    public static void FadeFromHere(Panel panel) => LeavePicture(panel, 260);

    /// <summary>
    /// Membawa gambar isi panel yang sekarang pergi sejauh <paramref name="x"/> sambil memudar. Dipanggil tepat sebelum
    /// isinya diganti, supaya isi yang lama dan yang baru terlihat berpapasan.
    /// </summary>
    public static void SlideAway(Panel panel, double x)
    {
        if (LeavePicture(panel, 170) is not { } picture) return;
        var move = new DoubleAnimation(0, x, TimeSpan.FromMilliseconds(170)) { EasingFunction = EaseOut };
        TransformOf<TranslateTransform>(picture).BeginAnimation(TranslateTransform.XProperty, move);
    }

    /// <summary>Menaruh gambar isi panel yang sekarang di atasnya, lalu memudarkan dan membuangnya.</summary>
    private static Image? LeavePicture(Panel panel, int time)
    {
        if (!Enabled || !panel.IsVisible || panel.ActualWidth < 1 || panel.ActualHeight < 1) return null;
        var dpi = VisualTreeHelper.GetDpi(panel);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            // Lewat VisualBrush, karena digambar langsung akan ikut tergeser sejauh letak panelnya. Kotaknya ditulis pasti,
            // karena bawaannya hanya seluas isi yang terlihat.
            var area = new Rect(panel.RenderSize);
            var brush = new VisualBrush(panel) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area };
            drawing.DrawRectangle(brush, null, area);
        }
        var picture = new RenderTargetBitmap(
            (int)Math.Ceiling(panel.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(panel.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(visual);

        // Ukurannya ditulis pasti, karena Image yang diregangkan meminta seluruh ruang yang tersedia dan ikut membesarkan jendelanya.
        var cover = new Image
        {
            Source = picture, Stretch = Stretch.Fill, IsHitTestVisible = false,
            Width = panel.ActualWidth, Height = panel.ActualHeight,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        Panel.SetZIndex(cover, 1);
        panel.Children.Add(cover);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(time)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) => panel.Children.Remove(cover);
        cover.BeginAnimation(UIElement.OpacityProperty, fade);
        return cover;
    }

    /// <summary>Bergerak dari nilai sekarang ke nilai baru dan tinggal di sana.</summary>
    private static void Go(
        IAnimatable target, DependencyProperty property, double to, int time, IEasingFunction easing, bool animate, Action? done = null)
    {
        if (animate && Enabled)
        {
            var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(time)) { EasingFunction = easing };
            if (done is not null) animation.Completed += (_, _) => done();
            target.BeginAnimation(property, animation);
            return;
        }
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, to);
        done?.Invoke();
    }

    /// <summary>
    /// Berangkat dari <paramref name="from"/> setelah jedanya lewat. Setelah selesai animasinya dilepas, jadi nilai dasar
    /// elemennya harus sudah sama dengan <paramref name="to"/>.
    /// </summary>
    private static void Arrive(
        IAnimatable target, DependencyProperty property, double from, double to, int delay, int time, IEasingFunction easing)
    {
        if (from == to) return;
        var start = TimeSpan.FromMilliseconds(delay);
        target.BeginAnimation(property, new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(from, TimeSpan.Zero),
                new DiscreteDoubleKeyFrame(from, start),
                new EasingDoubleKeyFrame(to, start + TimeSpan.FromMilliseconds(time), easing)
            }
        });
    }

    private static T TransformOf<T>(UIElement element) where T : Transform, new()
    {
        if (element.RenderTransform is T { IsFrozen: false } existing) return existing;
        var transform = new T();
        element.RenderTransform = transform;
        if (element.RenderTransformOrigin == default) element.RenderTransformOrigin = new Point(0.5, 0.5);
        return transform;
    }

    private static T Frozen<T>(T easing) where T : Freezable
    {
        easing.Freeze();
        return easing;
    }
}
