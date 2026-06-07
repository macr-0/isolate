using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Isolate.Models;

namespace Isolate.Services;

public sealed class IsolateLibraryService
{
    private readonly Func<Action, Task> _marshal;
    private readonly string             _indexPath;

    public ObservableCollection<TrackModel> Tracks { get; } = new();

    public event EventHandler<TrackModel>? TrackAdded;
    public event EventHandler<TrackModel>? TrackRemoved;
    public event EventHandler?            LibraryCleared;
    public event EventHandler?            LibraryScanned;

    public IsolateLibraryService()
        : this(action => Dispatcher.UIThread.InvokeAsync(action).GetTask()) { }

    public IsolateLibraryService(Func<Action, Task> marshal)
    {
        _marshal = marshal ?? throw new ArgumentNullException(nameof(marshal));
        _indexPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Isolate", "library-index.json");
    }

    public Task AddTrackAsync(TrackModel track)
    {
        return _marshal(() =>
        {
            Tracks.Add(track);
            SaveIndex();
            TrackAdded?.Invoke(this, track);
        });
    }

    public Task RemoveTrackAsync(TrackModel track)
    {
        return _marshal(() =>
        {
            Tracks.Remove(track);
            SaveIndex();
            TrackRemoved?.Invoke(this, track);
        });
    }

    public Task ClearAsync()
    {
        return _marshal(() =>
        {
            Tracks.Clear();
            SaveIndex();
            LibraryCleared?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// Loads the library from the persisted index file.  Each path that still
    /// exists on disk is parsed into a <see cref="TrackModel"/> and added to
    /// the collection.  Stale paths (deleted files) are silently skipped and
    /// the index is cleaned up automatically.
    /// </summary>
    public async Task LoadIndexAsync(CancellationToken ct = default)
    {
        List<string>? paths = null;
        try
        {
            if (File.Exists(_indexPath))
            {
                var json = await File.ReadAllTextAsync(_indexPath, ct).ConfigureAwait(false);
                paths = JsonSerializer.Deserialize<List<string>>(json);
            }
        }
        catch
        {
            // Corrupt index — start fresh.
        }

        if (paths is null || paths.Count == 0)
        {
            LibraryScanned?.Invoke(this, EventArgs.Empty);
            return;
        }

        var valid   = new List<string>(paths.Count);
        int loaded  = 0;

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(path)) continue; // stale entry, skip

            valid.Add(path);

            try
            {
                var track = IsolateMetadataReader.CreateTrackModelFromFile(path);
                if (track is not null)
                {
                    await _marshal(() => Tracks.Add(track)).ConfigureAwait(false);
                    loaded++;
                }
            }
            catch
            {
                // Skip corrupt files.
            }
        }

        // Clean up stale entries in the index.
        if (valid.Count != paths.Count)
        {
            try
            {
                var json = JsonSerializer.Serialize(valid);
                await File.WriteAllTextAsync(_indexPath, json, ct).ConfigureAwait(false);
            }
            catch { }
        }

        await _marshal(() => LibraryScanned?.Invoke(this, EventArgs.Empty)).ConfigureAwait(false);
    }

    // -----------------------------------------------------------------------
    // Index persistence
    // -----------------------------------------------------------------------
    private void SaveIndex()
    {
        try
        {
            var dir = Path.GetDirectoryName(_indexPath);
            if (dir is not null) Directory.CreateDirectory(dir);

            var paths = Tracks
                .Select(t => t.FilePath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            var json = JsonSerializer.Serialize(paths);
            File.WriteAllText(_indexPath, json);
        }
        catch
        {
            // Best-effort — a failed index save should never crash the app.
        }
    }
}
