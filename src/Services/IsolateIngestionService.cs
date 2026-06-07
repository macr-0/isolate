using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Isolate.Models;
using Isolate.Services.Interop;

namespace Isolate.Services;

/// <summary>
/// Smart-routing ingestion pipeline for the Isolate audio library.
///
/// The pipeline evaluates every incoming file by extension and dispatches it to
/// one of three tiers.  TIER 2 (native FLAC) and TIER 3 (lossy containers)
/// reference the file in-place so the user keeps their own folder structure;
/// no bytes are copied.  Only TIER 1 (raw PCM — WAV/AIFF) is transcoded to
/// FLAC and stored under <c>%LocalAppData%\Isolate\Tracks</c>.
///
///   TIER 1 - LOSSLESS ELIGIBLE   (.wav, .aiff)
///     Raw PCM is fed to libFLAC (Atma.libFLAC-style P/Invoke) which transcodes
///     the file to a 100% bit-perfect .flac in the local library. The result is
///     AudioFormat = "Lossless", IsBitPerfectLossless = true.
///
///   TIER 2 - NATIVE LOSSLESS     (.flac)
///     Already in the target container.  Metadata is parsed via TagLib# and the
///     file is referenced at its original location.  No copy, no transcode.
///     AudioFormat = "Lossless", IsBitPerfectLossless = true.
///
///   TIER 3 - LOSSY PASS-THROUGH  (.mp3, .aac, .m4a, .ogg, .wma)
///     Referenced in-place at its original location.  TagLib# reads
///     title/artist/artwork, the track is flagged as lossy so the UI badge
///     shifts from neon teal to charcoal gray.  AudioFormat = "Lossy",
///     IsBitPerfectLossless = false.
/// </summary>
public sealed class IsolateIngestionService : IAsyncDisposable
{
    public const string LibraryFolderName = "Isolate";

