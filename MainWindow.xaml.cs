using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Widget.Services;
using MediaState = Widget.Services.MediaState;

namespace Widget;

/// <summary>
/// Isi widget. Bentuk, gerakan, dan letaknya di layar ada di MainWindow.Shell.cs, suasana cuacanya di MainWindow.Scene.cs, dan
/// kaca untuk tema Kaca di MainWindow.Glass.cs.
/// </summary>
public partial class MainWindow : Window
{
    private const long PausedSongVisibleMs = 30_000;
    private const long PreviousSkipMs = 3_000;
    private const int BatteryReadEveryTicks = 15;
    private const int LookEveryTicks = 10;
    private const long AwayMs = 60_000; // Selama ini tanpa mouse dan keyboard berarti penggunanya sedang tidak di depan laptop.
    private const int FocusGraceMs = 150;
    private const double NoticeLine = 20; // Tinggi satu baris judul kabar.

    private readonly Settings _settings;
    private readonly WidgetViewModel _model = new();
    private readonly MediaService _media = new();
    private readonly LyricsService _lyrics;
    private readonly WeatherService _weather = new();
    private readonly SystemMonitor _system = new();
    private readonly BatteryAlert _batteryAlert = new();
    private readonly NoticeQueue _notices = new();
    private readonly TaskList _tasks = new(TimeProvider.System, Path.Combine(Settings.Folder, "tasks.json"));
    private readonly FullscreenDetector _fullscreen = new();
    private readonly DispatcherTimer _timer;
    private readonly ContextMenu _menu;
    private readonly MenuItem _autoMinimizeItem;
    private readonly IntPtr _handle;

    private FrameworkElement _view;
    private Notice? _notice; // Kabar yang sedang tampil di NoticeView.
    private FrameworkElement? _extra; // Kalender, daftar lagu, atau lirik, kalau sedang dibuka di dalam panel.
    private double _panelHeight;
    private bool _hasTimeline;
    private bool _isPickingDate; // Kalendernya dibuka dari formulir tugas.
    private SettingsWindow? _settingsWindow;
    private bool _choosingFolder;

    private int _ticks;
    private bool _panelOpen;
    private long _panelClosedAt = long.MinValue / 2;
    private long _songVisibleUntil;
    private long _skippedBackAt = long.MinValue / 2;
    private IntPtr _focusBefore;

