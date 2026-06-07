using System;

namespace Isolate.Services.Interop;

public interface IPcmSource : IDisposable
{
    string   SourcePath    { get; }
    int      Channels      { get; }
    int      SampleRate    { get; }
    int      BitsPerSample { get; }
    long     SampleCount   { get; }

    TimeSpan Duration =>
        SampleRate <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)SampleCount / SampleRate);

    int[] ReadFrames(int maxFrames);
}
