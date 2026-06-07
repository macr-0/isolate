using System;
using Isolate.Models;
using TagLib;
using TagLib.Flac;

namespace Isolate.Services;

public static class IsolateFlacMetadataWriter
{
    public static void Apply(string flacPath, TrackModel track)
    {
        if (string.IsNullOrEmpty(flacPath) || !System.IO.File.Exists(flacPath)) return;
        if (track is null) return;

        try
        {
            using var tagFile = TagLib.File.Create(flacPath);
            var tag = tagFile.Tag;

            if (!string.IsNullOrWhiteSpace(track.Title))       tag.Title        = track.Title;
            if (!string.IsNullOrWhiteSpace(track.Artist))      tag.Performers   = new[] { track.Artist };
            if (!string.IsNullOrWhiteSpace(track.Album))       tag.Album        = track.Album;
            if (!string.IsNullOrWhiteSpace(track.AlbumArtist)) tag.AlbumArtists = new[] { track.AlbumArtist };
            if (!string.IsNullOrWhiteSpace(track.Genre))       tag.Genres       = new[] { track.Genre };
            if (track.TrackNumber.HasValue && track.TrackNumber.Value > 0) tag.Track = (uint)track.TrackNumber.Value;
            if (track.Year.HasValue && track.Year.Value > 0)   tag.Year         = (uint)track.Year.Value;
            if (!string.IsNullOrWhiteSpace(track.MusicBrainzId)) tag.MusicBrainzTrackId = track.MusicBrainzId;

            if (track.AlbumArtBytes is { Length: > 0 })
            {
                var pic = new TagLib.Picture(track.AlbumArtBytes);
                tag.Pictures = new[] { pic };
            }

            tagFile.Save();
        }
        catch
        {
            // Metadata write is best-effort; encoding already succeeded.
        }
    }
}
