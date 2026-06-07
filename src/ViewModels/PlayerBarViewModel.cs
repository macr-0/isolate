using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using Isolate.Models;
using Isolate.Services;

namespace Isolate.ViewModels;

public sealed class PlayerBarViewModel : ViewModelBase
{
    private readonly IsolateAudioEngine     _engine;
    private readonly IsolateLibraryService  _library;
    private readonly OnlineLyricsService    _onlineLyrics;

    private TrackModel? _currentTrack;
    private string      _title = "—";
    private string      _artist = "—";
    private string      _currentTimeText = "0:00";
    private string      _totalTimeText = "0:00";
    private double      _positionSeconds;
    private double      _totalSeconds;
    private double      _volume = 75;
    private bool  _isPlaying;
    private bool  _isMuted;
    private bool  _isEngineUpdate;


    private bool  _isLosslessBadgeVisible;
    private bool  _isStandardBadgeVisible;
    private bool  _isUnknownBadgeVisible = true;
    private bool  _isBitPerfectLossless;
    private string _qualityBadgeText = "100% LOSSLESS";

    public PlayerBarViewModel(IsolateAudioEngine engine, IsolateLibraryService library, OnlineLyricsService onlineLyrics)
    {
        _engine  = engine;
        _library = library;
        _onlineLyrics = onlineLyrics;

        _engine.TrackChanged        += OnTrackChanged;
        _engine.PlaybackStateChanged += OnPlaybackStateChanged;
        _engine.PositionChanged     += OnPositionChanged;
        _engine.PlaybackEnded       += OnPlaybackEnded;

        PlayPauseCommand  = new RelayCommand(_ => TogglePlayPause());
        NextCommand       = new RelayCommand(_ => PlayNext());
        PreviousCommand   = new RelayCommand(_ => PlayPrevious());
        MuteCommand       = new RelayCommand(_ => ToggleMute());
        SeekCommand       = new RelayCommand(p => { if (p is double d) SeekTo(d); });
        ToggleLyricsCommand = new RelayCommand(_ => ShowLyrics = !ShowLyrics);
        AdjustLyricsOffsetCommand = new RelayCommand(p =>
        {
            if (p is int delta)
                LyricsOffsetMs += delta;
        });
    }

    public TrackModel? CurrentTrack
    {
        get => _currentTrack;
        private set
        {
            if (SetField(ref _currentTrack, value))
            {
                UpdateQualityBadge(value);
            }
        }
    }

    public string Title
    {
        get => _title;
        private set => SetField(ref _title, value);
    }

    public string Artist
    {
        get => _artist;
        private set => SetField(ref _artist, value);
    }

    public string CurrentTimeText
    {
        get => _currentTimeText;
        private set => SetField(ref _currentTimeText, value);
    }

    public string TotalTimeText
    {
        get => _totalTimeText;
        private set => SetField(ref _totalTimeText, value);
    }

    public double PositionSeconds
    {
        get => _positionSeconds;
        set
        {
            if (SetField(ref _positionSeconds, value))
            {
                CurrentTimeText = FormatTime(TimeSpan.FromSeconds(value));
                if (!_isEngineUpdate)
                    _engine.Seek(TimeSpan.FromSeconds(value));
            }
        }
    }

