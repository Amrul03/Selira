using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Widget.Services;

/// <summary>Keterangan lagu yang dicari liriknya. Durasinya kosong kalau pemutarnya tidak memberi tahu.</summary>
public sealed record Track(string Title, string Artist, string Album, TimeSpan? Duration);

/// <summary>Hasil pencarian. Lirik kosong berarti lagunya tercatat sebagai instrumental.</summary>
public sealed record FoundLyrics(Lyrics? Lyrics);

/// <summary>Lirik dari LRCLIB.net: gratis, tanpa API key, dan diisi bersama oleh penggunanya.</summary>
public static class LrcLib
{
    private const double LeastTitleSimilarity = 0.8;
    private const double LeastArtistSimilarity = 0.6;

    // Selisih durasi yang lebih besar berarti rekamannya berbeda, sehingga waktu liriknya tidak bisa dipakai.
    private static readonly TimeSpan SyncTolerance = TimeSpan.FromSeconds(3);

    // Diminta oleh LRCLIB: permintaan dikirim bergantian, dengan jeda di antaranya.
    private static readonly TimeSpan RequestGap = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static long _nextRequestAt;

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var client = new HttpClient { BaseAddress = new Uri("https://lrclib.net/api/"), Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DesktopWidget/0.6 (personal desktop widget)");
        return client;
    });

    /// <summary>Mencari lirik yang paling cocok; null kalau tidak ada. Dijalankan di luar thread UI.</summary>
    public static Task<FoundLyrics?> FindAsync(Track track, CancellationToken cancel) => Task.Run(async () =>
    {
        FoundLyrics? unsynced = null;
        if (track.Artist.Length > 0 && !LooksLikeVideo(track))
        {
            var exact = await GetAsync<Record>($"get?{Query(("track_name", track.Title), ("artist_name", track.Artist), ("album_name", track.Album), ("duration", Seconds(track)))}", cancel);
            var found = exact is null ? null : Read(exact, track.Duration);
            if (found is null or { Lyrics.IsSynced: false }) unsynced = found;
            else return found;
        }

        foreach (var (title, artist) in Guesses(track))
        {
            var records = await GetAsync<Record[]>($"search?{Query(("track_name", title), ("artist_name", artist))}", cancel);
            var found = Choose(records ?? [], title, artist, track.Duration);
            if (found is null) continue;
            if (found.Lyrics is not { IsSynced: false }) return found;
            unsynced ??= found;
        }
        return unsynced;
    }, cancel);

    /// <summary>Judul video dan nama file biasanya berbentuk "Artis - Judul", dan artisnya diisi nama saluran atau kosong.</summary>
    private static bool LooksLikeVideo(Track track) => track.Album.Length == 0 && track.Title.Contains(" - ");

    /// <summary>Judul dan artis yang dicoba dicari, mulai dari yang paling mungkin.</summary>
    internal static IEnumerable<(string Title, string Artist)> Guesses(Track track)
    {
        if (LooksLikeVideo(track))
        {
            var parts = track.Title.Split(" - ", 2);
            yield return (TrackName.CleanTitle(parts[1]), TrackName.MainArtist(parts[0]));
            yield return (TrackName.CleanTitle(parts[0]), TrackName.MainArtist(TrackName.CleanTitle(parts[1])));
        }
        yield return (TrackName.CleanTitle(track.Title), TrackName.MainArtist(track.Artist));
    }

    /// <summary>Rekaman yang judul dan artisnya cocok, dengan mendahulukan yang selaras dan durasinya paling dekat.</summary>
    internal static FoundLyrics? Choose(IEnumerable<Record> records, string title, string artist, TimeSpan? duration)
    {
        var candidates =
            from record in records
            let titleMatch = TrackName.Similarity(TrackName.CleanTitle(record.TrackName ?? ""), title)
            where titleMatch >= LeastTitleSimilarity
            where artist.Length > 0
                ? TrackName.Mentions(record.ArtistName ?? "", artist) || TrackName.Similarity(record.ArtistName ?? "", artist) >= LeastArtistSimilarity
                : titleMatch >= 1 && IsSameLength(record, duration, orUnknown: false) // Tanpa artis, judul yang sama saja belum cukup.
            let found = Read(record, duration)
            where found is not null
            orderby found.Lyrics switch { { IsSynced: true } => 0, not null => 1, null => 2 }, Math.Round(titleMatch, 1) descending, Difference(record, duration)
            select found;
        return candidates.FirstOrDefault();
    }

    /// <summary>Waktunya hanya dipakai kalau durasi rekamannya sama; kalau tidak, cukup teksnya.</summary>
    private static FoundLyrics? Read(Record record, TimeSpan? duration)
    {
        if (record.Instrumental) return IsSameLength(record, duration, orUnknown: true) ? new FoundLyrics(null) : null;
        var synced = IsSameLength(record, duration, orUnknown: true) ? Lrc.Parse(record.SyncedLyrics) : null;
        var lyrics = synced ?? Lrc.Parse(record.PlainLyrics) ?? WithoutTimes(Lrc.Parse(record.SyncedLyrics));
        return lyrics is null ? null : new FoundLyrics(lyrics);
    }

    private static Lyrics? WithoutTimes(Lyrics? lyrics) => lyrics is null
        ? null
        : new Lyrics(lyrics.Lines.Select(line => line with { Time = TimeSpan.Zero }).ToList(), IsSynced: false);

    private static bool IsSameLength(Record record, TimeSpan? duration, bool orUnknown) =>
        duration is null ? orUnknown : Difference(record, duration) <= SyncTolerance.TotalSeconds;

    private static double Difference(Record record, TimeSpan? duration) =>
        duration is { } known ? Math.Abs((record.Duration ?? 0) - known.TotalSeconds) : 0;

    private static string Seconds(Track track) =>
        track.Duration is { TotalSeconds: >= 1 and <= 3600 } duration ? Math.Round(duration.TotalSeconds).ToString("0") : "";

    private static string Query(params (string Name, string Value)[] parameters) =>
        string.Join('&', parameters.Where(one => one.Value.Length > 0).Select(one => $"{one.Name}={Uri.EscapeDataString(one.Value)}"));

    private static async Task<T?> GetAsync<T>(string path, CancellationToken cancel) where T : class
    {
        await Turn.WaitAsync(cancel);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                var wait = TimeSpan.FromMilliseconds(Math.Max(0, _nextRequestAt - Environment.TickCount64));
                if (wait > LongestWait) throw new HttpRequestException("LRCLIB meminta menunggu lebih lama.");
                await Task.Delay(wait, cancel);

                using var response = await Http.Value.GetAsync(path, cancel);
                WaitFor(RequestGap);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                {
                    // Ditambah waktu acak, supaya semua aplikasi yang ditolak tidak kembali bersamaan.
                    var retry = response.Headers.RetryAfter;
                    WaitFor((retry?.Delta ?? retry?.Date - DateTimeOffset.Now ?? TimeSpan.FromSeconds(5)) + TimeSpan.FromSeconds(Random.Shared.NextDouble()));
                    if (attempt < 3) continue;
                }
                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(cancel);
                return await JsonSerializer.DeserializeAsync<T>(body, Json, cancel);
            }
        }
        finally
        {
            Turn.Release();
        }
    }

    private static void WaitFor(TimeSpan time) => _nextRequestAt = Environment.TickCount64 + (long)time.TotalMilliseconds;

    internal sealed record Record(
        string? TrackName, string? ArtistName, double? Duration, bool Instrumental, string? PlainLyrics, string? SyncedLyrics);
}
