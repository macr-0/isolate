using System;

namespace Isolate.Models;

public sealed class PlaybackPositionEventArgs : EventArgs
{
    public TimeSpan Position { get; }
    public TimeSpan Length   { get; }

    public PlaybackPositionEventArgs(TimeSpan position, TimeSpan length)
    {
        Position = position;
        Length   = length;
    }
}
