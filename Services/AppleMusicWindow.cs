using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Widget.Services;

/// <summary>
/// Garis lagu di jendela Apple Music. Aplikasinya mengabaikan permintaan pindah posisi dari kontrol media Windows, jadi garis
/// itulah yang digeser, lewat jalur yang juga dipakai pembaca layar (UI Automation). Jendelanya tidak perlu berada di depan.
/// </summary>
internal static class AppleMusicWindow
{
    private const string ProcessName = "AppleMusic";
    private const double ShortestInSeconds = 10; // Garis yang lebih pendek dari ini tidak dihitung dalam detik.
    private const uint LongestReplyMs = 3_000;

    private static readonly object OneAtATime = new();
    private static IAutomation? _automation;
    private static object? _isSongLine;
    private static IRangeValue? _line; // Disimpan, karena mencarinya jauh lebih lama daripada menggesernya.

    /// <summary>Hasilnya salah kalau garisnya tidak ditemukan, misalnya karena jendelanya ditutup.</summary>
    public static Task<bool> SeekAsync(TimeSpan position, TimeSpan duration) => Task.Run(() =>
    {
        lock (OneAtATime)
        {
            if (Move(position, duration)) return true;
            _line = FindLine();
            return Move(position, duration);
        }
    });

    private static bool Move(TimeSpan position, TimeSpan duration)
    {
        if (_line is null) return false;
        try
        {
            var longest = _line.GetMaximum();
            if (longest <= 0 || _line.IsReadOnly()) return false;
            _line.SetValue(Math.Clamp(longest >= ShortestInSeconds ? position.TotalSeconds : position / duration * longest, 0, longest));
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException)
        {
            return false; // Apple Music sering menyusun ulang isi jendelanya, jadi garis yang disimpan bisa sudah tidak ada.
        }
    }

    private static IRangeValue? FindLine()
    {
        try
        {
            if (_automation is null) Prepare();
            foreach (var process in Process.GetProcessesByName(ProcessName))
            {
                using (process)
                {
                    foreach (var window in Native.WindowsOf(process.Id))
                    {
                        var line = _automation!.ElementFromHandle(window)?.FindFirst(TreeScopeDescendants, _isSongLine!);
                        if (line?.GetCurrentPattern(RangeValuePatternId) is IRangeValue range) return range;
                    }
                }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException)
        {
            Log.Error("mencari garis lagu Apple Music", e);
        }
        return null;
    }

    private static void Prepare()
    {
        var automation = (IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(AutomationClass, throwOnError: true)!)!;
        automation.SetAutoSetFocus(false); // Bawaannya membawa jendela Apple Music ke depan setiap kali garisnya digeser.
        automation.SetConnectionTimeout(LongestReplyMs);
        automation.SetTransactionTimeout(LongestReplyMs);
        // Yang pertama ada di jendela utama, yang kedua di pemutar mininya.
        _isSongLine = automation.CreateOrCondition(
            automation.CreatePropertyCondition(AutomationIdPropertyId, "LCDScrubber"),
            automation.CreatePropertyCondition(AutomationIdPropertyId, "Scrubber"));
        _automation = automation;
    }

    // ---- UI Automation. Hanya fungsi yang dipakai yang ditulis; _VtblGap melewati sekian fungsi di antaranya. ----

    private const int TreeScopeDescendants = 4;
    private const int RangeValuePatternId = 10003;
    private const int AutomationIdPropertyId = 30011;

    private static readonly Guid AutomationClass = new("E22AD333-B25F-460C-83D0-0581107395C9");

    [ComImport, Guid("34723AFF-0C9D-49D0-9896-7AB52DF8CD8A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void _VtblGap1_3();
        IElement? ElementFromHandle(IntPtr window);
        void _VtblGap2_16();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
        void _VtblGap3_4();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object CreateOrCondition([MarshalAs(UnmanagedType.IUnknown)] object first, [MarshalAs(UnmanagedType.IUnknown)] object second);
        void _VtblGap4_30();
        void SetAutoSetFocus([MarshalAs(UnmanagedType.Bool)] bool value);
        void _VtblGap5_1();
        void SetConnectionTimeout(uint milliseconds);
        void _VtblGap6_1();
        void SetTransactionTimeout(uint milliseconds);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void _VtblGap1_2();
        IElement? FindFirst(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition);
        void _VtblGap2_10();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? GetCurrentPattern(int pattern);
    }

    [ComImport, Guid("59213F4F-7346-49E5-B120-80555987A148"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IRangeValue
    {
        void SetValue(double value);
        double GetValue();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool IsReadOnly();
        double GetMaximum();
    }
}
