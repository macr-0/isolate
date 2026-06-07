using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Isolate.Models;

namespace Isolate.Services;

public sealed class NeteaseLyricsProvider : IDisposable
{
    private readonly HttpClient _http;
    private DateTime _lastSearchRequest = DateTime.MinValue;

    // Netease klyric format: [startMs,endMs]wordText[startMs2,endMs2]wordText2
    private static readonly Regex KlyricWordRx = new(@"\[(\d+),(\d+)\](.*?)(?=\[\d+,\d+\]|$)", RegexOptions.Compiled);

    public NeteaseLyricsProvider()
    {
        _http = new HttpClient();
        _http.DefaultRequestHeaders.Referrer = new Uri("https://music.163.com");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        _http.DefaultRequestHeaders.Add("Cookie", "appver=2.0.2;");
    }

    public async Task<(string? plainLyrics, List<SyncedLyricLine>? syncedLyrics)> FetchLyricsAsync(
        string title, string artist, TimeSpan? duration = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title)) return (null, null);

        // Throttle to ~1 req/s
        var delay = _lastSearchRequest.AddMilliseconds(1100) - DateTime.UtcNow;
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, ct).ConfigureAwait(false);
        _lastSearchRequest = DateTime.UtcNow;

        try
        {
            // Step 1: Search for the song
            string query = Uri.EscapeDataString($"{title} {artist}");
            string searchUrl = $"http://music.163.com/api/search/get?s={query}&type=1&limit=5&offset=0";

            using var searchResp = await _http.GetAsync(searchUrl, ct).ConfigureAwait(false);
            if (!searchResp.IsSuccessStatusCode) return (null, null);

            using var searchDoc = await JsonDocument.ParseAsync(
                await searchResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
                default, ct).ConfigureAwait(false);

            var searchRoot = searchDoc.RootElement;
            if (!searchRoot.TryGetProperty("result", out var resultEl) ||
                !resultEl.TryGetProperty("songs", out var songsEl) ||
                songsEl.ValueKind != JsonValueKind.Array ||
                songsEl.GetArrayLength() == 0)
                return (null, null);

            // Pick best match by comparing duration
            double targetSec = duration?.TotalSeconds ?? 0;
            long bestId = 0;
            double bestDiff = double.MaxValue;

            for (int i = 0; i < songsEl.GetArrayLength(); i++)
            {
                var song = songsEl[i];
                if (!song.TryGetProperty("id", out var idEl)) continue;

                long id = idEl.GetInt64();
                double dur = song.TryGetProperty("duration", out var d) ? d.GetDouble() / 1000.0 : 0;
                double diff = targetSec > 0 ? Math.Abs(dur - targetSec) : 0;

                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestId = id;
                }
            }

            if (bestId == 0) return (null, null);

            // Throttle again before lyrics request
            delay = _lastSearchRequest.AddMilliseconds(1100) - DateTime.UtcNow;
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ct).ConfigureAwait(false);
            _lastSearchRequest = DateTime.UtcNow;

            // Step 2: Fetch lyrics by song ID
            string lyricUrl = $"http://music.163.com/api/song/lyric?id={bestId}&lv=-1&kv=-1&tv=-1&os=pc";

            using var lyricResp = await _http.GetAsync(lyricUrl, ct).ConfigureAwait(false);
            if (!lyricResp.IsSuccessStatusCode) return (null, null);

            using var lyricDoc = await JsonDocument.ParseAsync(
                await lyricResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
                default, ct).ConfigureAwait(false);

            var root = lyricDoc.RootElement;
            if (!root.TryGetProperty("code", out var codeEl) || codeEl.GetInt32() != 200)
                return (null, null);

            // Parse standard LRC
            string? lrcText = null;
            if (root.TryGetProperty("lrc", out var lrcEl) &&
                lrcEl.TryGetProperty("lyric", out var lrcLyricEl) &&
                lrcLyricEl.ValueKind == JsonValueKind.String)
            {
                lrcText = lrcLyricEl.GetString();
            }

            // Parse karaoke/word-level LRC (klyric)
            string? klyricText = null;
            if (root.TryGetProperty("klyric", out var klyricEl) &&
                klyricEl.TryGetProperty("lyric", out var klyricLyricEl) &&
                klyricLyricEl.ValueKind == JsonValueKind.String)
            {
                klyricText = klyricLyricEl.GetString();
            }

            // Parse synced lyrics from klyric (word-level) or lrc (line-level)
            List<SyncedLyricLine>? synced = null;

            if (!string.IsNullOrWhiteSpace(klyricText))
            {
                synced = ParseKlyric(klyricText);
            }

            // Fall back to standard LRC if no klyric
            if ((synced is null || synced.Count == 0) && !string.IsNullOrWhiteSpace(lrcText))
            {
                synced = LyricsService.ParseLrc(lrcText);

                // Apply timestamp scaling if duration differs
                if (synced is { Count: > 0 } && targetSec > 0)
                {
                    double lastTs = synced[^1].Timestamp.TotalSeconds;
                    if (lastTs > 0 && Math.Abs(lastTs - targetSec) > 0.5)
                    {
                        double scale = targetSec / lastTs;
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

                lrcText = null; // don't return plain text if we have synced
            }

            // Plain text from LRC if no synced at all
            string? plain = (synced is null || synced.Count == 0) ? lrcText : null;

            if (string.IsNullOrWhiteSpace(plain) && (synced is null || synced.Count == 0))
                return (null, null);

            return (plain, synced);
        }
        catch
        {
            return (null, null);
        }
    }

    /// <summary>
    /// Parses Netease klyric format: [startMs,endMs]wordText[startMs2,endMs2]wordText2
    /// </summary>
    private static List<SyncedLyricLine>? ParseKlyric(string klyricText)
    {
        if (string.IsNullOrWhiteSpace(klyricText)) return null;

        var matches = KlyricWordRx.Matches(klyricText);
        if (matches.Count == 0) return null;

        var words = new List<SyncedWord>();
        foreach (Match m in matches)
        {
            if (!long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startMs))
                continue;
            if (!long.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endMs))
                continue;

            var text = m.Groups[3].Value.Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;

            words.Add(new SyncedWord
            {
                Timestamp = TimeSpan.FromMilliseconds(startMs),
                Text = text,
            });
        }

        if (words.Count == 0) return null;

        // Group words into lines by proximity (words close in time = same line)
        return GroupWordsIntoLines(words);
    }

    private static List<SyncedLyricLine> GroupWordsIntoLines(List<SyncedWord> words)
    {
        var lines = new List<SyncedLyricLine>();
        if (words.Count == 0) return lines;

        // Group: new line when gap between words > 2 seconds
        var currentWords = new List<SyncedWord> { words[0] };

        for (int i = 1; i < words.Count; i++)
        {
            double gap = words[i].Timestamp.TotalSeconds - words[i - 1].Timestamp.TotalSeconds;
            if (gap > 2.0)
            {
                FlushLine(currentWords, lines);
                currentWords = new List<SyncedWord>();
            }
            currentWords.Add(words[i]);
        }
        FlushLine(currentWords, lines);

        return lines;
    }

    private static void FlushLine(List<SyncedWord> wordList, List<SyncedLyricLine> lines)
    {
        if (wordList.Count == 0) return;

        var lineText = string.Join("", wordList.Select(w => w.Text)).Trim();
        if (string.IsNullOrWhiteSpace(lineText)) return;

        lines.Add(new SyncedLyricLine
        {
            Timestamp = wordList[0].Timestamp,
            Text = lineText,
            WordTimings = new List<SyncedWord>(wordList),
        });
    }

    public void Dispose() => _http.Dispose();
}