    public MainWindow(Settings settings)
    {
        InitializeComponent();
        DataContext = _model;
        _settings = settings;
        _menu = (ContextMenu)Resources["Menu"];
        _autoMinimizeItem = (MenuItem)_menu.Items[0];

        _view = IdleView;
        foreach (var view in new FrameworkElement[] { BarView, IdleView, SongView, NoticeView, PanelView })
        {
            SetActive(view, view == _view);
        }

        // Jendela dibuat cukup untuk panel terlengkap sejak awal supaya animasi tidak perlu mengubah ukuran jendela.
        Width = PanelView.Width + Skin.Room.Width + 2 * Slack;
        // Kalender, daftar lagu, dan lirik tidak pernah tampil bersamaan.
        Height = FixedSections.Sum(section => section.Height) + Math.Max(CalendarSection.Height, SongsSection.Height)
            + Skin.Room.Height + 2 * Slack;

        _handle = new WindowInteropHelper(this).EnsureHandle();
        // Tidak muncul di Alt+Tab, dan mengklik widget tidak merebut fokus dari aplikasi yang sedang dipakai.
        Native.SetWindowLong(_handle, Native.GWL_EXSTYLE,
            Native.GetWindowLong(_handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(_handle)!.AddHook(OnWindowMessage);

        PrepareShell();
        PrepareScene();
        _media.Changed += OnMediaChanged;
        _media.Moved += ShowTimeline;
        SongSeek.Attach(_media);
        PanelSeek.Attach(_media);
        _lyrics = new LyricsService(_settings, _media, () => SongsSection.CurrentSong);
        _lyrics.Changed += OnLyricsChanged;
        LyricsSection.Attach(_lyrics, _media);
        _weather.Changed += OnWeatherChanged;
        SongsSection.Attach(_settings, _media);
        SongsSection.ChooseFolder += ChooseMusicFolder;
        InfoSection.Attach(_settings, _tasks);
        InfoSection.CityNeeded += () => OpenSettings(chooseCity: true);
        InfoSection.Tasks.CalendarNeeded += PickDate;
        InfoSection.Tasks.FormChanged += OnTaskFormChanged;
        CalendarSection.DayChosen += OnDayChosen;
        _tasks.Changed += OnTasksChanged;
        _tasks.Reminding += Remind;
        Appearance.Changing += () => Motion.FadeFromHere(Shell);
        Appearance.Changed += WearSkin;
        _settings.Changed += ApplySettings;
        ApplySettings();

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
    }

    public void Start()
    {
        _model.SetTime(DateTime.Now);
        _tasks.Load();
        StayAwake();
        Show();
        ReadBattery();
        _timer.Start();
        _ = _media.StartAsync();
    }

    /// <summary>Dipanggil saat ikon tray diklik kiri.</summary>
    public void TogglePanel()
    {
        // Mengklik tray membuat panel kehilangan fokus dan tertutup lebih dulu; jangan langsung dibuka lagi.
        var justClosed = Environment.TickCount64 - _panelClosedAt < 300;
        if (_panelOpen) ClosePanel(returnFocus: true);
        else if (!justClosed && IsVisible) OpenPanel();
    }

    /// <summary>Dipanggil saat ikon tray diklik kanan.</summary>
    public void OpenMenu()
    {
        TakeFocus();
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    // ---- Pengaturan ----

    private void ApplySettings()
    {
        Appearance.Apply(_settings);
        _autoMinimizeItem.IsChecked = _settings.AutoMinimize;
        _weather.City = _settings.ShowWeather ? _settings.City : null;
        _lyrics.IsEnabled = _settings.ShowMusic && _settings.ShowLyrics;
        ReadMedia();
        ArrangeViews();
        if (_placed != _settings.Position) ApplyPosition(animate: true);
        _shell.Refresh(); // Lengkungan sudut dan celah di tepinya bisa berubah.
        if (_settingsWindow is not null) StayAwake(); // Supaya hasil pengaturannya langsung terlihat.
        UpdateView();
    }

    /// <summary>Bagian panel yang tingginya tetap. Sisanya adalah tempat kalender, daftar lagu, dan lirik.</summary>
    private IEnumerable<FrameworkElement> FixedSections =>
        PanelView.Children.Cast<FrameworkElement>().Where(section => section != CalendarHost && section != MusicHost);

    /// <summary>Menampilkan bagian yang dipilih dan menyesuaikan ukuran tampilannya.</summary>
    private void ArrangeViews()
    {
        var weather = _settings.ShowWeather && _model.HasWeather;
        var battery = _settings.ShowBattery;
        SetVisible(IdleWeather, weather);
        SetVisible(IdleBattery, battery);
        WeatherGap.Width = GapFor(weather);
        BatteryGap.Width = GapFor(battery);
        IdleView.Width = 190 + (weather ? 75 : 0) + (battery ? 80 : 0);

        SetVisible(SongSeek, _hasTimeline);
        SongView.Height = _hasTimeline ? 52 : 48;
        var lineRoom = _hasTimeline ? 8 : 0;
        SongOpen.Padding = new Thickness(8, 0, 8, lineRoom);
        SongButtons.Margin = new Thickness(0, 0, 8, lineRoom);

        SetVisible(MusicSection, _settings.ShowMusic);
        SetVisible(SeekSection, _settings.ShowMusic && _hasTimeline);
        SetVisible(InfoSection, _settings.ShowWeather || _settings.ShowTasks);
        InfoSection.Arrange(weather);
        SetVisible(SystemSection, _settings.ShowSystem);
        SetVisible(BatterySection, battery);

        SetVisible(LyricsToggle, HasLyricsButton);
        CalendarToggle.IsChecked = _extra == CalendarSection;
        SongsToggle.IsChecked = _extra == SongsSection;
        LyricsToggle.IsChecked = _extra == LyricsSection;
        _panelHeight = FixedSections.Where(section => section.Visibility == Visibility.Visible).Sum(section => section.Height)
            + (_extra?.Height ?? 0);
        MoveShell(_view == PanelView ? Spring.Pace.Smooth : Spring.Pace.Quick);
        SetScene();
    }

    private static GridLength GapFor(bool visible) => visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

    private static void SetVisible(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void OpenSettings(bool chooseCity)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, _model);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Show();
        _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate(); // Panel yang masih terbuka tertutup sendiri karena kehilangan fokus.
        if (chooseCity) _settingsWindow.FocusCity();
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings(chooseCity: false);

    // ---- Isi dan tampilan yang aktif ----

    private void Tick()
    {
        _model.SetTime(DateTime.Now);
        if (++_ticks % BatteryReadEveryTicks == 0) ReadBattery();
        if (_ticks % LookEveryTicks == 0) RefreshLook();
        _system.Measure();
        if (_panelOpen)
        {
            _model.Load = _system.Status;
            InfoSection.Tasks.Tick();
        }
        if (_extra == CalendarSection) CalendarSection.UpdateToday();
        _weather.Tick();
        HideBehindFullscreen();
        if (_settings.ShowTasks) _tasks.Tick();
        UpdateView();
    }

    private void ReadBattery()
    {
        var before = _model.Battery;
        var now = _model.Battery = Battery.Read();
        var isWorse = _batteryAlert.ShouldShow(now);
        if (!now.IsLow) _notices.Remove(notice => notice.Kind == NoticeKind.LowBattery);
        if (!_settings.ShowBattery) return;

        if (isWorse)
        {
            Tell(new Notice(NoticeKind.LowBattery, $"Baterai {now.Percent}%, colok charger", Glyph: _model.BatteryGlyph) { IsWarning = true });
        }
        else if (_settings.PeekOnChange && before.Exists && now.Exists)
        {
            var news = now.PluggedIn != before.PluggedIn ? $"Charger {(now.PluggedIn ? "tersambung" : "dilepas")}, {now.Percent}%"
                : now is { PluggedIn: true, Percent: 100 } && before.Percent < 100 ? "Baterai penuh, charger bisa dilepas"
                : null;
            if (news is not null) Tell(new Notice(NoticeKind.Power, news, Glyph: _model.BatteryGlyph));
        }
    }

    private void OnMediaChanged()
    {
        ReadMedia();
        ShowTimeline();
        SetVisible(LyricsToggle, HasLyricsButton);
        if (_extra == LyricsSection && !HasLyricsButton) ShowExtra(null); // Pemutarnya ditutup.
        else UpdateView();
    }

    /// <summary>Garis lagu baru ditampilkan kalau pemutarnya memberi tahu posisinya.</summary>
    private void ShowTimeline()
    {
        if (_hasTimeline == _media.HasTimeline) return;
        _hasTimeline = _media.HasTimeline;
        ArrangeViews();
    }

    private void ReadMedia()
    {
        // Setelah dijeda, lagu tetap tampil sebentar supaya mudah dilanjutkan.
        if (_model.IsPlaying) _songVisibleUntil = Environment.TickCount64 + PausedSongVisibleMs;
        var media = _settings.ShowMusic ? _media.Current : null;
        if (IsNews(_model.Media, media)) Peek();
        if (media is null || _model.Media is not { } previous || (media.Title, media.Artist) == (previous.Title, previous.Artist))
        {
            _model.Media = media;
            return;
        }

        // Lagu baru masuk dari kanan, atau dari kiri kalau pengguna baru saja mundur ke lagu sebelumnya.
        var direction = Environment.TickCount64 - _skippedBackAt < PreviousSkipMs ? -1 : 1;
        _skippedBackAt = long.MinValue / 2;
        Motion.SlideAway(_panelOpen ? PanelStage : SongStage, -26 * direction);
        _model.Media = media;
        IntroduceSong(direction);
    }

    /// <summary>Lagunya berganti, baru diputar, dilanjutkan, atau dijeda.</summary>
    private static bool IsNews(MediaState? before, MediaState? now) => now is not null && (before is null
        ? now.IsPlaying
        : (now.Title, now.Artist, now.IsPlaying) != (before.Title, before.Artist, before.IsPlaying));

    private bool HasLyricsButton => _lyrics.IsEnabled && _model.Media is not null;

    /// <summary>Yang terbuka kalau pengguna tidak sedang membuka kalender atau daftar lagu.</summary>
    private FrameworkElement? UsualExtra =>
        HasLyricsButton && _settings.LyricsOpen && _lyrics.Status == LyricsStatus.Ready ? LyricsSection : null;

    private void OnLyricsChanged()
    {
        if (_panelOpen && _extra is null && UsualExtra is { } lyrics) ShowExtra(lyrics);
    }

    private void OnWeatherChanged()
    {
        var before = _model.WeatherNow;
        _model.SetWeather(_settings.City, _weather.Report, _weather.HasFailed);
        ArrangeViews();
        if (!_settings.PeekOnChange || before is null || _model.WeatherNow is not { } now || !WeatherLook.IsNews(before.Code, now.Code)) return;
        Tell(new Notice(NoticeKind.Weather, $"{WeatherLook.DescribeChange(before.Code, now.Code)}, {_model.Temperature}", Icon: _model.WeatherIcon));
    }

    private void UpdateView()
    {
        var now = Environment.TickCount64;
        var isMissing = _notices.Current is { MustBeSeen: true } && Native.SinceLastInput() > AwayMs;
        _notices.Update(now, canShow: IsVisible && !_panelOpen, isHeld: _isLit || isMissing);
        if (_notices.Current is { } notice && notice != _notice) ShowNotice(notice);
        else if (_notice is not null) DescribeReminder(_notice);
        FrameworkElement next =
            _panelOpen ? PanelView
            : _notices.Current is not null ? NoticeView
            : !IsInUse ? BarView
            : _model.Media is not null && (_model.IsPlaying || now < _songVisibleUntil) ? SongView
            : IdleView;
        _art.SetMood(_model.IsPlaying, _isLit);
        if (next != _view) SwitchTo(next);
        if (_notices.Current is null) _notice = null;
        // Dicari sejak tampilan kecilnya disentuh, supaya sudah ada saat panelnya dibuka. Selama widgetnya hanya muncul
        // sendiri, judul lagunya tidak dikirim ke mana-mana.
        var isTouched = _isHovered || !_settings.AutoMinimize;
        _lyrics.IsExpected = IsVisible && _settings.LyricsOpen && (next == PanelView || (next == SongView && isTouched));
        _lyrics.IsShown = _panelOpen && _extra == LyricsSection;
    }

    // ---- Kabar singkat ----

    private void Tell(Notice notice)
    {
        _notices.Add(notice);
        UpdateView();
    }

    /// <summary>Mengisi NoticeView dengan kabar tersebut dan menyesuaikan ukurannya.</summary>
    private void ShowNotice(Notice notice)
    {
        _notice = notice;
        var isReminder = notice.Kind == NoticeKind.Reminder;
        NoticeTitle.Text = notice.Title;
        NoticeGlyph.Text = notice.Glyph;
        NoticeDrawing.Data = notice.Icon;
        foreach (var text in new[] { NoticeTitle, NoticeGlyph })
        {
            if (notice.IsWarning) text.SetResourceReference(ForegroundProperty, "Warning");
            else text.ClearValue(ForegroundProperty);
        }

        SetVisible(NoticeDetail, isReminder);
        SetVisible(NoticeButtons, isReminder);
        SetVisible(NoticeScene, notice.Kind == NoticeKind.Weather);
        NoticeTitle.TextWrapping = isReminder ? TextWrapping.Wrap : TextWrapping.NoWrap;
        NoticeTitle.MaxHeight = isReminder ? 2 * NoticeLine : NoticeLine;
        NoticeOpen.Padding = isReminder ? new Thickness(14, 12, 14, 50) : new Thickness(14, 0, 14, 0);
        NoticeView.Width = isReminder ? SongView.Width : 310;
        NoticeView.Height = 44;
        if (isReminder)
        {
            DescribeReminder(notice);
            NoticeView.Height = double.NaN; // Setinggi teksnya, yang bisa satu atau dua baris.
            SetVisible(NoticeView, true); // Selama tersembunyi, ukurannya selalu dianggap nol.
            NoticeView.Measure(new Size(NoticeView.Width, double.PositiveInfinity));
            NoticeView.Height = NoticeView.DesiredSize.Height;
        }
        if (_view != NoticeView) return;
        Introduce(NoticeView); // Menggantikan kabar sebelumnya di tempat yang sama.
        MoveShell(Spring.Pace.Quick);
    }

    /// <summary>Sisa waktunya terus berkurang selama pengingatnya tampil.</summary>
    private void DescribeReminder(Notice notice)
    {
        if (notice.Task is { } id && _tasks.Find(id) is { } task) NoticeDetail.Text = task.DescribeReminder(_tasks.Now);
    }

    private void Notice_Click(object sender, RoutedEventArgs e)
    {
        if (_notice is { Kind: NoticeKind.Reminder }) InfoSection.Show(InfoPage.Tasks);
        else if (_notice is { Kind: NoticeKind.Weather }) InfoSection.Show(InfoPage.Weather);
        _notices.Remove(notice => notice.Kind == NoticeKind.Reminder); // Semuanya sudah terlihat di daftarnya.
        OpenPanel();
    }

    private void NoticeDone_Click(object sender, RoutedEventArgs e)
    {
        if (_notice?.Task is not { } id) return;
        _notices.Add(new Notice(NoticeKind.Answer, "Tugasnya selesai", Glyph: "\uE73E"));
        _tasks.SetDone(id, true); // Sekaligus menghapus kabarnya lewat OnTasksChanged.
        UpdateView();
    }

    private void NoticeSnooze_Click(object sender, RoutedEventArgs e)
    {
        if (_notice?.Task is not { } id) return;
        _tasks.Snooze(id);
        _notices.Remove(notice => notice.Task == id);
        if (_tasks.Find(id)?.NextReminder is { } next) _notices.Add(new Notice(NoticeKind.Answer, $"Diingatkan lagi pukul {next:HH\\:mm}", Glyph: "\uE823"));
        UpdateView();
    }

    // ---- Tugas dan pengingat ----

    private void Remind(TaskItem task)
    {
        if (_settings.ReminderSound) Native.PlayReminder();
        if (_panelOpen) InfoSection.Show(InfoPage.Tasks);
        Tell(new Notice(NoticeKind.Reminder, task.Text, Glyph: "\uEA8F", Task: task.Id));
    }

    private void OnTasksChanged()
    {
        _notices.Remove(notice => notice.Task is { } id && _tasks.Find(id) is null or { IsDone: true });
        CalendarSection.Mark(_tasks.Items.Where(task => !task.IsDone && task.Due is not null).Select(task => task.Due!.Value.Date), InfoSection.Tasks.Date);
        UpdateView();
    }

    private void OnTaskFormChanged()
    {
        CalendarSection.Mark(chosen: InfoSection.Tasks.Date);
        if (_isPickingDate && !InfoSection.Tasks.IsEditing) ClosePicker();
    }

    /// <summary>Membuka kalender untuk memilih tanggal di formulir tugas.</summary>
    private void PickDate()
    {
        _isPickingDate = true;
        CalendarSection.ShowMonthOf(InfoSection.Tasks.Date ?? DateTime.Today);
        ShowExtra(CalendarSection);
    }

    private void ClosePicker()
    {
        _isPickingDate = false;
        if (_extra == CalendarSection) ShowExtra(UsualExtra);
    }

    /// <summary>Tanggal yang diklik menjadi tenggat di formulir, atau memulai tugas baru untuk tanggal itu.</summary>
    private void OnDayChosen(DateTime date)
    {
        InfoSection.Show(InfoPage.Tasks);
        InfoSection.Tasks.Add(date);
        if (_isPickingDate) ClosePicker();
    }

    private void HideBehindFullscreen()
    {
        if (_drag == Drag.Moving) return;
        var covered = _fullscreen.IsCovered(MonitorInfo.FromWindow(_handle), _handle);
        if (covered == !IsVisible) return;
        if (covered)
        {
            ClosePanel(returnFocus: false);
            Hide();
        }
        else
        {
            Show();
            ApplyPosition(animate: false); // Sekaligus mengembalikannya ke atas jendela lain.
        }
    }

    // ---- Panel ----

    private void OpenPanel()
    {
        if (_panelOpen) return;
        _panelOpen = true;
        _model.Load = _system.Status;
        ShowExtra(UsualExtra, animate: false);
        TakeFocus(); // Supaya panel tertutup saat pengguna mengklik di luar, dan Esc berfungsi.
    }

    private void ClosePanel(bool returnFocus)
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        _panelClosedAt = Environment.TickCount64;
        UpdateView();
        if (returnFocus) ReleaseFocus();
    }

    /// <summary>
    /// Membuka kalender, daftar lagu, atau lirik. Hanya satu yang terbuka, supaya panelnya tidak terlalu tinggi.
    /// </summary>
    private void ShowExtra(FrameworkElement? extra, bool animate = true)
    {
        _extra = extra;
        var calendar = extra == CalendarSection ? extra.Height : 0;
        var music = extra is null || extra == CalendarSection ? 0 : extra.Height;
        if (music > 0) // Kalau ditutup, isinya dibiarkan terlihat selama tempatnya mengecil.
        {
            SetVisible(SongsSection, extra == SongsSection);
            SetVisible(LyricsSection, extra == LyricsSection);
        }
        if (animate)
        {
            if (calendar > 0) SetVisible(CalendarHost, true);
            if (music > 0) SetVisible(MusicHost, true);
            _hosts.MoveTo(Spring.Pace.Smooth, calendar, music);
            if (extra is not null) Motion.Appear(extra, y: -16, delay: 50);
        }
        else
        {
            _hosts.JumpTo(calendar, music);
        }
        ArrangeViews();
        UpdateView();
    }

    private void ChooseMusicFolder()
    {
        _choosingFolder = true; // Panel tetap terbuka walaupun fokusnya pindah ke jendela pemilih folder.
        SongsView.AskFolder(this, _settings);
        _choosingFolder = false;
        if (_panelOpen) Activate();
    }

    private void TakeFocus()
    {
        var current = Native.GetForegroundWindow();
        if (current != _handle) _focusBefore = current;
        Activate();
        Focus(); // Tombol yang terakhir difokuskan bisa sudah tersembunyi, dan tanpa fokus Esc tidak berfungsi.
    }

    /// <summary>
    /// Kalau widget memegang fokus tanpa membutuhkannya, menyerahkannya ke jendela sebelumnya, atau ke aplikasi
    /// teratas kalau jendela itu sudah ditutup.
    /// </summary>
    private void ReleaseFocus()
    {
        if (_panelOpen || _menu.IsOpen || Native.GetForegroundWindow() != _handle) return;
        var canReturn = Native.IsWindowVisible(_focusBefore) && !Native.IsIconic(_focusBefore);
        Native.SetForegroundWindow(canReturn ? _focusBefore : Native.TopAppWindow());
    }

    protected override async void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // Saat aplikasi yang sedang dipakai ditutup, Windows bisa memilih widget sebagai penggantinya.
        // Ditunda sebentar karena alat aksesibilitas mengaktifkan jendela dulu, baru menekan tombolnya.
        await Task.Delay(FocusGraceMs);
        ReleaseFocus();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_choosingFolder) return;
        _focusBefore = IntPtr.Zero;
        ClosePanel(returnFocus: false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        ClosePanel(returnFocus: true);
        e.Handled = true;
    }

    /// <summary>Alt+F4 cukup menutup panel. Keluar dilakukan lewat menu, yang mengabaikan pembatalan ini.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = true;
        ClosePanel(returnFocus: true);
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenPanel();

    private void Close_Click(object sender, RoutedEventArgs e) => ClosePanel(returnFocus: true);

    // Bukan Click, karena Narrator dan alat sejenisnya mengubah tombolnya tanpa mengklik.
    private void Extra_Checked(object sender, RoutedEventArgs e)
    {
        var section = SectionOf(sender);
        if (_extra == section) return; // Tombolnya hanya menyusul keadaan yang sekarang.
        _isPickingDate = false;
        if (section == CalendarSection) CalendarSection.ShowToday();
        else if (section == SongsSection) SongsSection.Open();
        ShowExtra(section);
        if (section == LyricsSection) RememberLyrics(open: true);
    }

    private void Extra_Unchecked(object sender, RoutedEventArgs e)
    {
        // Kalau yang satu tertutup karena yang lain dibuka, _extra sudah berisi yang baru.
        var section = SectionOf(sender);
        if (_extra != section) return;
        _isPickingDate = false;
        ShowExtra(section == LyricsSection ? null : UsualExtra);
        if (section == LyricsSection) RememberLyrics(open: false);
    }

    private FrameworkElement SectionOf(object toggle) =>
        toggle == CalendarToggle ? CalendarSection : toggle == SongsToggle ? SongsSection : LyricsSection;

    private void RememberLyrics(bool open)
    {
        if (_settings.LyricsOpen != open) _settings.Update(settings => settings.LyricsOpen = open);
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        _skippedBackAt = Environment.TickCount64;
        _ = _media.PreviousAsync();
    }

    private void Play_Click(object sender, RoutedEventArgs e) => _ = _media.ToggleAsync();

    private void Next_Click(object sender, RoutedEventArgs e) => _ = _media.NextAsync();

    // ---- Menu klik kanan ----

    private void Reach_ContextMenuOpening(object sender, ContextMenuEventArgs e) => TakeFocus();

    private void Menu_Opened(object sender, RoutedEventArgs e) => Motion.Appear((UIElement)_menu.Template.FindName("Card", _menu), y: -8);

    private void Menu_Closed(object sender, RoutedEventArgs e)
    {
        RestSoon();
        // Pilihan menu baru dijalankan setelah menunya tertutup, dan bisa membuka jendela yang butuh fokus.
        Dispatcher.BeginInvoke(ReleaseFocus, DispatcherPriority.Background);
    }

    private void AutoMinimize_Click(object sender, RoutedEventArgs e) =>
        _settings.Update(settings => settings.AutoMinimize = _autoMinimizeItem.IsChecked);

    private void ResetPosition_Click(object sender, RoutedEventArgs e) => MoveTo(new Position());

    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
