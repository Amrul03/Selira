using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>Jendela pengaturan. Setiap perubahan langsung berlaku dan langsung disimpan.</summary>
public partial class SettingsWindow : Window
{
    private const int SearchDelayMs = 350;
    private const int ShortestSearch = 2;

    private readonly Settings _settings;
    private readonly Spring _themeMarker;
    private readonly Dictionary<ThemeChoice, Skin> _samples = [];
    private CancellationTokenSource? _search;
    private bool _refreshing;
    private (string Surface, string Accent, double Radius) _shownLook;

    public SettingsWindow(Settings settings, WidgetViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        _settings = settings;
        MaxHeight = SystemParameters.WorkArea.Height;
        _themeMarker = new Spring(2, place => ThemeMarker.Margin = new Thickness(place[0], place[1], 0, 0));
        foreach (RadioButton choice in ThemeChoices.Children) choice.Content = new ThemePreview();
        _settings.Changed += ShowThemes;
        ShowThemes();
        _settings.Changed += Refresh;
        Appearance.Changing += FadeOldTheme;
        Appearance.Changed += StyleTitleBar;
        Loaded += (_, _) =>
        {
            MarkTheme(animate: false); // Letak pilihannya baru diketahui setelah jendelanya ditata.
            var delay = 0;
            foreach (var card in new[] { ContentCard, LookCard, BehaviorCard }) Motion.Appear(card, y: 18, delay: delay += 50);
        };
        Refresh();
    }

