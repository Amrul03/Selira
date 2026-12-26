using Widget.Services;

namespace Widget;

/// <summary>
/// Suasana cuacanya: di tema Jendela menjadi langit di luar jendelanya, di tema lain hiasan tipis di belakang isi widget.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan SceneTime = TimeSpan.FromSeconds(12); // Tampilan kecil bisa terbuka sepanjang hari.

    private readonly SceneClock _sceneClock = new();
    private (int Code, bool IsDay, SceneBack Back)? _scene;

    private WeatherScene[] Scenes => [IdleScene, NoticeScene, InfoSection.Scene];

    private void PrepareScene()
    {
        foreach (var scene in Scenes) scene.Attach(_sceneClock);
        _sceneClock.Ticked += () => _art.MoveSky(_sceneClock);
        IsVisibleChanged += (_, _) => PlayScene();
    }

    /// <summary>Menyesuaikan suasananya dengan cuaca, tema, dan pengaturan yang sekarang.</summary>
    private void SetScene()
    {
        var back = Appearance.Skin.Scene;
        var weather = _settings is { ShowWeather: true, ShowWeatherEffects: true } ? _model.WeatherNow : null;
        // Warna tulisan di tema Jendela mengikuti jamnya, jadi langitnya juga.
        (int, bool, SceneBack)? next = weather is null ? null : (weather.Code, back.IsSky ? back.IsLight : weather.IsDay, back);
        if (next == _scene) return;
        _scene = next;
        _art.Sky = back.IsSky ? CreatePainter() : null;
        foreach (var scene in Scenes) scene.Painter = back.IsSky ? null : CreatePainter();
        PlayScene();
    }

    /// <summary>Tiap tempat punya penggambarnya sendiri, karena ukurannya berbeda-beda.</summary>
    private WeatherPainter? CreatePainter()
    {
        if (_scene is not var (code, isDay, back)) return null;
        var painter = new WeatherPainter(WeatherLook.MixOf(code), isDay, back);
        _sceneClock.Interval = painter.Interval;
        return painter;
    }

    /// <summary>Bergerak selama panelnya terbuka atau widgetnya disentuh, dan sebentar setelah tampilan kecilnya muncul.</summary>
    private void PlayScene()
    {
        if (_scene is null || !IsVisible || _view == BarView || _model.Battery.IsSaving) _sceneClock.Stop();
        else _sceneClock.Play(_view == PanelView || _isLit ? null : SceneTime);
    }
}
