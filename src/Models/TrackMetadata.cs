using System;
using System.Collections.Generic;

namespace Isolate.Models;

public sealed class TrackMetadata
{
    public string   Title           { get; set; } = string.Empty;
    public string   Artist          { get; set; } = string.Empty;
    public string   Album           { get; set; } = string.Empty;
    public string   AlbumArtist     { get; set; } = string.Empty;
    public string   Genre           { get; set; } = string.Empty;
    public int?     TrackNumber     { get; set; }
    public int?     Year            { get; set; }
    public byte[]?  AlbumArtBytes   { get; set; }
    public string?  Lyrics          { get; set; }
    public List<SyncedLyricLine>? SyncedLyrics { get; set; }

    /// <summary>
    /// TimeSpan.Zero when unknown.
    /// </summary>
    public TimeSpan Duration        { get; set; }
    public int      SampleRate      { get; set; }
    public int      Channels        { get; set; }
    public int      BitsPerSample   { get; set; }
    public string   MusicBrainzId   { get; set; } = string.Empty;

    /// <summary>
    /// String-typed tier identifier. One of <see cref="AudioFormatTier"/> constants.
    /// Populated by the metadata reader from the file extension at scan time;
    /// the ingestion service is the final authority on the routed tier.
    /// </summary>
    public string   Format          { get; set; } = AudioFormatTier.Unknown;
}
