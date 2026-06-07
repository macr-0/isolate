using System;
using System.IO;
using ManagedBass;
using Isolate.Models;

namespace Isolate.Services;

public sealed class IsolateAudioEngine : IDisposable
{
    private int      _stream;
    private bool     _disposed;
    private bool     _playbackEnded;
    private SyncProcedure? _endSync;

    public bool       IsInitialized { get; private set; }
    public bool       IsPlaying     { get; private set; }
    public TimeSpan   Position      { get; private set; }
    public TimeSpan   Length        { get; private set; }
    public double     Volume        { get; private set; } = 0.75;
    public TrackModel? CurrentTrack { get; private set; }
    public string?    InitError     { get; private set; }

    public event EventHandler<TrackModel?>?                TrackChanged;
    public event EventHandler<PlaybackPositionEventArgs>?  PositionChanged;
    public event EventHandler<bool>?                       PlaybackStateChanged;
    public event EventHandler?                             PlaybackEnded;

    public IsolateAudioEngine() { }

    public void TryInit()
    {
        if (IsInitialized) return;
        try
        {
            bool ok = Bass.Init(-1, 44100, DeviceInitFlags.Default, IntPtr.Zero);
            if (!ok)
            {
                InitError = $"BASS Init failed: {Bass.LastError}";
                Log($"TryInit FAILED: {InitError}");
                return;
            }
            IsInitialized = true;
            Bass.PluginLoad("bassflac");
            Bass.PluginLoad("bass_aac");
            var dev = Bass.GetDeviceInfo(Bass.CurrentDevice);
            Log($"TryInit: OK device={Bass.CurrentDevice} name=\"{dev.Name}\" BASS v{Bass.Version}");
        }
        catch (Exception ex)
        {
            IsInitialized = false;
            InitError = $"BASS Init error: {ex.Message}";
            Log($"TryInit CRASH: {ex.Message}");
        }
    }

    public void Load(TrackModel track)
    {
        Log($"Load: path={track.FilePath}");
        if (!IsInitialized)
        {
            CurrentTrack = track;
            Length   = track.Duration > TimeSpan.Zero ? track.Duration : TimeSpan.FromSeconds(180);
            Position = TimeSpan.Zero;
            TrackChanged?.Invoke(this, track);
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
            return;
        }

        try
        {
            StopInternal();
            FreeStream();
            CurrentTrack = track;

            _stream = Bass.CreateStream(track.FilePath, 0, 0, BassFlags.Float | BassFlags.Prescan);
            if (_stream == 0)
            {
                _stream = Bass.CreateStream(track.FilePath, 0, 0, BassFlags.Default);
            }
            if (_stream == 0)
            {
                string err = $"BASS CreateStream failed: {Bass.LastError}";
                Log($"Load CRASH: {err}");
                Length   = track.Duration > TimeSpan.Zero ? track.Duration : TimeSpan.FromSeconds(180);
                Position = TimeSpan.Zero;
                TrackChanged?.Invoke(this, track);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
                return;
            }

            var ci = Bass.ChannelGetInfo(_stream);
            Bass.ChannelSetAttribute(_stream, ChannelAttribute.Frequency, ci.Frequency);
            Bass.ChannelSetAttribute(_stream, ChannelAttribute.Volume, Volume);
            Log($"  Stream info: freq={ci.Frequency} ch={ci.Channels} flags={ci.Flags}");

            _endSync = OnStreamEnded;
            Bass.ChannelSetSync(_stream, SyncFlags.End, 0, _endSync);

            long lenBytes = Bass.ChannelGetLength(_stream);
            double lenSecs = Bass.ChannelBytes2Seconds(_stream, lenBytes);
            Length   = lenSecs > 0 ? TimeSpan.FromSeconds(lenSecs) : TimeSpan.FromSeconds(180);
            Position = TimeSpan.Zero;

            Log($"  Load OK: length={Length} freq={ci.Frequency} ch={ci.Channels} stream={_stream}");

            TrackChanged?.Invoke(this, track);
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
        }
        catch (Exception ex)
        {
            Log($"Load CRASH: {ex.Message}");
            Length   = track.Duration > TimeSpan.Zero ? track.Duration : TimeSpan.FromSeconds(180);
            Position = TimeSpan.Zero;
            try
            {
                TrackChanged?.Invoke(this, track);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
            }
            catch { }
        }
    }

