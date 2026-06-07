using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Isolate.Models;

namespace Isolate.Services;

public sealed class OnlineLyricsService : IDisposable
{
    private readonly string _cacheDir;
    private readonly ConcurrentDictionary<string, CachedLyrics> _memCache = new();
    private readonly Lazy<NeteaseLyricsProvider> _netease;
    private readonly Lazy<LrcLibProvider> _lrclib;

    public OnlineLyricsService()
    {
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Isolate", "lyrics");
        Directory.CreateDirectory(_cacheDir);

        _netease = new Lazy<NeteaseLyricsProvider>(() => new NeteaseLyricsProvider());
        _lrclib = new Lazy<LrcLibProvider>(() => new LrcLibProvider());
    }

    public async Task<(string? plainLyrics, List<SyncedLyricLine>? syncedLyrics)> FetchLyricsAsync(
        string title, string artist, string? album = null, TimeSpan? duration = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title)) return (null, null);

        var key = $"{Normalize(artist)}|{Normalize(album)}|{Normalize(title)}";

        if (_memCache.TryGetValue(key, out var cached))
        {
            if (cached.IsEmpty) return (null, null);
            return (cached.PlainLyrics, cached.SyncedLyrics);
        }

        var disk = LoadFromDiskCache(key);
        if (disk is not null)
        {
            _memCache.TryAdd(key, disk);
            if (disk.IsEmpty) return (null, null);
            return (disk.PlainLyrics, disk.SyncedLyrics);
        }

        try
        {
            // Try Netease first (better word-level timestamps), fall back to LRCLIB
            var neteaseResult = await _netease.Value
                .FetchLyricsAsync(title, artist, duration, ct)
                .ConfigureAwait(false);

            var (plain, synced) = neteaseResult;

            if (synced is null || synced.Count == 0)
            {
                // Fall back to LRCLIB
                var lrclibResult = await _lrclib.Value
                    .FetchLyricsAsync(title, artist, album, duration, ct)
                    .ConfigureAwait(false);

                if (lrclibResult.plain is not null || lrclibResult.synced is not null)
                    (plain, synced) = lrclibResult;
            }

            if (synced is null or { Count: 0 } && string.IsNullOrWhiteSpace(plain))
            {
                SaveToDiskCache(key, null, null);
                _memCache.TryAdd(key, CachedLyrics.Empty);
                return (null, null);
            }

            SaveToDiskCache(key, plain, synced);
            var entry = new CachedLyrics(plain, synced);
            _memCache.TryAdd(key, entry);
            return (plain, synced);
        }
        catch
        {
            _memCache.TryAdd(key, CachedLyrics.Empty);
            return (null, null);
        }
    }

    private CachedLyrics? LoadFromDiskCache(string key)
    {
        var safe = SanitizeFileName(key);
        string lrcPath = Path.Combine(_cacheDir, safe + ".lrc");
        string txtPath = Path.Combine(_cacheDir, safe + ".txt");

        List<SyncedLyricLine>? synced = null;
        string? plain = null;

        if (File.Exists(lrcPath))
        {
            try
            {
                var raw = File.ReadAllText(lrcPath);
                synced = LyricsService.ParseLrc(raw);
            }
            catch { }
        }

        if (File.Exists(txtPath))
        {
            try
            {
                plain = File.ReadAllText(txtPath);
            }
            catch { }
        }

        if (synced is null && plain is null) return null;
        return new CachedLyrics(plain, synced);
    }

    private void SaveToDiskCache(string key, string? plain, List<SyncedLyricLine>? synced)
    {
        var safe = SanitizeFileName(key);
        try
        {
            if (synced is not null && synced.Count > 0)
            {
                string lrcText = string.Join("\n", synced.Select(l =>
                    $"[{l.Timestamp:mm\\:ss\\.ff}] {l.Text}"));
                File.WriteAllText(Path.Combine(_cacheDir, safe + ".lrc"), lrcText);
            }

            if (!string.IsNullOrWhiteSpace(plain))
            {
                File.WriteAllText(Path.Combine(_cacheDir, safe + ".txt"), plain);
            }

            if (synced is null && string.IsNullOrWhiteSpace(plain))
            {
                File.WriteAllText(Path.Combine(_cacheDir, safe + ".txt"), "");
            }
        }
        catch { }
    }

    public bool HasCache(string title, string artist, string? album = null)
    {
        var key = $"{Normalize(artist)}|{Normalize(album)}|{Normalize(title)}";
        if (_memCache.TryGetValue(key, out var cached))
            return !cached.IsEmpty;

        var safe = SanitizeFileName(key);
        return File.Exists(Path.Combine(_cacheDir, safe + ".lrc"))
            || File.Exists(Path.Combine(_cacheDir, safe + ".txt"));
    }

    private static string Normalize(string? s) =>
        (s ?? "").Trim().ToLowerInvariant();

    private static string SanitizeFileName(string s)
    {
        var invalids = Path.GetInvalidFileNameChars();
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalids, chars[i]) >= 0)
                chars[i] = '_';
        }
        return new string(chars).Trim(' ', '.');
    }

    public void Dispose()
    {
        if (_netease.IsValueCreated) _netease.Value.Dispose();
        if (_lrclib.IsValueCreated) _lrclib.Value.Dispose();
    }

    private sealed class CachedLyrics
    {
        public static readonly CachedLyrics Empty = new(null, null);

        public string? PlainLyrics { get; }
        public List<SyncedLyricLine>? SyncedLyrics { get; }
        public bool IsEmpty => PlainLyrics is null && SyncedLyrics is null;

        public CachedLyrics(string? plain, List<SyncedLyricLine>? synced)
        {
            PlainLyrics = plain;
            SyncedLyrics = synced;
        }
    }
}
