using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Isolate.Services;

public sealed class MusicBrainzResult
{
    [JsonPropertyName("id")]     public string Id { get; set; } = string.Empty;
    [JsonPropertyName("title")]  public string Title { get; set; } = string.Empty;
    [JsonPropertyName("artist-credit")]
    public MusicBrainzArtistCredit[]? ArtistCredit { get; set; }
    [JsonPropertyName("releases")]
    public MusicBrainzRelease[]? Releases { get; set; }
}

public sealed class MusicBrainzArtistCredit
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
}

public sealed class MusicBrainzRelease
{
    [JsonPropertyName("id")]         public string Id { get; set; } = string.Empty;
    [JsonPropertyName("title")]      public string Title { get; set; } = string.Empty;
    [JsonPropertyName("date")]       public string? Date { get; set; }
    [JsonPropertyName("status")]     public string? Status { get; set; }
    [JsonPropertyName("artist-credit")]
    public MusicBrainzArtistCredit[]? ArtistCredit { get; set; }
}

public sealed class MusicBrainzSearchResponse
{
    [JsonPropertyName("recordings")]
    public MusicBrainzResult[]? Recordings { get; set; }
}

public sealed class MusicBrainzCoverArtResponse
{
    [JsonPropertyName("images")]
    public MusicBrainzCoverArtImage[]? Images { get; set; }
}

public sealed class MusicBrainzCoverArtImage
{
    [JsonPropertyName("image")] public string Image { get; set; } = string.Empty;
    [JsonPropertyName("front")] public bool Front { get; set; }
}

public sealed class EnrichedMetadata
{
    public string Title         { get; set; } = string.Empty;
    public string Artist        { get; set; } = string.Empty;
    public string Album         { get; set; } = string.Empty;
    public string AlbumArtist   { get; set; } = string.Empty;
    public int?   Year          { get; set; }
    public string Genre         { get; set; } = string.Empty;
    public string MusicBrainzId { get; set; } = string.Empty;
    public byte[]? AlbumArtBytes { get; set; }
}

