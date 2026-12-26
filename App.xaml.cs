using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Widget;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private TrayIcon? _tray;

    // Berjalan sebelum WPF dimuat, karena pemuatan itulah bagian terlama saat widget dibuka.
    static App() => Native.RequestFullSpeed();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\Selira.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("menjalankan widget", args.Exception);
            args.Handled = true;
        };

        // Widget kecil dan jarang berubah, jadi tidak perlu membangunkan kartu grafis.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        WheelScrolling.Register();

        var window = new MainWindow(Settings.Load());
        _tray = new TrayIcon(window.TogglePanel, window.OpenMenu);
        window.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
