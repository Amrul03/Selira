using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>Kanvas untuk badan widget. Ada satu di belakang isinya dan satu lagi di depannya.</summary>
internal sealed class ShellLayer : FrameworkElement
{
    private Skin? _skin;
    private ShellPose? _pose;

    public bool IsFront { get; set; }

    /// <summary>Letaknya di layar, dalam piksel.</summary>
    public (int X, int Y) Place
    {
        get
        {
            var corner = PointToScreen(default);
            return ((int)Math.Round(corner.X), (int)Math.Round(corner.Y));
        }
    }

    public void Show(Skin skin, ShellPose pose)
    {
        (_skin, _pose) = (skin, pose);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_skin is null || _pose is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        _pose.Size = RenderSize; // Sudah dibulatkan ke piksel oleh WPF, jadi garisnya tajam.
        _pose.Pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (_skin.IsSeeThrough) _pose.At = Place;
        if (IsFront) _skin.DrawInFront(drawing, _pose);
        else _skin.DrawBehind(drawing, _pose);
    }
}
