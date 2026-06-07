using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Isolate.Models;

namespace Isolate.Services;

public sealed class MetadataEnrichmentService
{
    private readonly MusicBrainzService   _musicBrainz;
    private readonly OnlineLyricsService  _onlineLyrics;

    public MetadataEnrichmentService(MusicBrainzService musicBrainz, OnlineLyricsService onlineLyrics)
    {
        _musicBrainz = musicBrainz;
        _onlineLyrics = onlineLyrics;
    }

    public async Task EnrichAsync(TrackModel track, CancellationToken ct = default)
    {
        if (track is null) return;

        var searchTitle  = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : null;
        var searchArtist = !string.IsNullOrWhiteSpace(track.Artist) && track.Artist != "Unknown Artist" ? track.Artist : null;

        Log($"EnrichAsync: title='{searchTitle}' artist='{searchArtist}' file='{Path.GetFileName(track.FilePath)}'");

        if (string.IsNullOrWhiteSpace(searchTitle) && string.IsNullOrWhiteSpace(searchArtist))
            return;

        try
        {
            var enriched = await _musicBrainz.EnrichAsync(
                searchTitle ?? string.Empty,
                searchArtist ?? string.Empty,
                ct);

            if (enriched is not null)
            {
                if (!string.IsNullOrWhiteSpace(enriched.Title))
                    track.Title = enriched.Title;

                if (!string.IsNullOrWhiteSpace(enriched.Artist))
                    track.Artist = enriched.Artist;

                if (!string.IsNullOrWhiteSpace(enriched.Album))
                    track.Album = enriched.Album;

                if (!string.IsNullOrWhiteSpace(enriched.AlbumArtist))
                    track.AlbumArtist = enriched.AlbumArtist;

                if (enriched.Year.HasValue)
                    track.Year = enriched.Year;

                if (!string.IsNullOrWhiteSpace(enriched.Genre))
                    track.Genre = enriched.Genre;

                if (!string.IsNullOrWhiteSpace(enriched.MusicBrainzId))
                    track.MusicBrainzId = enriched.MusicBrainzId;

                if (enriched.AlbumArtBytes is { Length: > 0 })
                    track.AlbumArtBytes = enriched.AlbumArtBytes;

                IsolateFlacMetadataWriter.Apply(track.FilePath, track);
            }

            // Pre-fetch lyrics after enrichment if track has none
            if (string.IsNullOrWhiteSpace(track.Lyrics) && track.SyncedLyrics is null or { Count: 0 })
            {
                var (plain, synced) = await _onlineLyrics
                    .FetchLyricsAsync(track.Title, track.Artist, track.Album, track.Duration > TimeSpan.Zero ? track.Duration : null, ct)
                    .ConfigureAwait(false);
                track.Lyrics = plain ?? track.Lyrics;
                if (synced is not null)
                    track.SyncedLyrics = synced;
            }
        }
        catch (Exception ex)
        {
            Log($"EnrichAsync exception: {ex.Message}");
        }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Isolate", "isolate.log");
            File.AppendAllText(path, $"[ENRICH {DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch { }
    }
}
