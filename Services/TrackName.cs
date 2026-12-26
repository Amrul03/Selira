using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Widget.Services;

/// <summary>
/// Merapikan dan membandingkan nama lagu. Nama lagu yang sama ditulis berbeda di tiap pemutar, misalnya
/// "Judul (feat. Kawan) - Remastered 2011" atau "Artis - Judul (Official Video)".
/// </summary>
internal static partial class TrackName
{
    public static string CleanTitle(string title)
    {
        var clean = title.Split(" | ")[0];
        clean = NoteInBrackets().Replace(clean, " ");
        clean = NoteAfterDash().Replace(clean, "");
        clean = Guest().Replace(clean, "");
        clean = Spaces().Replace(clean, " ").Trim(' ', '-', '"', '“', '”');
        return clean.Length > 0 ? clean : title.Trim();
    }

    /// <summary>Artis pertama saja, karena artis tamu tidak selalu dicatat.</summary>
    public static string MainArtist(string artist)
    {
        var name = Channel().Replace(artist, "");
        var main = Separator().Split(name)[0].Trim();
        return main.Length > 0 ? main : name.Trim();
    }

    /// <summary>1 kalau sama persis, 0 kalau tidak ada miripnya. Huruf besar, aksen, dan tanda baca tidak dihitung.</summary>
    public static double Similarity(string first, string second)
    {
        var (a, b) = (Fold(first), Fold(second));
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        if (!Numbers(a).SequenceEqual(Numbers(b))) return 0; // "Bagian 1" dan "Bagian 2" adalah lagu yang berbeda.

        // Dibandingkan per pasangan huruf, supaya bahasa yang tidak memakai spasi juga bisa.
        var (pairs, others) = (Pairs(a), Pairs(b));
        var common = pairs.Sum(pair => Math.Min(pair.Value, others.GetValueOrDefault(pair.Key)));
        var total = pairs.Values.Sum() + others.Values.Sum();
        return total == 0 ? 0 : 2.0 * common / total;
    }

    /// <summary>Benar kalau salah satunya menyebut yang lain, misalnya "Senja Trio" dan "Senja Trio, Rara".</summary>
    public static bool Mentions(string first, string second)
    {
        var (a, b) = ($" {Fold(first)} ", $" {Fold(second)} ");
        return a.Length > 2 && b.Length > 2 && (a.Contains(b) || b.Contains(a));
    }

    private static IEnumerable<string> Numbers(string folded) => folded.Split(' ').Where(word => word.All(char.IsDigit));

    private static Dictionary<(char, char), int> Pairs(string text)
    {
        var pairs = new Dictionary<(char, char), int>();
        for (var i = 1; i < text.Length; i++)
        {
            var pair = (text[i - 1], text[i]);
            pairs[pair] = pairs.GetValueOrDefault(pair) + 1;
        }
        return pairs;
    }

    /// <summary>Huruf kecil tanpa aksen dan tanda baca, dengan satu spasi di antara kata.</summary>
    private static string Fold(string text)
    {
        var folded = new StringBuilder();
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
        {
            if (letter is '\'' or '’' or '.') continue; // "Don't" sama dengan "Dont".
            if (CharUnicodeInfo.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(letter)) folded.Append(char.ToLowerInvariant(letter));
            else if (folded.Length > 0 && folded[^1] != ' ') folded.Append(' ');
        }
        return folded.ToString().TrimEnd().Normalize(NormalizationForm.FormC);
    }

    // Keterangan versi yang tidak mengubah liriknya.
    private const string Notes =
        "official|video|audio|lyrics?|lirik|visuali[sz]er|remaster(?:ed)?|version|versi|live|edit|mix|remix|mono|stereo|acoustic|akustik" +
        "|feat|ft|featuring|with|prod|explicit|clean|hd|hq|4k|m/?v|karaoke|ost|soundtrack|bonus|deluxe|from|dari";

    [GeneratedRegex(@"\s*(?:\([^()]*\b(?:" + Notes + @")\b[^()]*\)|\[[^\[\]]*\b(?:" + Notes + @")\b[^\[\]]*\]|【[^【】]*】)", RegexOptions.IgnoreCase)]
    private static partial Regex NoteInBrackets();

    [GeneratedRegex(@"\s+[-–]\s+(?:[^-–]*\b)?(?:remaster(?:ed)?|live|version|edit|mix|remix|mono|stereo|acoustic|bonus|from|official|lyrics?|audio|video)\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex NoteAfterDash();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Guest();

    [GeneratedRegex(@"\s*(?:-\s*Topic|VEVO)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Channel();

    [GeneratedRegex(@"\s*[,;]\s*|\s+(?:&|x|and|dan|with|feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Separator();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