    // TIER 1: lossless-eligible raw PCM that must be transcoded.
    private static readonly HashSet<string> TranscodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".aiff", ".aif",
    };

    // TIER 2: already a FLAC container - copy verbatim.
    private static readonly HashSet<string> NativeLosslessExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac",
    };

    // TIER 3: lossy containers - copy verbatim, never transcode.
    private static readonly HashSet<string> LossyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".aac", ".m4a", ".ogg", ".wma",
    };

    /// <summary>All extensions accepted by the drop zone.</summary>
    public static IReadOnlyCollection<string> SupportedExtensions { get; } =
        new HashSet<string>(TranscodeExtensions, StringComparer.OrdinalIgnoreCase)
        {
            // TIER 2 + TIER 3 additions
            ".flac", ".mp3", ".aac", ".m4a", ".ogg", ".wma",
        };

    private readonly Channel<IngestJob>       _queue;
    private readonly CancellationTokenSource  _cts = new();
    private readonly Task                     _worker;
    private readonly string                   _outputDir;

    public string LibraryDirectory => _outputDir;

    /// <summary>
    /// Optional delegate for post-ingest metadata enrichment (MusicBrainz, etc.).
    /// Set by the host application after construction. Called on the background
    /// worker thread before the <see cref="IngestCompleted"/> event fires so the
    /// enriched data is already present when consumers receive the TrackModel.
    /// </summary>
    public Func<TrackModel, CancellationToken, Task>? EnrichTrackAsync { get; set; }

    public event EventHandler<TrackModel>?             IngestStarted;
    public event EventHandler<EncoderProgress>?         ProgressChanged;
    public event EventHandler<EncoderResult>?           IngestCompleted;
    public event EventHandler<IngestFailureEventArgs>?  IngestFailed;

    public IsolateIngestionService()
    {
        _outputDir = ResolveLibraryDirectory();
        _queue     = Channel.CreateUnbounded<IngestJob>(new UnboundedChannelOptions { SingleReader = true });
        _worker    = Task.Run(ProcessQueueAsync);
    }

    /// <summary>
    /// Public entry-point for the UI drag-drop handler. Routes the file to the
    /// matching tier based on its extension. Returns the ValueTask from the
    /// internal channel; the actual work happens on the worker task.
    /// </summary>
    public ValueTask IngestAudioAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("filePath is required.", nameof(filePath));
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Audio file not found.", filePath);

        string ext = Path.GetExtension(filePath);
        if (!SupportedExtensions.Contains(ext))
            throw new NotSupportedException($"Extension '{ext}' is not supported.");

        return _queue.Writer.WriteAsync(new IngestJob(filePath, ext.ToLowerInvariant()), ct);
    }

    /// <summary>Convenience wrapper for batch drops (e.g. multi-file drag).</summary>
    public async ValueTask IngestAudioRangeAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        if (filePaths is null) throw new ArgumentNullException(nameof(filePaths));
        foreach (var path in filePaths)
        {
            await IngestAudioAsync(path, ct).ConfigureAwait(false);
        }
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                try
                {
                    await ProcessOneAsync(job, _cts.Token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    IngestFailed?.Invoke(this, new IngestFailureEventArgs(
                        new TrackModel { FilePath = job.SourcePath, Title = Path.GetFileNameWithoutExtension(job.SourcePath) },
                        ex));
                    Debug.WriteLine($"[Encoder] Failed '{job.SourcePath}': {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ProcessOneAsync(IngestJob job, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var meta = IsolateMetadataReader.Read(job.SourcePath);

        TrackModel track;
        if (TranscodeExtensions.Contains(job.Extension))
        {
            // TIER 1: lossy-eligible raw PCM -> libFLAC -> .flac
            track = await TranscodeToFlacAsync(job.SourcePath, meta, ct);
        }
        else if (NativeLosslessExtensions.Contains(job.Extension))
        {
            // TIER 2: already FLAC -> copy + TagLib# metadata
            track = await CopyAsIsAsync(job.SourcePath, meta, AudioFormatTier.Lossless, ct);
        }
        else
        {
            // TIER 3: lossy container -> copy + TagLib# metadata, no transcode
            track = await CopyAsIsAsync(job.SourcePath, meta, AudioFormatTier.Lossy, ct);
        }

        track.FileSizeBytes = new FileInfo(track.FilePath).Length;
        sw.Stop();

        // Optional post-ingest metadata enrichment (MusicBrainz, etc.).
        // Runs on the background thread so the UI isn't blocked.
        if (EnrichTrackAsync is not null)
        {
            try { await EnrichTrackAsync(track, ct); }
            catch { /* Enrichment is best-effort. */ }
        }

        // The service is intentionally decoupled from IsolateLibraryService so
        // non-Avalonia consumers (e.g. the smoke test) can still observe the
        // IngestCompleted event without a UI dispatcher. GUI consumers like
        // MainWindowViewModel are responsible for marshalling into the
        // ObservableCollection via Dispatcher.UIThread.
        IngestCompleted?.Invoke(this, new EncoderResult
        {
            Track       = track,
            OutputPath  = track.FilePath,
            OutputBytes = track.FileSizeBytes,
            Elapsed     = sw.Elapsed,
        });
    }

    // ---------------------------------------------------------------------
    // TIER 1: libFLAC transcode
    // ---------------------------------------------------------------------
    private async Task<TrackModel> TranscodeToFlacAsync(string sourcePath, TrackMetadata meta, CancellationToken ct)
    {
        var pending = new TrackModel
        {
            Title                = meta.Title,
            Artist               = meta.Artist,
            Album                = meta.Album,
            AlbumArtist          = meta.AlbumArtist,
            Genre                = meta.Genre,
            TrackNumber          = meta.TrackNumber,
            Year                 = meta.Year,
            MusicBrainzId        = meta.MusicBrainzId,
            AlbumArtBytes        = meta.AlbumArtBytes,
            Lyrics               = meta.Lyrics,
            SyncedLyrics         = meta.SyncedLyrics,
            Duration             = meta.Duration,
            SampleRate           = meta.SampleRate,
            Channels             = meta.Channels,
            BitsPerSample        = meta.BitsPerSample,
            FilePath             = sourcePath,
            AudioFormat          = AudioFormatTier.Lossless,
            IsBitPerfectLossless = true,
        };
        IngestStarted?.Invoke(this, pending);

        IPcmSource? source = null;
        try
        {
            string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext == ".wav" || ext == ".wave") source = WavReader.Open(sourcePath);
            else                                 source = AiffReader.Open(sourcePath);

            pending.Channels      = source.Channels;
            pending.SampleRate    = source.SampleRate;
            pending.BitsPerSample = source.BitsPerSample;
            pending.Duration      = source.Duration;

            string finalPath = GetUniquePath(Path.Combine(_outputDir, BuildOutputFileName(meta, "flac")));
            string tempPath  = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".flac");

            await Task.Run(() => LibFlacEncoder.Encode(
                source:      source,
                flacPath:    tempPath,
                onProgress:  p => ProgressChanged?.Invoke(this, p)),
                ct);

            try
            {
                IsolateFlacMetadataWriter.Apply(tempPath, pending);
                File.Move(tempPath, finalPath, overwrite: false);
                pending.FilePath = finalPath;
            }
            catch
            {
                // Try to clean up the temp file on any post-encode failure.
                try { File.Delete(tempPath); } catch { }
                throw;
            }
        }
        finally
        {
            source?.Dispose();
        }

        return pending;
    }

    // ---------------------------------------------------------------------
    // TIER 2 + TIER 3: reference original container in-place
    // ---------------------------------------------------------------------
    private Task<TrackModel> CopyAsIsAsync(
        string sourcePath,
        TrackMetadata meta,
        string tier,
        CancellationToken ct)
    {
        bool isLossless = tier == AudioFormatTier.Lossless;

        var pending = new TrackModel
        {
            Title                = meta.Title,
            Artist               = meta.Artist,
            Album                = meta.Album,
            AlbumArtist          = meta.AlbumArtist,
            Genre                = meta.Genre,
            TrackNumber          = meta.TrackNumber,
            Year                 = meta.Year,
            MusicBrainzId        = meta.MusicBrainzId,
            AlbumArtBytes        = meta.AlbumArtBytes,
            Lyrics               = meta.Lyrics,
            SyncedLyrics         = meta.SyncedLyrics,
            Duration             = meta.Duration,
            SampleRate           = meta.SampleRate,
            Channels             = meta.Channels,
            BitsPerSample        = meta.BitsPerSample,
            FilePath             = sourcePath,
            AudioFormat          = tier,
            IsBitPerfectLossless = isLossless,
        };
        IngestStarted?.Invoke(this, pending);

        // No copy — reference the original file in-place so the user keeps
        // their own folder structure.  The library index (persisted by
        // IsolateLibraryService) will remember this path across restarts.
        return Task.FromResult(pending);
    }

    private static string BuildOutputFileName(TrackMetadata meta, string extension)
    {
        string stem = !string.IsNullOrWhiteSpace(meta.Title) ? meta.Title : meta.Album;
        if (string.IsNullOrWhiteSpace(stem)) stem = "Untitled";
        foreach (char c in Path.GetInvalidFileNameChars()) stem = stem.Replace(c, '_');
        return $"{stem}.{extension}";
    }

    private static string GetUniquePath(string desired)
    {
        if (!File.Exists(desired)) return desired;

        string dir   = Path.GetDirectoryName(desired) ?? string.Empty;
        string name  = Path.GetFileNameWithoutExtension(desired);
        string ext   = Path.GetExtension(desired);
        int n = 2;
        while (true)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate)) return candidate;
            n++;
        }
    }

    /// <summary>
    /// Resolves to <c>%LocalAppData%\Isolate\Tracks</c> per the
    /// "AppData/Local/Isolate/Tracks/" target in the spec.
    /// </summary>
    private static string ResolveLibraryDirectory()
    {
        string path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            LibraryFolderName,
            "Tracks");
        Directory.CreateDirectory(path);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        _cts.Cancel();
        try { await _worker.ConfigureAwait(false); } catch { }
        _cts.Dispose();
    }

    private readonly record struct IngestJob(string SourcePath, string Extension);
}
