using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>Halaman yang berbagi satu tempat di panel, dari kiri ke kanan.</summary>
public enum InfoPage { Weather, Tasks }

/// <summary>
/// Cuaca dan tugas dalam satu tempat. Halamannya berpindah lewat titik, panah, roda mouse, usapan touchpad, atau dengan
/// ditarik ke samping.
/// </summary>
public partial class InfoView : UserControl
{
    private const double Gone = 0.998; // Halaman yang sudah bergeser sejauh ini tidak terlihat lagi.
    private const double FarEnough = 0.2; // Ditarik sejauh ini berarti ingin pindah halaman.

    private readonly TranslateTransform _weatherShift = new();
    private readonly TranslateTransform _tasksShift = new();
    private readonly Spring _slide; // 0 berarti halaman cuaca, 1 berarti halaman tugas.
    private readonly WheelGesture _wheel = new();
    private readonly WheelGesture _swipe = new();
    private Settings _settings = null!; // Diisi oleh Attach.
    private InfoPage _page;
    private bool _hasBoth;
    private double? _dragX; // Letak kursor saat halamannya mulai ditarik.

    public InfoView()
    {
        InitializeComponent();
        (WeatherPage.RenderTransform, TasksPage.RenderTransform) = (_weatherShift, _tasksShift);
        _slide = new Spring(1, Slide, precision: 0.0005);
        SizeChanged += (_, _) => _slide.Refresh();
        TasksPage.FormChanged += ShowControls;
    }

    public event Action? CityNeeded;

    public TasksView Tasks => TasksPage;

    /// <summary>Kursornya di sini, jadi usapan ke samping ditujukan untuk halamannya.</summary>
    public bool CanSwipe => IsMouseOver && _hasBoth && !TasksPage.IsEditing;

    internal void Attach(Settings settings, TaskList tasks)
    {
        _settings = settings;
        TasksPage.Attach(tasks);
    }

    /// <summary>Menyesuaikan halamannya dengan pengaturan dan data cuaca yang ada.</summary>
    public void Arrange(bool hasWeather)
    {
        WeatherNotice.Visibility = hasWeather ? Visibility.Collapsed : Visibility.Visible;
        Forecast.Visibility = hasWeather ? Visibility.Visible : Visibility.Collapsed;
        ChooseCityButton.Visibility = _settings.City is null ? Visibility.Visible : Visibility.Collapsed;
        _hasBoth = _settings is { ShowWeather: true, ShowTasks: true };
        var page = _hasBoth ? _settings.InfoPage : _settings.ShowTasks ? InfoPage.Tasks : InfoPage.Weather;
        if (page != _page || _slide.IsMoving) GoTo(page);
        else _slide.JumpTo((int)page);
        ShowControls();
    }

    /// <summary>Pindah ke halaman itu, kalau halamannya memang dipakai.</summary>
    public void Show(InfoPage page)
    {
        if (!_hasBoth || page == _page) return;
        GoTo(page);
        _settings.Update(settings => settings.InfoPage = page); // Yang terakhir dibuka tampil lagi nanti.
    }

    /// <summary>Isinya masuk satu per satu.</summary>
    public void Introduce(int delay)
    {
        if (_page == InfoPage.Tasks) TasksPage.Introduce(delay);
        for (var i = 0; _page == InfoPage.Weather && i < HourList.Items.Count; i++)
        {
            if (HourList.ItemContainerGenerator.ContainerFromIndex(i) is UIElement hour) Motion.Appear(hour, y: 12, delay: delay + 30 * i);
        }
    }

    /// <summary>Dipanggil untuk usapan ke samping di touchpad atau roda mouse yang bisa dimiringkan.</summary>
    public void Swipe(int delta) => Step(_swipe.Add(delta, Environment.TickCount64));

