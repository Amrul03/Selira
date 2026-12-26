using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Windows.System.Power;
using Windows.UI.ViewManagement;

namespace Widget;

/// <summary>
/// Mengambil gambar yang ada di belakang widget untuk tema Kaca. Memakai kaca pembesar bawaan Windows, karena hanya itu yang
/// bisa melewatkan satu jendela dan tetap memberikan pikselnya. Gambarnya hanya ada di memori, dan ditimpa oleh yang
/// berikutnya.
/// </summary>
/// <remarks>Bekerja di threadnya sendiri, karena setiap pengambilan harus menunggu giliran Windows menggambar layar.</remarks>
internal sealed class GlassCamera : IDisposable
{
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 2;
    private const int MW_FILTERMODE_EXCLUDE = 0;
    private const int MostFailures = 5;

    /// <summary>Yang diambil boleh keluar sejauh ini dari jendelanya, dalam piksel.</summary>
    public const int Room = 64;

    private static readonly TimeSpan Follow = TimeSpan.FromMilliseconds(30);  // Selama yang di belakangnya bergerak.
    private static readonly TimeSpan Watch = TimeSpan.FromMilliseconds(120);  // Setelah berhenti.
    private static readonly TimeSpan Doze = TimeSpan.FromMilliseconds(250);   // Setelah lama tidak ada yang berubah.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan DozeTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);         // Setelah Windows beberapa kali menolak.

    private static readonly UISettings WindowsLook = new();

    private readonly IntPtr _widget;
    private readonly Action<Backdrop?> _show;
    private readonly Dispatcher _screen = Dispatcher.CurrentDispatcher;
    private readonly TaskCompletionSource<Dispatcher> _worker = new();
    private readonly ConcurrentBag<Backdrop> _spares = [new(), new(), new()];
    private volatile Shot? _wanted;
    private int _isCalled;
    private Backdrop? _ready;
    private Backdrop? _shown;

    // Hanya disentuh oleh threadnya sendiri.
    private readonly ImageScaling _callback;
    private DispatcherTimer _timer = null!;
    private IntPtr _host;
    private IntPtr _lens;
    private Int32Rect _view; // Bagian layar yang terlihat lewat lensanya.
    private int[] _pixels = [];
    private int[] _before = [];
    private Int32Rect _area;
    private bool _isTaken;
    private Shot? _last;
    private int _failures;
    private long _changedAt;

    /// <param name="Window">Letak jendela widgetnya, dalam piksel layar.</param>
    /// <param name="Area">Yang diambil.</param>
    /// <param name="Body">Bagian yang tertutup badan widgetnya.</param>
    private sealed record Shot(Int32Rect Window, Int32Rect Area, Int32Rect Body, GlassTone Tone);