    public double TotalSeconds
    {
        get => _totalSeconds;
        private set
        {
            if (SetField(ref _totalSeconds, value))
            {
                TotalTimeText = FormatTime(TimeSpan.FromSeconds(value));
            }
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (SetField(ref _volume, value))
            {
                if (_isMuted && value > 0)
                {
                    _isMuted = false;
                    OnPropertyChanged(nameof(IsMuted));
                }
                NotifyVolumeLevel();
                _engine.SetVolume(value / 100.0);
            }
        }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set => SetField(ref _isPlaying, value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set => SetField(ref _isMuted, value);
    }

    public bool IsVolumeHigh   => !_isMuted && _volume > 66;
    public bool IsVolumeMedium => !_isMuted && _volume > 33 && _volume <= 66;
    public bool IsVolumeLow    => !_isMuted && _volume > 0  && _volume <= 33;
    public bool IsVolumeOff    =>  _isMuted || _volume == 0;

    private void NotifyVolumeLevel()
    {
        OnPropertyChanged(nameof(IsVolumeHigh));
        OnPropertyChanged(nameof(IsVolumeMedium));
        OnPropertyChanged(nameof(IsVolumeLow));
        OnPropertyChanged(nameof(IsVolumeOff));
    }

    public bool IsLosslessBadgeVisible
    {
        get => _isLosslessBadgeVisible;
        private set
        {
            if (SetField(ref _isLosslessBadgeVisible, value))
            {
                if (value) { IsStandardBadgeVisible = false; IsUnknownBadgeVisible = false; }
                RefreshVisibleIfNone();
            }
        }
    }

    public bool IsStandardBadgeVisible
    {
        get => _isStandardBadgeVisible;
        private set
        {
            if (SetField(ref _isStandardBadgeVisible, value))
            {
                if (value) { IsLosslessBadgeVisible = false; IsUnknownBadgeVisible = false; }
                RefreshVisibleIfNone();
            }
        }
    }

    public bool IsUnknownBadgeVisible
    {
        get => _isUnknownBadgeVisible;
        private set => SetField(ref _isUnknownBadgeVisible, value);
    }

    public bool IsBitPerfectLossless
    {
        get => _isBitPerfectLossless;
        private set => SetField(ref _isBitPerfectLossless, value);
    }

    public string QualityBadgeText
    {
        get => _qualityBadgeText;
        private set => SetField(ref _qualityBadgeText, value);
    }

    private string? _lyricsText;
    private bool    _showLyrics;
    private int     _currentLyricIndex = -1;
    private double  _currentLineProgress;
    private int     _lyricsOffsetMs;
    private ObservableCollection<LyricLineItem>? _lyricLines;
    private static readonly ConcurrentDictionary<string, int> _offsetCache = new();

    public string? LyricsText
    {
        get => _lyricsText;
        private set => SetField(ref _lyricsText, value);
    }

    public bool HasLyrics => !string.IsNullOrWhiteSpace(LyricsText);

    public bool HasSyncedLyrics => LyricLines is { Count: > 0 };

    public bool IsPlainTextLyrics => !HasSyncedLyrics && HasLyrics;

    public bool ShowLyrics
    {
        get => _showLyrics;
        set
        {
            if (SetField(ref _showLyrics, value))
                OnPropertyChanged(nameof(ShowLyricsIcon));
        }
    }

    public string ShowLyricsIcon => ShowLyrics ? "Lyrics" : "Lyrics";

    public RelayCommand ToggleLyricsCommand { get; }
    public RelayCommand AdjustLyricsOffsetCommand { get; }

    public int CurrentLyricIndex
    {
        get => _currentLyricIndex;
        private set
        {
            if (SetField(ref _currentLyricIndex, value))
            {
                OnPropertyChanged(nameof(HasActiveLyric));
                _scrollRequested = true;
            }
        }
    }

    public bool HasActiveLyric => _currentLyricIndex >= 0;

    public double CurrentLineProgress
    {
        get => _currentLineProgress;
        private set => SetField(ref _currentLineProgress, value);
    }

    public int LyricsOffsetMs
    {
        get => _lyricsOffsetMs;
        set
        {
            if (SetField(ref _lyricsOffsetMs, value))
            {
                OnPropertyChanged(nameof(LyricsOffsetDisplay));
                SaveOffsetToDisk();
            }
        }
    }

    public string LyricsOffsetDisplay => _lyricsOffsetMs == 0 ? "" : $"{(_lyricsOffsetMs > 0 ? "+" : "")}{_lyricsOffsetMs}ms";

    public ObservableCollection<LyricLineItem>? LyricLines
    {
        get => _lyricLines;
        private set
        {
            if (SetField(ref _lyricLines, value))
            {
                OnPropertyChanged(nameof(HasSyncedLyrics));
                OnPropertyChanged(nameof(IsPlainTextLyrics));
            }
        }
    }

    private bool _scrollRequested;
    public bool ScrollRequested
    {
        get => _scrollRequested;
        set
        {
            _scrollRequested = value;
            OnPropertyChanged(nameof(ScrollRequested));
        }
    }

    public ICommand PlayPauseCommand  { get; }
    public ICommand NextCommand       { get; }
    public ICommand PreviousCommand   { get; }
    public ICommand MuteCommand       { get; }
    public ICommand SeekCommand       { get; }

    private void OnTrackChanged(object? sender, TrackModel? track)
    {
        CurrentTrack = track;

        if (track is null)
        {
            Title = "—";
            Artist = "—";
            TotalSeconds = 0;
            PositionSeconds = 0;
            CurrentTimeText = "0:00";
            TotalTimeText = "0:00";
            IsLosslessBadgeVisible = false;
            IsStandardBadgeVisible = false;
            IsUnknownBadgeVisible = true;
            LyricsText = null;
            CurrentLyricIndex = -1;
            LyricLines = null;
            OnPropertyChanged(nameof(HasLyrics));
            OnPropertyChanged(nameof(IsPlainTextLyrics));
            OnPropertyChanged(nameof(IsPlainTextLyrics));
            return;
        }

        Title = track.Title;
        Artist = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown Artist" : track.Artist;
        TotalSeconds = _engine.Length.TotalSeconds;
        PositionSeconds = 0;
        CurrentTimeText = "0:00";
        TotalTimeText = FormatTime(_engine.Length);
        LyricsText = track.Lyrics;
        CurrentLyricIndex = -1;
        BuildLyricLines();
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(IsPlainTextLyrics));

        LoadOffsetFromDisk(track);

        // Auto-fetch lyrics from online service if no companion lyrics exist
        if (string.IsNullOrWhiteSpace(track.Lyrics) && (track.SyncedLyrics is null || track.SyncedLyrics.Count == 0))
        {
            _ = FetchOnlineLyricsAsync(track);
        }
    }

