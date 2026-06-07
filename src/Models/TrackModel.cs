using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Isolate.Models;

public static class AudioFormatTier
{
    public const string Unknown  = "Unknown";
    public const string Lossless = "Lossless";
    public const string Lossy    = "Lossy";
}

public sealed class TrackModel : INotifyPropertyChanged
{
    private string _audioFormat = AudioFormatTier.Unknown;
    private bool   _isBitPerfectLossless;

    public string Title          { get; set; } = string.Empty;
    public string Artist         { get; set; } = string.Empty;
    public string Album          { get; set; } = string.Empty;
    public string AlbumArtist    { get; set; } = string.Empty;
    public string Genre          { get; set; } = string.Empty;
    public int?   TrackNumber    { get; set; }
    public int?   Year           { get; set; }
    public string FilePath       { get; set; } = string.Empty;
    public byte[]? AlbumArtBytes { get; set; }
    public string MusicBrainzId  { get; set; } = string.Empty;
    public string? Lyrics { get; set; }
    public List<SyncedLyricLine>? SyncedLyrics { get; set; }

    public TimeSpan Duration      { get; set; }
    public int      SampleRate    { get; set; }
    public int      Channels      { get; set; }
    public int      BitsPerSample { get; set; }
    public long     FileSizeBytes { get; set; }

    /// <summary>
    /// String-typed audio tier ("Unknown" / "Lossless" / "Lossy").
    /// Updated dynamically by <see cref="Isolate.Services.IsolateIngestionService"/>
    /// based on smart routing at ingest time.
    /// </summary>
    public string AudioFormat
    {
        get => _audioFormat;
        set
        {
            var normalized = NormalizeTier(value);
            if (_audioFormat == normalized) return;
            _audioFormat = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(QualityLabel));
        }
    }

    /// <summary>
    /// True when the source is a bit-perfect lossless container
    /// (.flac, or a .wav/.aiff that was transcoded to .flac without re-encoding).
    /// The service sets this directly so the UI badge reflects the routed tier,
    /// not just the AudioFormat string.
    /// </summary>
    public bool IsBitPerfectLossless
    {
        get => _isBitPerfectLossless;
        set
        {
            if (_isBitPerfectLossless == value) return;
            _isBitPerfectLossless = value;
            OnPropertyChanged();
        }
    }

    public string QualityLabel => _audioFormat switch
    {
        AudioFormatTier.Lossless => "100% LOSSLESS",
        AudioFormatTier.Lossy    => "STANDARD",
        _                        => "UNKNOWN",
    };

    public string FormattedDuration =>
        Duration == TimeSpan.Zero ? "0:00" : Duration.ToString(@"m\:ss");

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string NormalizeTier(string? value) => value switch
    {
        null              => AudioFormatTier.Unknown,
        ""                => AudioFormatTier.Unknown,
        AudioFormatTier.Lossless => AudioFormatTier.Lossless,
        AudioFormatTier.Lossy    => AudioFormatTier.Lossy,
        _ when string.Equals(value, AudioFormatTier.Lossless, StringComparison.OrdinalIgnoreCase) => AudioFormatTier.Lossless,
        _ when string.Equals(value, AudioFormatTier.Lossy,    StringComparison.OrdinalIgnoreCase) => AudioFormatTier.Lossy,
        _ => AudioFormatTier.Unknown,
    };

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