    /// <param name="widget">Jendela yang tidak ikut diambil.</param>
    /// <param name="show">Menerima gambar yang baru, atau kosong kalau Windows menolak memberikannya.</param>
    public GlassCamera(IntPtr widget, Action<Backdrop?> show)
    {
        (_widget, _show, _callback) = (widget, show, Take);
        var thread = new Thread(Work) { IsBackground = true, Name = "Kaca" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Efek transparan bisa dimatikan di Pengaturan Windows, dan ikut mati selama penghemat daya menyala.</summary>
    public static bool IsAvailable => WindowsLook.AdvancedEffectsEnabled && PowerManager.EnergySaverStatus != EnergySaverStatus.On;

    /// <summary>Mulai atau tetap mengikuti bagian layar itu.</summary>
    public void Aim(Int32Rect window, Int32Rect area, Int32Rect body, bool isLight)
    {
        var before = _wanted;
        var isSame = before is not null && before.Area == area && before.Tone.IsLight == isLight;
        if (isSame && before!.Window == window && before.Body == body) return;
        _wanted = new Shot(window, area, body, isSame ? before!.Tone : new GlassTone(isLight));
        if (!isSame) Call(); // Kalau hanya badannya yang bergeser, cukup menunggu giliran berikutnya.
    }

    /// <summary>Berhenti mengambil gambar, misalnya selama widgetnya mengecil.</summary>
    public void Rest()
    {
        if (_wanted is null) return;
        _wanted = null;
        Call();
    }

    public void Dispose()
    {
        _wanted = null;
        _worker.Task.ContinueWith(worker => worker.Result.BeginInvokeShutdown(DispatcherPriority.Normal), TaskScheduler.Default);
    }

    private void Call()
    {
        if (Interlocked.Exchange(ref _isCalled, 1) == 1) return; // Sudah dipanggil, dan nanti membaca yang terbaru.
        _worker.Task.ContinueWith(worker => worker.Result.BeginInvoke(Look), TaskScheduler.Default);
    }

    // ---- Di threadnya sendiri ----

    private void Work()
    {
        var worker = Dispatcher.CurrentDispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, worker) { Interval = Follow };
        _timer.Tick += (_, _) => Look();
        try
        {
            Prepare();
        }
        catch (Exception e)
        {
            Log.Error("menyiapkan tema Kaca", e);
        }
        _worker.SetResult(worker);
        Dispatcher.Run();
        if (_host != IntPtr.Zero) DestroyWindow(_host); // Lensanya ikut terhapus.
        MagUninitialize();
    }

    private void Prepare()
    {
        // Jendelanya tidak pernah diperlihatkan. Lensanya hanya mau bekerja di dalam jendela yang berlapis.
        if (!MagInitialize()) throw new Win32Exception();
        _host = CreateWindowEx(WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, "Static", "", WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_host == IntPtr.Zero) throw new Win32Exception();
        SetLayeredWindowAttributes(_host, 0, 255, LWA_ALPHA);
    }

    private void Look()
    {
        _isCalled = 0;
        if (_wanted is not { } wanted)
        {
            _timer.Stop();
            _last = null; // Setelah istirahat, gambar pertamanya selalu dikirim.
            return;
        }

        var hasMoved = _last?.Area != wanted.Area;
        (_pixels, _before) = (_before, _pixels);
        if (!Point(wanted) || !Capture(wanted.Area))
        {
            if (++_failures == MostFailures) _screen.BeginInvoke(DispatcherPriority.Render, () => Show(null));
            Continue(_failures < MostFailures ? Watch : Retry);
            return;
        }

        _failures = 0;
        var count = wanted.Area.Width * wanted.Area.Height;
        var isSame = !hasMoved && _pixels.AsSpan(0, count).SequenceEqual(_before.AsSpan(0, count));
        if (!isSame) _changedAt = Environment.TickCount64;
        if (!isSame || _last != wanted)
        {
            _last = wanted;
            Deliver(wanted, count);
        }
        var still = TimeSpan.FromMilliseconds(Environment.TickCount64 - _changedAt);
        Continue(still < SettleTime ? Follow : still < DozeTime ? Watch : Doze);
    }

    private void Continue(TimeSpan interval)
    {
        if (_timer.Interval != interval) _timer.Interval = interval;
        if (!_timer.IsEnabled) _timer.Start();
    }

    /// <summary>Mengarahkan lensanya, kalau yang diambil tidak ada lagi di dalamnya.</summary>
    private bool Point(Shot shot)
    {
        var (window, area) = (shot.Window, shot.Area);
        var view = new Int32Rect(window.X - Room, window.Y - Room, window.Width + 2 * Room, window.Height + 2 * Room);
        if ((_view.Width, _view.Height) != (view.Width, view.Height))
        {
            // Dibuat ulang, bukan diganti ukurannya: setelah diganti, Windows kadang memberikan gambar hitam beberapa saat.
            if (!CreateLens(view.Width, view.Height)) return false;
        }
        else if (_view.X <= area.X && _view.Y <= area.Y && _view.X + _view.Width >= area.X + area.Width && _view.Y + _view.Height >= area.Y + area.Height)
        {
            return true;
        }

        _view = view;
        _area = default;
        MagSetWindowSource(_lens, ToRect(view));
        DwmFlush(); // Sebelum layarnya digambar sekali lagi, isi lensanya kadang masih dari tempat yang lama.
        return true;
    }

    private bool CreateLens(int width, int height)
    {
        if (_host == IntPtr.Zero) return false;
        if (_lens != IntPtr.Zero) DestroyWindow(_lens);
        _view = default;
        Native.SetWindowPos(_host, IntPtr.Zero, 0, 0, width, height, Native.SWP_NOMOVE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        _lens = CreateWindowEx(0, "Magnifier", "", WS_CHILD | WS_VISIBLE, 0, 0, width, height, _host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return _lens != IntPtr.Zero && MagSetWindowFilterList(_lens, MW_FILTERMODE_EXCLUDE, 1, [_widget])
            && MagSetImageScalingCallback(_lens, _callback);
    }

    private bool Capture(Int32Rect area)
    {
        if (_pixels.Length < area.Width * area.Height) _pixels = new int[area.Width * area.Height];
        _area = area;
        _isTaken = false;
        return MagSetWindowSource(_lens, ToRect(_view)) && _isTaken; // Memanggil Take sebelum kembali.
    }

    private bool Take(IntPtr window, IntPtr source, ImageHeader header, IntPtr target, ImageHeader targetHeader,
        Native.RECT unclipped, Native.RECT clipped, IntPtr dirty)
    {
        if (_area.IsEmpty || (header.Width, header.Height) != (_view.Width, _view.Height)) return true;
        var stride = (int)header.Stride;
        var first = source + (int)header.Offset + (_area.Y - _view.Y) * stride + (_area.X - _view.X) * sizeof(int);
        for (var y = 0; y < _area.Height; y++) Marshal.Copy(first + y * stride, _pixels, y * _area.Width, _area.Width);
        _isTaken = true;
        return true;
    }

    private static Native.RECT ToRect(Int32Rect rect) =>
        new() { Left = rect.X, Top = rect.Y, Right = rect.X + rect.Width, Bottom = rect.Y + rect.Height };

    private void Deliver(Shot shot, int count)
    {
        if (!_spares.TryTake(out var backdrop)) return;
        backdrop.Fill(MemoryMarshal.Cast<int, uint>(_pixels.AsSpan(0, count)), shot.Area, shot.Body, shot.Tone);
        if (Interlocked.Exchange(ref _ready, backdrop) is { } missed)
        {
            _spares.Add(missed); // Yang tadi belum sempat dipasang, dan panggilannya masih menunggu.
            return;
        }
        _screen.BeginInvoke(DispatcherPriority.Render, () =>
        {
            if (Interlocked.Exchange(ref _ready, null) is { } next) Show(next);
        });
    }

    // ---- Di thread jendelanya ----

    private void Show(Backdrop? next)
    {
        if (_wanted is null)
        {
            if (next is not null) _spares.Add(next);
            return;
        }
        var previous = _shown;
        _shown = next;
        _show(next);
        if (previous is not null) _spares.Add(previous);
    }

    // ---- Fungsi Windows ----

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageHeader
    {
        public uint Width, Height;
        public Guid Format;
        public uint Stride, Offset;
        public UIntPtr Size;
    }

    private delegate bool ImageScaling(IntPtr window, IntPtr source, ImageHeader header, IntPtr target, ImageHeader targetHeader,
        Native.RECT unclipped, Native.RECT clipped, IntPtr dirty);

    [DllImport("Magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagInitialize();

    [DllImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagUninitialize();

    [DllImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagSetWindowSource(IntPtr lens, Native.RECT source);

    [DllImport("Magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagSetWindowFilterList(IntPtr lens, int mode, int count, IntPtr[] windows);

    [DllImport("Magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagSetImageScalingCallback(IntPtr lens, ImageScaling callback);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateWindowExW")]
    private static extern IntPtr CreateWindowEx(int extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);
}
