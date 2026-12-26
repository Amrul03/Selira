using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Widget;

/// <summary>Kalender satu bulan di dalam panel.</summary>
public partial class CalendarView : UserControl
{
    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    private DateTime _today;
    private DateTime _month; // Tanggal 1 di bulan yang ditampilkan.
    private HashSet<DateTime> _marked = [];
    private DateTime? _chosen;

    public CalendarView() => InitializeComponent();

    public event Action<DateTime>? DayChosen;

    /// <summary>Kembali ke bulan ini.</summary>
    public void ShowToday() => ShowMonthOf(DateTime.Today);

    public void ShowMonthOf(DateTime date) => ShowMonth(FirstOfMonth(date));

    /// <summary>Menandai tanggal yang ada tugasnya dan tanggal yang sedang dipilih.</summary>
    /// <param name="marked">Kosong berarti yang ada tugasnya tetap sama.</param>
    public void Mark(IEnumerable<DateTime>? marked = null, DateTime? chosen = null)
    {
        if (marked is not null) _marked = [.. marked];
        _chosen = chosen;
        ShowDays();
    }

    /// <summary>Memindahkan tanda hari ini setelah lewat tengah malam atau setelah jam laptop diubah.</summary>
    public void UpdateToday()
    {
        if (DateTime.Today == _today) return;
        ShowMonth(_month == FirstOfMonth(_today) ? FirstOfMonth(DateTime.Today) : _month);
    }

    private void ShowMonth(DateTime month)
    {
        var direction = Math.Sign(month.CompareTo(_month));
        _today = DateTime.Today;
        _month = month;
        var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek; // Mengikuti setelan wilayah Windows.
        MonthTitle.Text = month.ToString("MMMM yyyy", Indonesian);
        Weekdays.ItemsSource = CalendarMonth.WeekdayNames(Indonesian, firstDay);
        ShowDays();
        TodayButton.Visibility = month == FirstOfMonth(_today) ? Visibility.Collapsed : Visibility.Visible;
        if (direction == 0) return;
        Motion.Appear(Days, x: 36 * direction); // Bulan berikutnya masuk dari kanan, bulan sebelumnya dari kiri.
        Motion.Appear(MonthTitle, x: 14 * direction);
    }

    private void ShowDays()
    {
        if (_month == default) return; // Belum pernah dibuka.
        Days.ItemsSource = CalendarMonth.Days(_month, _today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek)
            .Select(day => day with { HasTask = _marked.Contains(day.Date), IsChosen = day.Date == _chosen }).ToList();
    }

    private static DateTime FirstOfMonth(DateTime date) => new(date.Year, date.Month, 1);

    private void Previous_Click(object sender, RoutedEventArgs e) => ShowMonth(_month.AddMonths(-1));

    private void Next_Click(object sender, RoutedEventArgs e) => ShowMonth(_month.AddMonths(1));

    private void Today_Click(object sender, RoutedEventArgs e) => ShowToday();

    private void Day_Click(object sender, RoutedEventArgs e) => DayChosen?.Invoke(((CalendarDay)((Button)sender).DataContext).Date);
}
