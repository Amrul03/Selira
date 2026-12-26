using System.IO;
using System.Text;
using Windows.Storage;

namespace Widget.Services;

/// <summary>Lirik yang ikut bersama file lagunya: file .lrc di sebelahnya, atau yang tersimpan di dalam file lagu.</summary>
internal static class LyricsFile
{
    private const long LargestBytes = 512 * 1024;
    private const string LyricsProperty = "System.Music.Lyrics";

    /// <summary>Null kalau tidak ada. Dijalankan di luar thread UI.</summary>
    public static Task<Lyrics?> ReadAsync(string songPath) => Task.Run(async () =>
    {
        try
        {
            var file = new FileInfo(Path.ChangeExtension(songPath, ".lrc"));
            if (file is { Exists: true, Length: <= LargestBytes } && Lrc.Parse(Decode(await File.ReadAllBytesAsync(file.FullName))) is { } beside)
            {
                return beside;
            }
            var song = await StorageFile.GetFileFromPathAsync(songPath);
            var properties = await song.Properties.RetrievePropertiesAsync([LyricsProperty]);
            return Lrc.Parse(properties.TryGetValue(LyricsProperty, out var inside) ? inside as string : null);
        }
        catch (Exception e)
        {
            Log.Error("membaca lirik dari file", e);
            return null;
        }
    });

    /// <summary>UTF-8 atau UTF-16; file lama yang bukan keduanya dianggap Latin-1.</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            using var reader = new StreamReader(new MemoryStream(bytes), strict, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
