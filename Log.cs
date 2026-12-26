using System.IO;

namespace Widget;

/// <summary>Catatan kesalahan di %APPDATA%\Selira\selira.log.</summary>
internal static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();

    public static void Error(string action, Exception exception)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                var file = new FileInfo(Path.Combine(Settings.Folder, "selira.log"));
                if (file.Exists && file.Length > MaxBytes) file.Delete();
                File.AppendAllText(file.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Gagal {action}: {exception}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Gagal mencatat tidak boleh menghentikan widget.
            }
        }
    }
}