    public void FocusCity() => CityBox.Focus();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        StyleTitleBar();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Refresh(); // Jalan otomatis bisa saja baru dimatikan lewat Windows.
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _search?.Cancel();
        _settings.Changed -= Refresh;
        _settings.Changed -= ShowThemes;
        Appearance.Changing -= FadeOldTheme;
        Appearance.Changed -= StyleTitleBar;
        _themeMarker.Stop();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        // Esc pertama menutup hasil pencarian, yang berikutnya menutup jendela.
        if (Results.IsVisible) CityBox.Clear();
        else Close();
        e.Handled = true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (!CityBlock.IsMouseOver) HideResults();
    }

    private void FadeOldTheme() => Motion.FadeFromHere(Root);

    private void StyleTitleBar() => Native.StyleTitleBar(
        new WindowInteropHelper(this).Handle, dark: !Appearance.IsLight, ((SolidColorBrush)FindResource("Surface")).Color);

    /// <summary>Menyamakan isi jendela dengan pengaturan yang berlaku.</summary>
    private void Refresh()
    {
        _refreshing = true;
        WeatherSwitch.IsChecked = _settings.ShowWeather;
        EffectsSwitch.IsChecked = _settings.ShowWeatherEffects;
        TasksSwitch.IsChecked = _settings.ShowTasks;
        ReminderSoundSwitch.IsChecked = _settings.ReminderSound;
        MusicSwitch.IsChecked = _settings.ShowMusic;
        LyricsSwitch.IsChecked = _settings.ShowLyrics;
        SystemSwitch.IsChecked = _settings.ShowSystem;
        BatterySwitch.IsChecked = _settings.ShowBattery;
        AutoMinimizeSwitch.IsChecked = _settings.AutoMinimize;
        PeekSwitch.IsChecked = _settings.PeekOnChange;
        SetEnabled(CityBlock, _settings.ShowWeather);
        SetEnabled(EffectsSwitch, _settings.ShowWeather);
        SetEnabled(ReminderSoundSwitch, _settings.ShowTasks);
        SetEnabled(FolderBlock, _settings.ShowMusic);
        SetEnabled(LyricsSwitch, _settings.ShowMusic);
        WeatherSummary.Visibility = _settings.ShowWeather ? Visibility.Visible : Visibility.Hidden;
        FolderName.Text = $"Folder lagu: {_settings.MusicFolderName}";
        FolderPath.Text = _settings.MusicFolderPath;
        FolderPath.ToolTip = _settings.MusicFolderPath;

        foreach (RadioButton choice in ThemeChoices.Children) choice.IsChecked = (ThemeChoice)choice.Tag == _settings.Theme;
        if (IsLoaded) MarkTheme(animate: true);
        var isCustom = _settings.Theme == ThemeChoice.Custom;
        Motion.SetShown(CustomBlock, isCustom);
        Motion.SetUnfold(CustomHost, isCustom ? CustomBlock.Height : 0);
        ShowColor(_settings.CustomSurfaceColor, SurfaceSwatches, SurfaceBox);
        ShowColor(_settings.CustomAccentColor, AccentSwatches, AccentBox);
        RadiusSlider.Value = _settings.CornerRadius;
        RadiusText.Text = $"{_settings.CornerRadius:0} px";
        foreach (RadioButton spot in Spots.Children) spot.IsChecked = PositionOf(spot) == _settings.Position;

        AutostartSwitch.IsChecked = Autostart.IsEnabled;
        _refreshing = false;
    }

    private void MarkTheme(bool animate)
    {
        if (ThemeChoices.Children.Cast<RadioButton>().FirstOrDefault(choice => choice.IsChecked == true) is not { } chosen) return;
        var place = chosen.TranslatePoint(default, ThemeChoices);
        (ThemeMarker.Width, ThemeMarker.Height) = (chosen.ActualWidth, chosen.ActualHeight);
        if (animate) _themeMarker.MoveTo(Spring.Pace.Large, place.X, place.Y);
        else _themeMarker.JumpTo(place.X, place.Y);
    }

    /// <summary>Menggambar contoh semua tema, dengan warna kustom dan lengkungan sudut yang berlaku.</summary>
    private void ShowThemes()
    {
        var look = (_settings.CustomSurface, _settings.CustomAccent, _settings.CornerRadius);
        if (look == _shownLook) return;
        _shownLook = look;
        foreach (RadioButton card in ThemeChoices.Children)
        {
            var choice = (ThemeChoice)card.Tag;
            ThemeChoice[] halves = choice == ThemeChoice.Auto ? [ThemeChoice.Dark, ThemeChoice.Light] : [choice];
            ((ThemePreview)card.Content).Show(_settings.CornerRadius, [.. halves.Select(SampleOf)]);
        }
    }

    /// <summary>Hanya warna tema kustom yang bisa berubah selama jendela ini terbuka, jadi yang lain cukup dimuat sekali.</summary>
    private Skin SampleOf(ThemeChoice choice)
    {
        if (choice != ThemeChoice.Custom && _samples.TryGetValue(choice, out var sample)) return sample;
        return _samples[choice] = Appearance.Preview(choice, _settings);
    }

    private static void SetEnabled(UIElement element, bool enabled)
    {
        element.IsEnabled = enabled;
        Motion.FadeTo(element, enabled ? 1 : 0.45);
    }

    private static void ShowColor(Color color, Panel swatches, TextBox box)
    {
        foreach (RadioButton swatch in swatches.Children) swatch.IsChecked = ColorOf(swatch) == color;
        if (!box.IsKeyboardFocused) box.Text = Palette.Format(color); // Yang sedang diketik tidak diganggu.
    }

    private static Color ColorOf(RadioButton swatch) => ((SolidColorBrush)swatch.Background).Color;

    private void Change(Action<Settings> change)
    {
        if (!_refreshing) _settings.Update(change);
    }

    private void Switch_Changed(object sender, RoutedEventArgs e)
    {
        var isOn = ((CheckBox)sender).IsChecked == true;
        Change(settings =>
        {
            if (sender == WeatherSwitch) settings.ShowWeather = isOn;
            else if (sender == EffectsSwitch) settings.ShowWeatherEffects = isOn;
            else if (sender == TasksSwitch) settings.ShowTasks = isOn;
            else if (sender == ReminderSoundSwitch) settings.ReminderSound = isOn;
            else if (sender == MusicSwitch) settings.ShowMusic = isOn;
            else if (sender == LyricsSwitch) settings.ShowLyrics = isOn;
            else if (sender == SystemSwitch) settings.ShowSystem = isOn;
            else if (sender == BatterySwitch) settings.ShowBattery = isOn;
            else if (sender == PeekSwitch) settings.PeekOnChange = isOn;
            else settings.AutoMinimize = isOn;
        });
    }

    private void Theme_Checked(object sender, RoutedEventArgs e) =>
        Change(settings => settings.Theme = (ThemeChoice)((RadioButton)sender).Tag);

    private void Swatch_Checked(object sender, RoutedEventArgs e) =>
        ChangeColor(isSurface: sender == SurfaceSwatches, ColorOf((RadioButton)e.OriginalSource));

    /// <summary>Klik pertama memilih seluruh kodenya, supaya langsung bisa diganti dengan mengetik atau menempel.</summary>
    private void ColorBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.IsKeyboardFocused) return;
        box.Focus();
        e.Handled = true;
    }

    private void ColorBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Palette.Parse(((TextBox)sender).Text) is { } color) ChangeColor(isSurface: sender == SurfaceBox, color);
    }

    /// <summary>Kode yang belum lengkap diganti lagi dengan warna yang berlaku.</summary>
    private void ColorBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => Refresh();

    private void ChangeColor(bool isSurface, Color color)
    {
        var code = Palette.Format(color);
        Change(settings =>
        {
            if (isSurface) settings.CustomSurface = code;
            else settings.CustomAccent = code;
        });
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => SongsView.AskFolder(this, _settings);

    private void Radius_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Change(settings => settings.CornerRadius = e.NewValue);

    private void Spot_Checked(object sender, RoutedEventArgs e)
    {
        var position = PositionOf((RadioButton)sender);
        Change(settings => settings.Position = position);
    }

    /// <summary>Posisi widget untuk satu tempat di gambar layar, tetap di layar yang sekarang.</summary>
    private Position PositionOf(RadioButton spot) => _settings.Position with
    {
        CenterRatio = Grid.GetColumn(spot) / 2.0,
        FromBottom = Grid.GetRow(spot) == 1,
        Offset = Placement.Margin
    };

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        Autostart.Set(AutostartSwitch.IsChecked == true);
        Refresh(); // Kalau Windows menolaknya, sakelarnya kembali ke keadaan sebenarnya.
    }

    // ---- Pencarian kota ----

    private async void CityBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search?.Cancel();
        var search = _search = new CancellationTokenSource();
        var name = CityBox.Text.Trim();
        if (name.Length < ShortestSearch)
        {
            HideResults();
            return;
        }

        try
        {
            await Task.Delay(SearchDelayMs, search.Token); // Menunggu pengguna selesai mengetik.
            if (!Results.IsVisible) ShowResults([], "Mencari…");
            var cities = await OpenMeteo.FindCitiesAsync(name, Native.HomeCountry(), search.Token);
            if (search != _search) return;
            ShowResults(cities, cities.Count > 0 ? "" : "Kota tidak ditemukan. Coba nama resminya, misalnya Surakarta untuk Solo.");
        }
        catch (Exception) when (search.IsCancellationRequested)
        {
            // Teksnya sudah berubah lagi.
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            ShowResults([], "Tidak bisa mencari sekarang. Periksa koneksi internet, lalu ketik ulang.");
        }
    }

    private void CityBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!Results.IsVisible || ResultsList.Items.Count == 0) return;
        if (e.Key == Key.Enter) Choose((City)ResultsList.Items[0]);
        else if (e.Key == Key.Down) ResultsList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        else return;
        e.Handled = true;
    }

    private void City_Click(object sender, RoutedEventArgs e) => Choose((City)((Button)sender).DataContext);

    private void Choose(City city)
    {
        CityBox.Clear(); // Sekaligus menutup hasil pencarian.
        CityBox.Focus();
        Change(settings => settings.City = city);
    }

    private void CityBlock_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // NewFocus kosong berarti pengguna hanya pindah ke aplikasi lain; hasilnya dibiarkan.
        if (e.NewFocus is DependencyObject target && !CityBlock.IsAncestorOf(target)) HideResults();
    }

    private void ShowResults(IReadOnlyList<City> cities, string message)
    {
        ResultsList.ItemsSource = cities;
        ResultsMessage.Text = message;
        ResultsMessage.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Results.IsVisible)
        {
            Motion.Appear(cities.Count > 0 ? ResultsList : ResultsMessage, y: 6);
            return;
        }
        Results.Visibility = Visibility.Visible;
        Motion.Appear(Results, y: -8);
    }

    private void HideResults()
    {
        Results.Visibility = Visibility.Collapsed;
        ResultsList.ItemsSource = null;
    }
}
