using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Widget;

/// <summary>Membuka widget otomatis saat pengguna masuk ke Windows, lewat daftar Run milik pengguna.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string EntryName = "Widget";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (!string.Equals(run?.GetValue(EntryName) as string, Command, StringComparison.OrdinalIgnoreCase)) return false;

            // Pengguna juga bisa mematikannya di Setelan Windows atau Task Manager; tandanya byte pertama ganjil.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(EntryName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) run.SetValue(EntryName, Command);
            else run.DeleteValue(EntryName, throwOnMissingValue: false);

            // Tanpa ini, menyalakannya di sini tidak berpengaruh kalau sebelumnya dimatikan lewat Windows.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(EntryName, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Error("mengatur jalan otomatis", e);
        }
    }
}
