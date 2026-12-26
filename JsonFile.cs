using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Widget;

/// <summary>Membaca dan menyimpan berkas JSON milik widget, tanpa pernah menghilangkan isi yang gagal dibaca.</summary>
internal static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Supaya nama kota dan isi tugas tetap terbaca di berkasnya.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <returns>Kosong kalau berkasnya tidak bisa dibaca.</returns>
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error($"membaca {Path.GetFileName(path)}", e);
            return null;
        }
    }

    /// <summary>Ditulis ke berkas sementara dulu, supaya yang lama tetap utuh kalau penulisannya terputus.</summary>
    public static void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"menyimpan {Path.GetFileName(path)}", e);
        }
    }

    /// <summary>Berkas yang salah ketik disisihkan, bukan ditimpa, supaya isinya masih bisa diambil.</summary>
    public static void SetAside(string path)
    {
        try
        {
            File.Move(path, path + ".rusak", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"menyisihkan {Path.GetFileName(path)}", e);
        }
    }
}
