using System.Globalization;
using System.Text.RegularExpressions;

namespace Widget.Services;

/// <summary>Satu baris lirik. Teksnya kosong untuk jeda tanpa nyanyian.</summary>
public sealed record LyricLine(TimeSpan Time, string Text);

/// <summary>Lirik satu lagu. Kalau tidak selaras dengan lagunya (IsSynced), waktu setiap barisnya nol.</summary>
public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool IsSynced)
{
    /// <summary>Nomor baris yang sedang dinyanyikan; -1 sebelum baris pertama.</summary>
    public int LineAt(TimeSpan position)
    {
        var line = -1;
        while (line + 1 < Lines.Count && Lines[line + 1].Time <= position) line++;
        return line;
    }
}

/// <summary>Membaca lirik berformat LRC, misalnya "[01:23.45]teks". Teks tanpa waktu juga diterima.</summary>
public static partial class Lrc
{
    private const int MostLines = 800; // Penjaga dari file yang bukan lirik.

    // Jeda yang lebih pendek dari ini tidak ditampilkan, supaya barisnya tidak berkedip.
    private static readonly TimeSpan ShortestBreak = TimeSpan.FromSeconds(4);

    public static Lyrics? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var timed = new List<LyricLine>();
        var plain = new List<string>();
        var offset = TimeSpan.Zero;

        foreach (var source in text.Split('\n').Take(MostLines))
        {
            var line = source.Trim().Trim('\uFEFF');
            if (Header().Match(line) is { Success: true } header)
            {
                if (header.Groups[1].Value.Equals("offset", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(header.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds))
                {
                    offset = TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, -60_000, 60_000));
                }
                continue;
            }

            // Baris yang dinyanyikan beberapa kali bisa punya beberapa waktu.
            var times = new List<TimeSpan>();
            while (LineTime().Match(line) is { Success: true } tag)
            {
                times.Add(ReadTime(tag));
                line = line[tag.Length..];
            }
            line = WordTime().Replace(line, "").Trim();
            plain.Add(line);
            timed.AddRange(times.Select(time => new LyricLine(time, line)));
        }
        if (timed.Count > 0) return Sync(timed, offset);

        // Tanpa waktu: baris kosong di awal dan di akhir dibuang, dan yang berurutan dijadikan satu.
        var lines = plain.Where((line, i) => line.Length > 0 || (i > 0 && plain[i - 1].Length > 0)).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Count == 0 ? null : new Lyrics(lines.Select(line => new LyricLine(TimeSpan.Zero, line)).ToList(), IsSynced: false);
    }

    private static Lyrics? Sync(List<LyricLine> timed, TimeSpan offset)
    {
        // Baris dengan waktu yang sama biasanya terjemahan, jadi ditampilkan bersama. Offset positif memajukan liriknya.
        var lines = timed
            .GroupBy(line => line.Time)
            .OrderBy(group => group.Key)
            .Select(group => new LyricLine(
                Later(group.Key - offset, TimeSpan.Zero),
                string.Join('\n', group.Select(line => line.Text).Where(words => words.Length > 0).Distinct())))
            .ToList();

        var kept = new List<LyricLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Text.Length == 0)
            {
                if (kept.Count == 0 || kept[^1].Text.Length == 0) continue;
                var next = lines.Skip(i).FirstOrDefault(line => line.Text.Length > 0);
                if (next is not null && next.Time - lines[i].Time < ShortestBreak) continue;
            }
            kept.Add(lines[i]);
        }
        return kept.Count == 0 ? null : new Lyrics(kept, IsSynced: true);
    }

    private static TimeSpan ReadTime(Match tag)
    {
        var fraction = tag.Groups[3].Value;
        var seconds = int.Parse(tag.Groups[2].Value, CultureInfo.InvariantCulture)
            + (fraction.Length == 0 ? 0 : int.Parse(fraction, CultureInfo.InvariantCulture) / Math.Pow(10, fraction.Length));
        return TimeSpan.FromMinutes(int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture)) + TimeSpan.FromSeconds(seconds);
    }

    private static TimeSpan Later(TimeSpan first, TimeSpan second) => first > second ? first : second;

    [GeneratedRegex(@"^\[(ar|ti|al|au|by|la|re|ve|id|length|offset|tool|encoding|#)\s*:(.*)\]$", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"^\s*\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LineTime();

    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordTime();
}
