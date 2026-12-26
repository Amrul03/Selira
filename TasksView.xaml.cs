using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Widget.Services;

namespace Widget;

/// <summary>Halaman tugas di dalam panel: daftarnya, dan formulir untuk menambah atau mengubah satu tugas.</summary>
public partial class TasksView : UserControl
{
    private const int UsualLead = 10;
    private const int HourMinutes = 60;
    private const int DayMinutes = 24 * HourMinutes;

    private static readonly int[] Leads = [0, 5, UsualLead, 30, HourMinutes, DayMinutes];
    private static readonly (string Name, int Days)[] NearDates = [("Hari ini", 0), ("Besok", 1), ("Lusa", 2), ("Minggu depan", 7)];
    private static readonly TimeSpan Morning = TimeSpan.FromHours(9);
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(4);
    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    private readonly ObservableCollection<TaskRow> _rows = [];
    private readonly DispatcherTimer _settleTimer; // Tugas yang baru dicentang tinggal sebentar di tempatnya, baru turun ke bawah.
    private readonly DispatcherTimer _confirmTimer;
    private TaskList _tasks = null!; // Diisi oleh Attach.

    private TaskItem? _edited; // Tugas yang sedang diisi di formulir; kosong selama daftarnya yang tampil.
    private int _lead;
    private bool _hasOwnTime; // Jamnya sudah diatur pengguna, jadi tidak diganti saat tanggalnya berubah.
    private int _wheel;

    public TasksView()
    {
        InitializeComponent();
        NameInput.MaxLength = TaskItem.LongestText;
        Rows.ItemsSource = _rows;
        _settleTimer = new DispatcherTimer(SettleTime, DispatcherPriority.Input, (_, _) => Settle(), Dispatcher) { IsEnabled = false };
        _confirmTimer = new DispatcherTimer(ConfirmTime, DispatcherPriority.Input, (_, _) => AskDelete(false), Dispatcher) { IsEnabled = false };
    }

    /// <summary>Pengguna ingin memilih tanggalnya di kalender.</summary>
    public event Action? CalendarNeeded;

    /// <summary>Formulirnya dibuka atau ditutup, atau tanggalnya diganti.</summary>
    public event Action? FormChanged;

    public bool IsEditing => _edited is not null;

    /// <summary>Daftarnya lebih panjang dari tempatnya.</summary>
    public bool CanScroll => Scroller.ScrollableHeight > 0;

    /// <summary>Tanggal tenggat yang sedang diisi di formulir.</summary>
    public DateTime? Date { get; private set; }

    public void Attach(TaskList tasks)
    {
        _tasks = tasks;
        _tasks.Changed += Refresh;
        Refresh();
    }

    /// <summary>Dipanggil tiap detik selama terlihat, karena "besok" bisa menjadi "hari ini" dan tenggatnya bisa lewat.</summary>
    public void Tick()
    {
        ShowItems();
        if (IsEditing && !_confirmTimer.IsEnabled) Validate();
    }

