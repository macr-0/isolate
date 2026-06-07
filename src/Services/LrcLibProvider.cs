using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Isolate.Models;

namespace Isolate.Services;

public sealed class LrcLibProvider : IDisposable
{
    private readonly HttpClient _http;
    private DateTime _lastRequest = DateTime.MinValue;
    private const double DurationThresholdSec = 4.0;

    public LrcLibProvider()
    {
        _http = new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Isolate/1.0");
        _http.DefaultRequestHeaders.Add("Accept-Language", "en-US");
    }

    public async Task<(string? plain, List<SyncedLyricLine>? synced)> FetchLyricsAsync(
        string title, string artist, string? album = null, TimeSpan? duration = null, CancellationToken ct = default)
    {
        double targetSec = duration?.TotalSeconds ?? 0;

        var best = await SearchInternalAsync(title, artist, album, targetSec, false, ct).ConfigureAwait(false);
        best ??= await SearchInternalAsync(title, artist, null, targetSec, true, ct).ConfigureAwait(false);

        if (best is null) return (null, null);

        var (plain, syncedRaw, lrclibDuration) = best.Value;

        List<SyncedLyricLine>? synced = null;
        if (!string.IsNullOrWhiteSpace(syncedRaw))
        {
            synced = LyricsService.ParseLrc(syncedRaw);

            if (synced is { Count: > 0 } && targetSec > 0 && lrclibDuration > 0)
            {
                double diff = Math.Abs(targetSec - lrclibDuration);
                if (diff > 0.5)
                {
                    double scale = targetSec / lrclibDuration;
                    foreach (var line in synced)
                    {
                        line.Timestamp = TimeSpan.FromSeconds(line.Timestamp.TotalSeconds * scale);
                        if (line.WordTimings is { Count: > 0 })
                        {
                            foreach (var w in line.WordTimings)
                                w.Timestamp = TimeSpan.FromSeconds(w.Timestamp.TotalSeconds * scale);
                        }
                    }
                }
            }
        }

        if (plain is null && synced is null) return (null, null);
        return (plain, synced);
    }

    private async Task<(string? plain, string? synced, double duration)?> SearchInternalAsync(
        string title, string artist, string? album, double targetSec, bool skipAlbum, CancellationToken ct)
    {
        string searchUrl = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist ?? "")}";

        if (!skipAlbum && !string.IsNullOrWhiteSpace(album))
            searchUrl += $"&album_name={Uri.EscapeDataString(album)}";

        await ThrottleAsync(ct).ConfigureAwait(false);

        using var resp = await _http.GetAsync(searchUrl, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = await JsonDocument.ParseAsync(
            await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
            default, ct).ConfigureAwait(false);

        var results = doc.RootElement;
        if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
            return null;

        var candidates = new List<(double diff, JsonElement el)>();
        for (int i = 0; i < results.GetArrayLength(); i++)
        {
            var r = results[i];
            double dur = r.TryGetProperty("duration", out var d) ? d.GetDouble() : 0;
            double diff = targetSec > 0 ? Math.Abs(dur - targetSec) : 0;
            candidates.Add((diff, r));
        }

        JsonElement best;
        if (targetSec > 0)
        {
            var within = candidates.Where(c => c.diff <= DurationThresholdSec).ToList();
            best = (within.Count > 0 ? within : candidates).OrderBy(c => c.diff).First().el;
        }
        else
        {
            best = candidates[0].el;
        }

        if (best.TryGetProperty("instrumental", out var inst) && inst.GetBoolean())
            return null;

        string? plain = best.TryGetProperty("plainLyrics", out var plainEl) && plainEl.ValueKind == JsonValueKind.String
            ? plainEl.GetString() : null;

        string? syncedRaw = best.TryGetProperty("syncedLyrics", out var syncedEl) && syncedEl.ValueKind == JsonValueKind.String
            ? syncedEl.GetString() : null;

        double bestDuration = best.TryGetProperty("duration", out var durEl) ? durEl.GetDouble() : 0;

        if (plain is null && syncedRaw is null) return null;
        return (plain, syncedRaw, bestDuration);
    }

    private async Task ThrottleAsync(CancellationToken ct)
    {
        var delay = _lastRequest.AddMilliseconds(1100) - DateTime.UtcNow;
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, ct).ConfigureAwait(false);
        _lastRequest = DateTime.UtcNow;
    }

    public void Dispose() => _http.Dispose();
}
