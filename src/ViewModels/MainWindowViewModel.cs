using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Isolate.Models;
using Isolate.Services;

namespace Isolate.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly IsolateIngestionService _encoder;
    private readonly IsolateLibraryService   _library;
    private readonly IsolateAudioEngine      _audio;
    private CancellationTokenSource? _prefetchCts;

    private string _statusText = string.Empty;
    private bool   _statusVisible;
    private bool   _dropOverlayVisible;

    public ObservableCollection<TrackModel> Tracks => _library.Tracks;

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public bool StatusVisible
    {
        get => _statusVisible;
        set => SetField(ref _statusVisible, value);
    }

    public bool DropOverlayVisible
    {
        get => _dropOverlayVisible;
        set => SetField(ref _dropOverlayVisible, value);
    }

    public PlayerBarViewModel Player { get; }

    public RelayCommand PlayTrackCommand { get; }
    public RelayCommand DeleteTrackCommand { get; }

    public MainWindowViewModel(
        IsolateIngestionService encoder,
        IsolateLibraryService   library,
        IsolateAudioEngine      audio)
    {
        _encoder = encoder;
        _library = library;
        _audio   = audio;
        Player   = new PlayerBarViewModel(_audio, _library, App.OnlineLyrics);

        PlayTrackCommand = new RelayCommand(p =>
        {
            if (p is not TrackModel track) return;
            _audio.Load(track);
            _audio.Play();
        });

        DeleteTrackCommand = new RelayCommand(async p =>
        {
            if (p is not TrackModel track) return;

            // If this track is currently playing, stop and clear the player.
            if (_audio.CurrentTrack == track)
            {
                _audio.Stop();
                Player.ClearTrack();
            }

            await _library.RemoveTrackAsync(track);

            Dispatcher.UIThread.Post(() =>
            {
                StatusText = $"Removed from library: {track.Title}";
                StatusVisible = true;
            });
        });

        _library.LibraryScanned  += OnLibraryScanned;
        _encoder.IngestStarted   += OnIngestStarted;
        _encoder.IngestCompleted += OnIngestCompleted;
        _encoder.IngestFailed    += OnIngestFailed;
        _encoder.ProgressChanged += OnIngestProgress;

        if (_audio.InitError is { } initErr)
        {
            StatusText = initErr;
            StatusVisible = true;
        }
    }

    public async Task IngestFilesAsync(string[] filePaths)
    {
        var audioFiles = new List<string>();

        foreach (var path in filePaths)
        {
            if (!File.Exists(path)) continue;

            if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                // Extract ZIP to a temp folder and collect audio files.
                var extracted = await ExtractZipAsync(path);
                audioFiles.AddRange(extracted);
            }
            else if (IsolateIngestionService.SupportedExtensions.Contains(Path.GetExtension(path)))
            {
                audioFiles.Add(path);
            }
        }

        if (audioFiles.Count == 0) return;

        foreach (var path in audioFiles)
        {
            try
            {
                await _encoder.IngestAudioAsync(path);
            }
            catch (Exception ex)
            {
                StatusText = $"Failed: {Path.GetFileNameWithoutExtension(path)} — {ex.Message}";
                StatusVisible = true;
            }
        }
    }

    private static async Task<List<string>> ExtractZipAsync(string zipPath)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "Isolate", Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);

        var extracted = new List<string>();

        await Task.Run(() =>
        {
            try
            {
                ZipFile.ExtractToDirectory(zipPath, tempDir, overwriteFiles: true);

                foreach (var file in Directory.EnumerateFiles(tempDir, "*", SearchOption.AllDirectories))
                {
                    if (IsolateIngestionService.SupportedExtensions.Contains(Path.GetExtension(file)))
                        extracted.Add(file);
                }
            }
            catch
            {
                // Bad ZIP — skip silently.
            }
        });

        return extracted;
    }

    private void OnLibraryScanned(object? sender, EventArgs e)
    {
        _ = PrefetchLyricsAsync();
    }

    private async Task PrefetchLyricsAsync()
    {
        _prefetchCts?.Cancel();
        _prefetchCts = new CancellationTokenSource();
        var ct = _prefetchCts.Token;

        var tracks = _library.Tracks
            .Where(t => string.IsNullOrWhiteSpace(t.Lyrics)
                     && (t.SyncedLyrics is null || t.SyncedLyrics.Count == 0)
                     && !App.OnlineLyrics.HasCache(t.Title, t.Artist, t.Album))
            .ToList();

        foreach (var track in tracks)
        {
            if (ct.IsCancellationRequested) break;

            var (plain, synced) = await App.OnlineLyrics
                .FetchLyricsAsync(track.Title, track.Artist, track.Album,
                    track.Duration > TimeSpan.Zero ? track.Duration : null, ct)
                .ConfigureAwait(false);

            if (plain is not null || synced is not null)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    track.Lyrics = plain ?? track.Lyrics;
                    if (synced is not null)
                        track.SyncedLyrics = synced;
                });
            }
        }
    }

    private void OnIngestStarted(object? sender, TrackModel track)
    {
        Dispatcher.UIThread.Post(() =>
        {
            string action = string.Equals(track.AudioFormat, AudioFormatTier.Lossless, StringComparison.OrdinalIgnoreCase)
                ? "Encoding" : "Importing";
            StatusText = $"{action}: {track.Title}";
            StatusVisible = true;
        });
    }

    private void OnIngestProgress(object? sender, EncoderProgress progress)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StatusText = $"Encoding: {Path.GetFileNameWithoutExtension(progress.SourcePath)}  ·  {progress.Percent:F0}%";
        });
    }

    private async void OnIngestCompleted(object? sender, EncoderResult result)
    {
        try
        {
            await _library.AddTrackAsync(result.Track);
        }
        catch { }

        Dispatcher.UIThread.Post(() =>
        {
            string action = string.Equals(result.Track.AudioFormat, AudioFormatTier.Lossless, StringComparison.OrdinalIgnoreCase)
                ? "Encoded" : "Added";
            StatusText = $"{action}: {result.Track.Title}  ·  {result.OutputBytes / 1024} KB  ·  {result.Elapsed.TotalSeconds:F1}s";
        });
    }

    private void OnIngestFailed(object? sender, IngestFailureEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StatusText = $"Failed: {Path.GetFileNameWithoutExtension(args.Track.FilePath)} — {args.Error.Message}";
        });
    }
}