    public void Play()
    {
        Log($"Play: init={IsInitialized} stream={_stream} playing={IsPlaying}");
        if (!IsInitialized || _stream == 0) return;
        try
        {
            _playbackEnded = false;
            if (!Bass.ChannelPlay(_stream))
            {
                Log($"Play CRASH: {Bass.LastError}");
                return;
            }
            IsPlaying = true;
            PlaybackStateChanged?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            Log($"Play CRASH: {ex.Message}");
        }
    }

    public void Pause()
    {
        if (!IsInitialized || _stream == 0) return;
        try
        {
            Bass.ChannelPause(_stream);
            IsPlaying = false;
            PlaybackStateChanged?.Invoke(this, false);
        }
        catch (Exception ex)
        {
            Log($"Pause CRASH: {ex.Message}");
        }
    }

    public void Stop()
    {
        if (!IsInitialized) return;
        try
        {
            StopInternal();
            Position = TimeSpan.Zero;
            PlaybackStateChanged?.Invoke(this, false);
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
        }
        catch (Exception ex)
        {
            Log($"Stop CRASH: {ex.Message}");
        }
    }

    public void Seek(TimeSpan position)
    {
        if (!IsInitialized || _stream == 0) return;
        try
        {
            double secs = Math.Clamp(position.TotalSeconds, 0, Length.TotalSeconds);
            long bytes = Bass.ChannelSeconds2Bytes(_stream, secs);
            Bass.ChannelSetPosition(_stream, bytes);
            Position = TimeSpan.FromSeconds(secs);
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
        }
        catch (Exception ex)
        {
            Log($"Seek CRASH: {ex.Message}");
        }
    }

    public void SetVolume(double volume)
    {
        Volume = Math.Clamp(volume, 0.0, 1.0);
        if (_stream != 0)
        {
            try { Bass.ChannelSetAttribute(_stream, ChannelAttribute.Volume, Volume); } catch { }
        }
    }

    public void Tick()
    {
        if (!IsInitialized || _stream == 0 || !IsPlaying) return;
        try
        {
            long posBytes = Bass.ChannelGetPosition(_stream);
            double posSecs = Bass.ChannelBytes2Seconds(_stream, posBytes);
            if (posSecs < 0) return;
            var newPos = TimeSpan.FromSeconds(posSecs);

            if (newPos >= Length && Length > TimeSpan.Zero)
            {
                IsPlaying = false;
                Position = Length;
                PlaybackStateChanged?.Invoke(this, false);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
                try { PlaybackEnded?.Invoke(this, EventArgs.Empty); } catch { }
                return;
            }
            if (Math.Abs((newPos - Position).TotalMilliseconds) > 50)
            {
                Position = newPos;
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
            }
        }
        catch (Exception ex)
        {
            Log($"Tick CRASH: {ex.Message}");
        }
    }

    private void StopInternal()
    {
        if (_stream != 0)
        {
            try { Bass.ChannelStop(_stream); } catch { }
        }
        IsPlaying = false;
    }

    private void FreeStream()
    {
        if (_stream != 0)
        {
            try { Bass.StreamFree(_stream); } catch { }
            _stream = 0;
        }
        _endSync = null;
    }

    private void OnStreamEnded(int handle, int channel, int data, IntPtr user)
    {
        try
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    if (_playbackEnded) return;
                    _playbackEnded = true;
                    if (_stream != 0)
                    {
                        long posBytes = Bass.ChannelGetPosition(_stream);
                        double posSecs = Bass.ChannelBytes2Seconds(_stream, posBytes);
                        if (posSecs > 0) Position = TimeSpan.FromSeconds(posSecs);
                    }
                    IsPlaying = false;
                    PlaybackStateChanged?.Invoke(this, false);
                    PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Length));
                    PlaybackEnded?.Invoke(this, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    Log($"StreamEnded posted CRASH: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Log($"StreamEnded Post CRASH: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopInternal(); } catch { }
        FreeStream();
        try { Bass.Free(); } catch { }
    }

    private static void Log(string msg)
    {
        try { File.AppendAllText(App.LogPath, $"[{DateTime.Now:HH:mm:ss}] [Audio] {msg}\n"); } catch { }
    }
}