    private static string OffsetCacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Isolate", "lyrics");

    private void LoadOffsetFromDisk(TrackModel track)
    {
        var key = $"{Normalize(track.Artist)}|{Normalize(track.Album)}|{Normalize(track.Title)}";
        var safe = SanitizeFileName(key);
        var path = Path.Combine(OffsetCacheDir, safe + ".offset");
        _lyricsOffsetMs = 0;
        try
        {
            if (File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out var offset))
                _lyricsOffsetMs = offset;
        }
        catch { }
        OnPropertyChanged(nameof(LyricsOffsetMs));
        OnPropertyChanged(nameof(LyricsOffsetDisplay));
    }

    private void SaveOffsetToDisk()
    {
        if (_currentTrack is null) return;
        var key = $"{Normalize(_currentTrack.Artist)}|{Normalize(_currentTrack.Album)}|{Normalize(_currentTrack.Title)}";
        var safe = SanitizeFileName(key);
        var path = Path.Combine(OffsetCacheDir, safe + ".offset");
        try
        {
            Directory.CreateDirectory(OffsetCacheDir);
            File.WriteAllText(path, _lyricsOffsetMs.ToString());
        }
        catch { }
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

    private async Task FetchOnlineLyricsAsync(TrackModel track)
    {
        var (plain, synced) = await _onlineLyrics
            .FetchLyricsAsync(track.Title, track.Artist, track.Album, track.Duration > TimeSpan.Zero ? track.Duration : null)
            .ConfigureAwait(false);

        if (plain is null && synced is null) return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_currentTrack != track) return;

            track.Lyrics = plain ?? track.Lyrics;
            if (synced is not null)
                track.SyncedLyrics = synced;

            LyricsText = track.Lyrics;
            BuildLyricLines();
            OnPropertyChanged(nameof(HasLyrics));
            OnPropertyChanged(nameof(IsPlainTextLyrics));
        });
    }

    /// <summary>
    /// Clears the player display when the current track is deleted.
    /// </summary>
    public void ClearTrack()
    {
        OnTrackChanged(null, null);
    }

    private void UpdateQualityBadge(TrackModel? track)
    {
        if (track is null)
        {
            IsLosslessBadgeVisible = false;
            IsStandardBadgeVisible = false;
            IsUnknownBadgeVisible = true;
            IsBitPerfectLossless = false;
            QualityBadgeText = "100% LOSSLESS";
            return;
        }

        // Use the routed IsBitPerfectLossless flag set by the service first,
        // then fall back to the AudioFormat string for safety.
        bool isLossless = track.IsBitPerfectLossless
                       || string.Equals(track.AudioFormat, AudioFormatTier.Lossless, StringComparison.OrdinalIgnoreCase);
        bool isLossy    = !isLossless
                       && string.Equals(track.AudioFormat, AudioFormatTier.Lossy, StringComparison.OrdinalIgnoreCase);

        IsBitPerfectLossless = isLossless;

        if (isLossless)
        {
            IsUnknownBadgeVisible = false;
            IsStandardBadgeVisible = false;
            IsLosslessBadgeVisible = true;
            QualityBadgeText = "100% LOSSLESS";
        }
        else if (isLossy)
        {
            IsUnknownBadgeVisible = false;
            IsLosslessBadgeVisible = false;
            IsStandardBadgeVisible = true;
            QualityBadgeText = "STANDARD QUALITY (LOSSY)";
        }
        else
        {
            IsLosslessBadgeVisible = false;
            IsStandardBadgeVisible = false;
            IsUnknownBadgeVisible = true;
            QualityBadgeText = "100% LOSSLESS";
        }
    }

    private void RefreshVisibleIfNone()
    {
        if (!_isLosslessBadgeVisible && !_isStandardBadgeVisible && !_isUnknownBadgeVisible)
        {
            IsUnknownBadgeVisible = true;
        }
    }

    private void OnPlaybackStateChanged(object? sender, bool isPlaying)
    {
        IsPlaying = isPlaying;
    }

    private void OnPositionChanged(object? sender, PlaybackPositionEventArgs e)
    {
        _isEngineUpdate = true;
        PositionSeconds = Math.Min(e.Position.TotalSeconds, TotalSeconds);
        _isEngineUpdate = false;

        UpdateSyncedLyric(e.Position);
    }

    private void UpdateSyncedLyric(TimeSpan position)
    {
        var synced = CurrentTrack?.SyncedLyrics;
        if (synced is null || synced.Count == 0) return;

        // Apply user offset
        var adjustedPos = position.Add(TimeSpan.FromMilliseconds(_lyricsOffsetMs));

        int idx = synced.Count - 1;
        for (int i = 0; i < synced.Count; i++)
        {
            if (adjustedPos < synced[i].Timestamp)
            {
                idx = Math.Max(0, i - 1);
                break;
            }
        }

        double progress = 0;
        if (idx >= 0 && idx < synced.Count - 1)
        {
            double cur = synced[idx].Timestamp.TotalSeconds;
            double next = synced[idx + 1].Timestamp.TotalSeconds;
            double pos = adjustedPos.TotalSeconds;
            if (next > cur)
                progress = Math.Clamp((pos - cur) / (next - cur), 0, 1);
        }
        else
        {
            progress = 1;
        }

        double oldProgress = _currentLineProgress;
        CurrentLineProgress = progress;

        if (idx != CurrentLyricIndex || Math.Abs(progress - oldProgress) > 0.01)
        {
            CurrentLyricIndex = idx;
            RebuildLyricLineStates();
        }
    }

    private void BuildLyricLines()
    {
        var synced = CurrentTrack?.SyncedLyrics;
        if (synced is null || synced.Count == 0)
        {
            LyricLines = null;
            return;
        }

        var lines = new ObservableCollection<LyricLineItem>();
        for (int i = 0; i < synced.Count; i++)
        {
            lines.Add(BuildLine(i));
        }
        LyricLines = lines;
    }

    private LyricLineItem BuildLine(int index)
    {
        var synced = CurrentTrack?.SyncedLyrics;
        if (synced is null) return new LyricLineItem();

        bool isActive = index == CurrentLyricIndex;
        bool isPast = index < CurrentLyricIndex;
        double progress = isActive ? CurrentLineProgress : isPast ? 1 : 0;
        double positionSec = _engine.Position.TotalSeconds;

        var words = (isActive && synced[index].WordTimings is { Count: > 0 } timings)
            ? WordsFromTimings(timings, positionSec)
            : SplitIntoWords(synced[index].Text, progress);

        return new LyricLineItem
        {
            Text = synced[index].Text,
            IsActive = isActive,
            IsPast = isPast,
            Progress = progress,
            Words = words,
        };
    }

    private static List<LyricWord> SplitIntoWords(string text, double progress)
    {
        var words = new List<LyricWord>();
        if (string.IsNullOrWhiteSpace(text)) return words;

        var parts = text.Split(' ');
        if (progress >= 1)
        {
            for (int i = 0; i < parts.Length; i++)
                words.Add(new LyricWord { Text = parts[i] + (i < parts.Length - 1 ? " " : ""), IsHighlighted = true });
            return words;
        }

        int[] charCounts = new int[parts.Length];
        int totalChars = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            charCounts[i] = parts[i].Length;
            totalChars += charCounts[i];
        }

        int threshold = (int)(progress * totalChars);
        int cumulative = 0;

        for (int i = 0; i < parts.Length; i++)
        {
            cumulative += charCounts[i];
            words.Add(new LyricWord
            {
                Text = parts[i] + (i < parts.Length - 1 ? " " : ""),
                IsHighlighted = cumulative <= threshold,
            });
        }
        return words;
    }

    private static List<LyricWord> WordsFromTimings(List<SyncedWord>? timings, double positionSec)
    {
        var words = new List<LyricWord>();
        if (timings is null) return words;

        for (int i = 0; i < timings.Count; i++)
        {
            bool highlighted = positionSec >= timings[i].Timestamp.TotalSeconds - 0.05;
            string wordText = timings[i].Text;
            // Add trailing space between words (except last)
            if (i < timings.Count - 1 && !wordText.EndsWith(" "))
                wordText += " ";
            words.Add(new LyricWord
            {
                Text = wordText,
                IsHighlighted = highlighted,
            });
        }
        return words;
    }

    private void RebuildLyricLineStates()
    {
        var lines = LyricLines;
        if (lines is null) return;

        for (int i = 0; i < lines.Count; i++)
        {
            lines[i] = BuildLine(i);
        }
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        var tracks = _library.Tracks;
        if (CurrentTrack is not null)
        {
            int idx = tracks.IndexOf(CurrentTrack);
            if (idx >= 0 && idx < tracks.Count - 1)
            {
                _engine.Load(tracks[idx + 1]);
                _engine.Play();
                return;
            }
        }
        else if (tracks.Count > 0)
        {
            _engine.Load(tracks[0]);
            _engine.Play();
            return;
        }
        _engine.Stop();
    }

    private void TogglePlayPause()
    {
        if (_engine.CurrentTrack is null)
        {
            var first = _library.Tracks.FirstOrDefault();
            if (first is null) return;
            _engine.Load(first);
        }

        if (_engine.IsPlaying) _engine.Pause();
        else                  _engine.Play();
    }

    private void PlayNext()
    {
        var tracks = _library.Tracks;
        if (tracks.Count == 0) return;

        var current = _engine.CurrentTrack;
        int idx = current is null ? -1 : tracks.IndexOf(current);

        if (idx >= 0 && idx < tracks.Count - 1) _engine.Load(tracks[idx + 1]);
        else                                    _engine.Load(tracks[0]);
        _engine.Play();
    }

    private void PlayPrevious()
    {
        var tracks = _library.Tracks;
        if (tracks.Count == 0) return;

        var current = _engine.CurrentTrack;
        int idx = current is null ? -1 : tracks.IndexOf(current);

        if (idx > 0)        _engine.Load(tracks[idx - 1]);
        else if (idx == -1) _engine.Load(tracks[^1]);
        _engine.Play();
    }

    private void ToggleMute()
    {
        if (IsMuted)
        {
            IsMuted = false;
            _engine.SetVolume(Volume / 100.0);
        }
        else
        {
            IsMuted = true;
            _engine.SetVolume(0);
        }
        NotifyVolumeLevel();
    }

    private void SeekTo(double seconds)
    {
        _engine.Seek(TimeSpan.FromSeconds(seconds));
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}
