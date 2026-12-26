using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>Suasana cuaca di belakang sebuah tampilan. Kosong selama tidak ada yang perlu digambar.</summary>
internal sealed class WeatherScene : FrameworkElement
{
    private WeatherPainter? _painter;
    private SceneClock? _clock;

    public WeatherScene() => IsHitTestVisible = false;

    public WeatherPainter? Painter
    {
        set
        {
            _painter = value;
            InvalidateVisual();
        }
    }

    public void Attach(SceneClock clock)
    {
        _clock = clock;
        clock.Ticked += () =>
        {
            if (IsVisible) _painter?.Move(clock.Time, clock.Flow);
        };
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_clock is not null) _painter?.Show(drawing, RenderSize, 1 / VisualTreeHelper.GetDpi(this).DpiScaleX, _clock.Time, _clock.Flow);
    }
}