    /// <summary>Mulai menarik halamannya dengan mouse, menggantikan geseran widgetnya.</summary>
    /// <param name="moved">Jarak ke samping yang sudah ditempuh kursornya sejak ditekan.</param>
    /// <returns>Salah kalau yang ditarik bukan halamannya.</returns>
    public bool TryDrag(double moved)
    {
        if (!CanSwipe) return false;
        _dragX = Mouse.GetPosition(this).X - moved + (int)_page * ActualWidth;
        return CaptureMouse(); // Mengambil alih dari tombol di bawah kursor, sehingga tarikan tidak dihitung klik.
    }

    private void GoTo(InfoPage page)
    {
        _page = page;
        if (IsVisible) _slide.MoveTo(Spring.Pace.Smooth, (int)page);
        else _slide.JumpTo((int)page);
        ShowControls();
    }

    private void Slide(double[] at)
    {
        (_weatherShift.X, _tasksShift.X) = (-at[0] * ActualWidth, (1 - at[0]) * ActualWidth);
        // Yang tidak terlihat juga harus dilewati oleh tombol Tab dan pembaca layar.
        WeatherPage.Visibility = at[0] < Gone ? Visibility.Visible : Visibility.Collapsed;
        TasksPage.Visibility = at[0] > 1 - Gone ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Titik dan panahnya memberi tempat untuk formulir tugas.</summary>
    private void ShowControls()
    {
        var isFree = _hasBoth && !TasksPage.IsEditing;
        Dots.Visibility = isFree ? Visibility.Visible : Visibility.Collapsed;
        (WeatherDot.IsChecked, TasksDot.IsChecked) = (_page == InfoPage.Weather, _page == InfoPage.Tasks);
        ShowArrow(BackArrow, isFree && _page > InfoPage.Weather);
        ShowArrow(ForwardArrow, isFree && _page < InfoPage.Tasks);
    }

    private void ShowArrow(UIElement arrow, bool isUsable)
    {
        arrow.IsHitTestVisible = isUsable;
        Motion.SetShown(arrow, isUsable && IsMouseOver);
    }

    private void Step(int direction)
    {
        if (direction == 0 || !_hasBoth || TasksPage.IsEditing) return;
        var next = _page + direction;
        if (Enum.IsDefined(next)) Show(next);
        else _slide.Push(1.1 * direction); // Sudah di ujung: memantul sedikit.
    }

    private void Pages_MouseEnter(object sender, MouseEventArgs e) => ShowControls();

    // Bukan Click, karena Narrator dan alat sejenisnya mengubah tombolnya tanpa mengklik.
    private void Dot_Checked(object sender, RoutedEventArgs e) => Show(sender == TasksDot ? InfoPage.Tasks : InfoPage.Weather);

    private void Arrow_Click(object sender, RoutedEventArgs e) => Step(sender == ForwardArrow ? 1 : -1);

    private void Pages_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Daftar tugas yang panjang digulir dulu; pindah halamannya lewat cara lain.
        if (!_hasBoth || TasksPage.IsEditing || (_page == InfoPage.Tasks && TasksPage.CanScroll)) return;
        Step(-_wheel.Add(e.Delta, Environment.TickCount64));
        e.Handled = true;
    }

    private void ChooseCity_Click(object sender, RoutedEventArgs e) => CityNeeded?.Invoke();

    // ---- Menarik halamannya dengan mouse ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragX is not { } start || ActualWidth <= 0) return;
        var at = (start - e.GetPosition(this).X) / ActualWidth;
        // Di luar kedua ujungnya terasa berat.
        _slide.JumpTo(at < 0 ? at * 0.25 : at > 1 ? 1 + (at - 1) * 0.25 : at);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragX is null) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragX is not { } start || e.OriginalSource != this) return;
        _dragX = null;
        var moved = (start - e.GetPosition(this).X) / ActualWidth - (int)_page;
        var next = _page + Math.Sign(moved);
        if (Math.Abs(moved) >= FarEnough && Enum.IsDefined(next)) Show(next);
        else GoTo(_page);
    }
}