    /// <summary>Isinya masuk satu per satu.</summary>
    public void Introduce(int delay)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            if (Rows.ItemContainerGenerator.ContainerFromIndex(i) is UIElement row) Motion.Appear(row, x: 18, delay: delay + 30 * Math.Min(i, 4));
        }
    }

    // ---- Daftar ----

    private void Refresh()
    {
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (_tasks.Find(_rows[i].Id) is null) _rows.RemoveAt(i);
        }
        TaskRow? added = null;
        foreach (var item in _tasks.Items)
        {
            if (_rows.All(row => row.Id != item.Id)) _rows.Add(added = new TaskRow(item.Id));
        }
        ShowItems();
        if (!_settleTimer.IsEnabled) Settle();
        Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (added is not null && IsVisible) Enter(added);
    }

    private void ShowItems()
    {
        var now = _tasks.Now;
        foreach (var row in _rows)
        {
            if (_tasks.Find(row.Id) is { } item) row.Show(item, now);
        }
        var (open, late) = (_rows.Count(row => !row.IsDone), _rows.Count(row => row.IsLate));
        Summary.Text = _rows.Count == 0 ? "" : open == 0 ? "semua selesai" : late > 0 ? $"{open} belum selesai, {late} lewat" : $"{open} belum selesai";
    }

    /// <summary>Menyusun barisnya sesuai urutan yang sebenarnya.</summary>
    private void Settle()
    {
        _settleTimer.Stop();
        for (var i = 0; i < _tasks.Items.Count; i++)
        {
            var row = _rows.First(one => one.Id == _tasks.Items[i].Id);
            var at = _rows.IndexOf(row);
            if (at == i) continue;
            _rows.Move(at, i);
            if (IsVisible && row.IsDone) Enter(row);
        }
    }

    private void Enter(TaskRow row)
    {
        Rows.UpdateLayout();
        if (Rows.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement container) return;
        Motion.Appear(container, y: 10);
        if (!row.IsDone) container.BringIntoView();
    }

    // Bukan Click, karena Narrator dan alat sejenisnya mengubah tombolnya tanpa mengklik.
    private void Done_Changed(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var (row, isDone) = ((TaskRow)box.DataContext, box.IsChecked == true);
        if (_tasks.Find(row.Id) is not { } item || item.IsDone == isDone) return; // Hanya menyusul keadaan yang sekarang.
        _settleTimer.Stop();
        _settleTimer.Start();
        _tasks.SetDone(row.Id, isDone);
    }

    private void Row_Click(object sender, RoutedEventArgs e)
    {
        if (_tasks.Find(((TaskRow)((Button)sender).DataContext).Id) is { } item) OpenForm(item);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Add();

    // ---- Formulir ----

    /// <summary>Membuka formulir untuk tugas baru, atau memakai yang sedang terbuka kalau hanya tanggalnya yang dipilih.</summary>
    public void Add(DateTime? date = null)
    {
        if (!IsEditing) OpenForm(new TaskItem { Due = TaskTime.Suggest(_tasks.Now), LeadMinutes = UsualLead });
        if (date is not null) SetDate(date);
    }

    private void OpenForm(TaskItem item)
    {
        _edited = item;
        var isNew = _tasks.Find(item.Id) is null;
        _hasOwnTime = !isNew && item.Due is not null;
        NameInput.Text = item.Text;
        TimeInput.Text = TaskTime.Format((item.Due ?? TaskTime.Suggest(_tasks.Now)).TimeOfDay);
        DeleteButton.Visibility = isNew ? Visibility.Collapsed : Visibility.Visible;
        AskDelete(false);
        SetLead(item.LeadMinutes);
        ShowDate(item.Due?.Date);
        Swap(ListPage, FormPage, 26);
        NameInput.Focus();
        NameInput.CaretIndex = NameInput.Text.Length;
    }

    public void CloseForm()
    {
        if (!IsEditing) return;
        _edited = null;
        Date = null;
        _confirmTimer.Stop();
        Swap(FormPage, ListPage, -26);
        FormChanged?.Invoke();
    }

    private static void Swap(UIElement from, UIElement to, double x)
    {
        from.Visibility = Visibility.Collapsed;
        to.Visibility = Visibility.Visible;
        Motion.Appear(to, x: x);
    }

    public void SetDate(DateTime? date)
    {
        if (!_hasOwnTime && date is { } day)
        {
            var suggested = TaskTime.Suggest(_tasks.Now);
            TimeInput.Text = TaskTime.Format(day.Date == suggested.Date ? suggested.TimeOfDay : Morning);
            _hasOwnTime = false;
        }
        ShowDate(date);
        Motion.Pop(DateButton, from: 0.9);
    }

    private void ShowDate(DateTime? date)
    {
        Date = date?.Date;
        DateButton.Content = Date is { } day ? TaskItem.DescribeDate(day, _tasks.Now) : "Tanpa tenggat";
        TimeInput.IsEnabled = LeadButton.IsEnabled = Date is not null;
        SetLead(_lead);
        Validate();
        FormChanged?.Invoke();
    }

    private void SetLead(int minutes)
    {
        _lead = minutes;
        LeadButton.Content = Date is null ? "Tanpa pengingat" : DescribeLead(minutes);
    }

    private static string DescribeLead(int minutes) => minutes switch
    {
        0 => "Saat tenggatnya",
        < HourMinutes => $"{minutes} menit sebelumnya",
        < DayMinutes => $"{minutes / HourMinutes} jam sebelumnya",
        _ => $"{minutes / DayMinutes} hari sebelumnya"
    };

    private DateTime? DueFromForm => Date + TaskTime.Parse(TimeInput.Text);

    private void Validate()
    {
        if (_edited is null) return;
        var hasTime = Date is null || DueFromForm is not null;
        SaveButton.IsEnabled = hasTime && !string.IsNullOrWhiteSpace(NameInput.Text);
        Hint.Text = !hasTime ? "Jamnya belum benar"
            : DueFromForm <= _tasks.Now && DueFromForm != _edited.Due ? "Waktunya sudah lewat"
            : "";
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (sender == TimeInput) _hasOwnTime |= TimeInput.IsKeyboardFocused;
        Validate();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        if (_edited is null || !SaveButton.IsEnabled) return;
        // Pengingatnya bisa saja baru disampaikan selama formulirnya terbuka, jadi berangkat dari isi yang terbaru.
        var item = (_tasks.Find(_edited.Id) ?? _edited) with { Text = NameInput.Text.Trim(), Due = DueFromForm, LeadMinutes = _lead };
        CloseForm();
        _tasks.Put(item);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseForm();

    /// <summary>Klik pertama hanya meminta kepastian.</summary>
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!_confirmTimer.IsEnabled)
        {
            AskDelete(true);
            return;
        }
        var id = _edited!.Id;
        CloseForm();
        _tasks.Remove(id);
    }

    private void AskDelete(bool isAsking)
    {
        _confirmTimer.Stop();
        if (isAsking) _confirmTimer.Start();
        if (isAsking) DeleteButton.SetResourceReference(ForegroundProperty, "Warning");
        else DeleteButton.ClearValue(ForegroundProperty);
        if (isAsking) Hint.Text = "Klik lagi untuk menghapus";
        else Validate();
        if (isAsking) Motion.Appear(Hint, x: -8);
    }

    private void Form_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseForm();
        else if (e.Key == Key.Enter && e.OriginalSource is TextBox) Save();
        else return;
        e.Handled = true;
    }

    // ---- Jam ----

    /// <summary>Klik pertama memilih seluruh jamnya, supaya langsung bisa diganti dengan mengetik.</summary>
    private void Time_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (TimeInput.IsKeyboardFocused) return;
        TimeInput.Focus();
        e.Handled = true;
    }

    private void Time_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => TimeInput.SelectAll();

    private void Time_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (TaskTime.Parse(TimeInput.Text) is { } time) TimeInput.Text = TaskTime.Format(time);
    }

    /// <summary>Di atas jamnya berubah satu jam, di atas menitnya lima menit.</summary>
    private void Time_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        _wheel += e.Delta; // Touchpad mengirim banyak gerakan kecil.
        var steps = _wheel / Mouse.MouseWheelDeltaForOneLine;
        _wheel -= steps * Mouse.MouseWheelDeltaForOneLine;
        StepTime(e.GetPosition(TimeInput).X < TimeInput.ActualWidth / 2, steps);
    }

    private void Time_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down)) return;
        var caret = TimeInput.CaretIndex;
        StepTime(caret < 3, e.Key == Key.Up ? 1 : -1);
        TimeInput.Select(caret < 3 ? 0 : 3, 2);
        e.Handled = true;
    }

    private void StepTime(bool isHour, int steps)
    {
        if (TaskTime.Parse(TimeInput.Text) is not { } time) return;
        for (var i = 0; i < Math.Abs(steps); i++) time = TaskTime.Step(time, isHour ? HourMinutes : 5, Math.Sign(steps));
        _hasOwnTime |= steps != 0;
        TimeInput.Text = TaskTime.Format(time);
    }

    // ---- Menu pilihan ----

    private void Date_Click(object sender, RoutedEventArgs e)
    {
        var today = _tasks.Now.Date;
        var menu = NearDates.Select(near =>
        {
            var date = today.AddDays(near.Days);
            return Choice(near.Name, date == Date, () => SetDate(date), date.ToString("ddd, d MMM", Indonesian));
        }).ToList();
        menu.Add(Choice("Pilih di kalender", false, () => CalendarNeeded?.Invoke()));
        menu.Add(Choice("Tanpa tenggat", Date is null, () => SetDate(null)));
        OpenMenu(DateButton, menu);
    }

    private void Lead_Click(object sender, RoutedEventArgs e) =>
        OpenMenu(LeadButton, Leads.Select(lead => Choice(DescribeLead(lead), lead == _lead, () => SetLead(lead))));

    private static MenuItem Choice(string name, bool isChosen, Action choose, string detail = "")
    {
        var label = new TextBlock(new Run(name));
        if (detail.Length > 0)
        {
            var run = new Run($"  {detail}") { FontSize = 12 };
            run.SetResourceReference(ForegroundProperty, "Dim");
            label.Inlines.Add(run);
        }
        var item = new MenuItem { Header = label, IsChecked = isChosen };
        item.Click += (_, _) => choose();
        return item;
    }

    private void OpenMenu(Button button, IEnumerable<MenuItem> items)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("CardMenu"), PlacementTarget = button, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
        foreach (var item in items) menu.Items.Add(item);
        menu.Opened += (_, _) => Motion.Appear((UIElement)menu.Template.FindName("Card", menu), y: -8);
        menu.IsOpen = true;
    }
}