public sealed class MusicBrainzService : IDisposable
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _rateLimit = new(1, 1);
    private DateTime _lastRequest = DateTime.MinValue;

    private const string UserAgent = "Isolate/1.0 ( https://github.com/macr-0/isolate )";
    private const int RateLimitMs = 1200;

    private static readonly string[] TitleSuffixes =
    [
        "(slowed and reverb)", "(slowed + reverb)", "(slowed)", "(reverb)",
        "(sped up)", "(nightcore)", "(remix)", "(official audio)",
        "(official video)", "(official music video)", "(audio)", "(video)",
        "(lyrics)", "(lyric video)", "(feat.", "(ft.",
        "[slowed and reverb]", "[slowed]", "[reverb]", "[sped up]",
    ];

    public MusicBrainzService()
    {
        _http = new HttpClient();
        _http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
    }

    public async Task<EnrichedMetadata?> EnrichAsync(string title, string artist, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist))
            return null;

        Log($"EnrichAsync: title='{title}' artist='{artist}'");

        // Try with both title and artist.
        var recording = await SearchRecordingAsync(title, artist, ct);
        Log($"  Attempt 1 (title+artist): {(recording is not null ? $"found '{recording.Title}' artist='{recording.ArtistCredit?[0]?.Name}'" : "null")}");

        // If that fails, try with cleaned title only (stripping YouTube suffixes).
        if (recording is null)
        {
            var clean = CleanTitle(title);
            if (clean != title || !string.IsNullOrWhiteSpace(artist))
            {
                recording = await SearchRecordingAsync(clean, string.Empty, ct);
                Log($"  Attempt 2 (cleaned title '{clean}'): {(recording is not null ? $"found '{recording.Title}'" : "null")}");
            }
        }

        // Still nothing? Try the first few significant words.
        if (recording is null)
        {
            var shortTitle = ShortenTitle(CleanTitle(title));
            if (shortTitle != title && !string.IsNullOrWhiteSpace(shortTitle))
            {
                recording = await SearchRecordingAsync(shortTitle, string.Empty, ct);
                Log($"  Attempt 3 (short title '{shortTitle}'): {(recording is not null ? $"found '{recording.Title}'" : "null")}");
            }
        }

        if (recording is null) return null;

        var result = new EnrichedMetadata
        {
            Title         = recording.Title,
            MusicBrainzId = recording.Id,
        };

        if (recording.ArtistCredit is { Length: > 0 })
            result.Artist = recording.ArtistCredit[0].Name;

        if (recording.Releases is { Length: > 0 })
        {
            var release = recording.Releases[0];

            result.Album = release.Title;

            if (release.ArtistCredit is { Length: > 0 })
                result.AlbumArtist = release.ArtistCredit[0].Name;

            if (!string.IsNullOrWhiteSpace(release.Date) && release.Date.Length >= 4
                && int.TryParse(release.Date[..4], out var year))
            {
                result.Year = year;
            }

            var cover = await FetchCoverArtAsync(release.Id, ct);
            if (cover is not null)
                result.AlbumArtBytes = cover;
        }

        return result;
    }

    private async Task<MusicBrainzResult?> SearchRecordingAsync(string title, string artist, CancellationToken ct)
    {
        await ThrottleAsync(ct);

        var query = $"recording:\"{EscapeQuery(title)}\"";
        if (!string.IsNullOrWhiteSpace(artist))
            query += $" AND artist:\"{EscapeQuery(artist)}\"";

        var url = $"https://musicbrainz.org/ws/2/recording/?query={Uri.EscapeDataString(query)}&fmt=json&limit=5";

        try
        {
            var response = await _http.GetFromJsonAsync<MusicBrainzSearchResponse>(url, ct);
            return response?.Recordings?.Length > 0 ? response.Recordings[0] : null;
        }
        catch (Exception ex)
        {
            Log($"SearchRecordingAsync exception: {ex.Message}");
            return null;
        }
    }

    public async Task<byte[]?> FetchCoverArtAsync(string releaseId, CancellationToken ct = default)
    {
        await ThrottleAsync(ct);

        try
        {
            var url = $"https://coverartarchive.org/release/{releaseId}/front-250";
            var response = await _http.GetAsync(url, ct);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch
        {
            // Cover art is best-effort.
        }

        return null;
    }

    private async Task ThrottleAsync(CancellationToken ct)
    {
        await _rateLimit.WaitAsync(ct);
        try
        {
            var elapsed = (DateTime.UtcNow - _lastRequest).TotalMilliseconds;
            if (elapsed < RateLimitMs)
                await Task.Delay(RateLimitMs - (int)elapsed, ct);
            _lastRequest = DateTime.UtcNow;
        }
        finally
        {
            _rateLimit.Release();
        }
    }

    private static string EscapeQuery(string value)
    {
        return value.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"");
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Isolate", "isolate.log");
            File.AppendAllText(path, $"[MB {DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch { }
    }

    /// <summary>
    /// Strips common YouTube-derived suffixes (slowed, reverb, remix, etc.)
    /// so MusicBrainz can find the original track.
    /// </summary>
    private static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;

        var result = title.Trim();
        foreach (var suffix in TitleSuffixes)
        {
            int idx = result.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                result = result[..idx].TrimEnd().TrimEnd('-', '–', '—', '|').TrimEnd();
                break;
            }
        }
        return result;
    }

    /// <summary>
    /// Truncates to the first 4 significant words for a broader search.
    /// </summary>
    private static string ShortenTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;

        // Take up to 4 words, skipping very short tokens.
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int count = 0;
        int end = 0;
        for (int i = 0; i < words.Length && count < 4; i++)
        {
            if (words[i].Length > 1)
                count++;
            end += words[i].Length + 1;
        }
        return end > 0 ? title[..Math.Min(end - 1, title.Length)] : title;
    }

    public void Dispose()
    {
        _http.Dispose();
        _rateLimit.Dispose();
    }
}
