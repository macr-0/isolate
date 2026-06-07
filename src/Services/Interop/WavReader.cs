using System;
using System.IO;
using System.Text;

namespace Isolate.Services.Interop;

public sealed class WavInfo : IPcmSource
{
    public string SourcePath    { get; init; } = string.Empty;
    public int    Channels      { get; init; }
    public int    SampleRate    { get; init; }
    public int    BitsPerSample { get; init; }
    public long   SampleCount   { get; init; }
    public Stream PcmStream     { get; init; } = Stream.Null;

    private bool _disposed;

    public TimeSpan Duration =>
        SampleRate <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)SampleCount / SampleRate);

    public int[] ReadFrames(int maxFrames)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(WavInfo));
        if (maxFrames <= 0) return Array.Empty<int>();

        int channels       = Channels;
        int bits           = BitsPerSample;
        int bytesPerSample = bits / 8;
        int frames         = (int)Math.Min(maxFrames, SampleCount);
        if (frames <= 0) return Array.Empty<int>();

        int totalSamples = frames * channels;
        var raw = new byte[totalSamples * bytesPerSample];
        int bytesRead = PcmStream.Read(raw, 0, raw.Length);
        int actualFrames = bytesRead / (bytesPerSample * channels);
        if (actualFrames <= 0) return Array.Empty<int>();

        var output = new int[actualFrames * channels];

        for (int i = 0; i < actualFrames * channels; i++)
        {
            int byteIndex = i * bytesPerSample;
            output[i] = bits switch
            {
                16 => (short)(raw[byteIndex] | (raw[byteIndex + 1] << 8)),
                24 => SignExtend24(raw[byteIndex] | (raw[byteIndex + 1] << 8) | (raw[byteIndex + 2] << 16)),
                32 => BitConverter.ToInt32(raw, byteIndex),
                _  => throw new NotSupportedException($"Bit depth {bits} is not supported."),
            };
        }

        return output;
    }

    private static int SignExtend24(int value)
    {
        if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000);
        return value;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PcmStream?.Dispose();
    }
}

public static class WavReader
{
    public static WavInfo Open(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("WAV file not found.", path);

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);

        var header = new byte[12];
        if (fs.Read(header, 0, 12) != 12)
            throw new InvalidDataException("WAV file too small to contain a header.");

        if (header[0] != (byte)'R' || header[1] != (byte)'I' ||
            header[2] != (byte)'F' || header[3] != (byte)'F')
            throw new InvalidDataException("Not a RIFF file.");

        if (header[8]  != (byte)'W' || header[9]  != (byte)'A' ||
            header[10] != (byte)'V' || header[11] != (byte)'E')
            throw new InvalidDataException("Not a WAVE file.");

        int  channels = 0, sampleRate = 0, bitsPerSample = 0;
        long dataOffset = -1, dataLength = 0;
        bool haveFmt = false;

        var chunkHeader = new byte[8];
        while (true)
        {
            int read = fs.Read(chunkHeader, 0, 8);
            if (read < 8) break;

            int size = BitConverter.ToInt32(chunkHeader, 4);
            long chunkDataStart = fs.Position;
            string id = Encoding.ASCII.GetString(chunkHeader, 0, 4);

            if (id == "fmt ")
            {
                var fmt = new byte[16];
                if (fs.Read(fmt, 0, 16) != 16)
                    throw new InvalidDataException("Truncated 'fmt ' chunk.");

                int audioFormat = BitConverter.ToInt16(fmt, 0);
                channels       = BitConverter.ToInt16(fmt, 2);
                sampleRate     = BitConverter.ToInt32(fmt, 4);
                bitsPerSample  = BitConverter.ToInt16(fmt, 14);

                if (audioFormat != 1)
                    throw new NotSupportedException($"WAV audio format {audioFormat} is not PCM.");

                haveFmt = true;
                fs.Position = chunkDataStart + size;
            }
            else if (id == "data")
            {
                dataOffset = chunkDataStart;
                dataLength = size;
                break;
            }
            else
            {
                fs.Position = chunkDataStart + size;
            }

            if (fs.Position % 2 == 1) fs.Position++;
        }

        if (!haveFmt)
            throw new InvalidDataException("WAV file is missing a 'fmt ' chunk.");

        if (dataOffset < 0)
            throw new InvalidDataException("WAV file is missing a 'data' chunk.");

        int bytesPerFrame = channels * (bitsPerSample / 8);
        if (bytesPerFrame <= 0)
            throw new InvalidDataException("Invalid channel/bit configuration.");

        long sampleCount = dataLength / bytesPerFrame;

        var pcm = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        pcm.Seek(dataOffset, SeekOrigin.Begin);
        var limited = new BoundedStream(pcm, dataLength);

        return new WavInfo
        {
            SourcePath    = path,
            Channels      = channels,
            SampleRate    = sampleRate,
            BitsPerSample = bitsPerSample,
            SampleCount   = sampleCount,
            PcmStream     = limited,
        };
    }
}
