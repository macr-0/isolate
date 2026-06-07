using System;

namespace Isolate.Models;

public sealed class IngestFailureEventArgs : EventArgs
{
    public TrackModel Track  { get; }
    public Exception  Error  { get; }

    public IngestFailureEventArgs(TrackModel track, Exception error)
    {
        Track = track;
        Error = error;
    }
}
