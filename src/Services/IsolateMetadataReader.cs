using System;
using System.IO;
using System.Linq;
using Isolate.Models;
using TagLib;

namespace Isolate.Services;

public static class IsolateMetadataReader
{
    // Mirrors the routing rules in IsolateIngestionService. The service is the
    // final authority on the routed tier; this is a best-effort initial guess
    // from the file extension so the metadata DTO carries something useful
    // before the service rewrites the TrackModel.
    private static readonly string[] TranscodeExts  = { ".wav", ".aiff", ".aif" };
    private static readonly string[] LosslessExts   = { ".flac" };
    private static readonly string[] LossyExts      = { ".mp3", ".aac", ".m4a", ".ogg", ".wma" };

    public static TrackMetadata Read(string filePath)
    {
        var result = new TrackMetadata
        {
            Title  = Path.GetFileNameWithoutExtension(filePath),
            Artist = "Unknown Artist",
            Album  = "Unknown Album",
            Format = GuessTierFromExtension(Path.GetExtension(filePath)),
        };

        try
        {
            using var tagFile = TagLib.File.Create(filePath);

            if (!string.IsNullOrWhiteSpace(tagFile.Tag.Title))
                result.Title = tagFile.Tag.Title!;

            if (!string.IsNullOrWhiteSpace(tagFile.Tag.FirstPerformer))
                result.Artist = tagFile.Tag.FirstPerformer!;

            if (!string.IsNullOrWhiteSpace(tagFile.Tag.Album))
                result.Album = tagFile.Tag.Album!;

            if (tagFile.Tag.AlbumArtists is { Length: > 0 } && !string.IsNullOrWhiteSpace(tagFile.Tag.AlbumArtists[0]))
                result.AlbumArtist = tagFile.Tag.AlbumArtists[0]!;
            else if (!string.IsNullOrWhiteSpace(tagFile.Tag.FirstAlbumArtist))
                result.AlbumArtist = tagFile.Tag.FirstAlbumArtist!;

            if (tagFile.Tag.Genres is { Length: > 0 } && !string.IsNullOrWhiteSpace(tagFile.Tag.Genres[0]))
                result.Genre = tagFile.Tag.Genres[0]!;

            if (tagFile.Tag.Track > 0)
                result.TrackNumber = (int)tagFile.Tag.Track;

            if (tagFile.Tag.Year > 0)
                result.Year = (int)tagFile.Tag.Year;

            if (!string.IsNullOrWhiteSpace(tagFile.Tag.MusicBrainzTrackId))
                result.MusicBrainzId = tagFile.Tag.MusicBrainzTrackId!;

            if (tagFile.Properties != null)
            {
                result.Duration      = tagFile.Properties.Duration;
                result.SampleRate    = tagFile.Properties.AudioSampleRate;
                result.Channels      = tagFile.Properties.AudioChannels;
                result.BitsPerSample = tagFile.Properties.BitsPerSample;
            }

            if (tagFile.Tag.Pictures is { Length: > 0 })
            {
                var pic = tagFile.Tag.Pictures[0];
                if (pic?.Data?.Data is { Length: > 0 } data)
                {
                    result.AlbumArtBytes = data.ToArray();
                }
            }
        }
        catch
        {
            // Metadata is best-effort; we still return filename-derived defaults.
        }

        // Try to find companion .lrc / .txt lyrics next to the audio file.
        var (lyricText, synced) = LyricsService.FindCompanion(filePath);
        result.Lyrics = lyricText;
        result.SyncedLyrics = synced;

        return result;
    }

    private static string GuessTierFromExtension(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return AudioFormatTier.Unknown;
        if (TranscodeExts.Contains(ext, StringComparer.OrdinalIgnoreCase)) return AudioFormatTier.Lossless;
        if (LosslessExts.Contains(ext, StringComparer.OrdinalIgnoreCase))  return AudioFormatTier.Lossless;
        if (LossyExts.Contains(ext, StringComparer.OrdinalIgnoreCase))     return AudioFormatTier.Lossy;
        return AudioFormatTier.Unknown;
    }

    /// <summary>
    /// Builds a fully-populated <see cref="TrackModel"/> for a file that is
    /// already sitting in the local library directory. Tier is derived from
    /// the file extension. Used by the startup library scan to repopulate
    /// the in-memory library from disk without re-encoding.
    /// </summary>
    public static TrackModel CreateTrackModelFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("filePath is required.", nameof(filePath));
        if (!System.IO.File.Exists(filePath))
            throw new System.IO.FileNotFoundException("Track file not found.", filePath);

        var meta = Read(filePath);
        var ext  = Path.GetExtension(filePath);

        bool isLossless = TranscodeExts.Contains(ext, StringComparer.OrdinalIgnoreCase)
                       || LosslessExts.Contains(ext, StringComparer.OrdinalIgnoreCase);
        bool isLossy    = LossyExts.Contains(ext, StringComparer.OrdinalIgnoreCase);

        return new TrackModel
        {
            FilePath             = filePath,
            Title                = meta.Title,
            Artist               = meta.Artist,
            Album                = meta.Album,
            AlbumArtist          = meta.AlbumArtist,
            Genre                = meta.Genre,
            TrackNumber          = meta.TrackNumber,
            Year                 = meta.Year,
            MusicBrainzId        = meta.MusicBrainzId,
            Duration             = meta.Duration,
            SampleRate           = meta.SampleRate,
            Channels             = meta.Channels,
            BitsPerSample        = meta.BitsPerSample,
            AlbumArtBytes        = meta.AlbumArtBytes,
            FileSizeBytes        = new FileInfo(filePath).Length,
            AudioFormat          = isLossless ? AudioFormatTier.Lossless
                                 : isLossy    ? AudioFormatTier.Lossy
                                 :              AudioFormatTier.Unknown,
            IsBitPerfectLossless = isLossless,
            Lyrics               = meta.Lyrics,
            SyncedLyrics         = meta.SyncedLyrics,
        };
    }
}
