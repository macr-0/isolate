using System;

namespace Isolate.Models;

public sealed class EncoderResult
{
    public required TrackModel Track       { get; init; }
    public required TimeSpan   Elapsed     { get; init; }
    public required string     OutputPath  { get; init; }
    public required long       OutputBytes { get; init; }
}
