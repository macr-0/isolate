using System;
using System.IO;
using System.Text;

namespace Isolate.Services.Interop;

public sealed class AiffInfo : IPcmSource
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
        if (_disposed) throw new ObjectDisposedException(nameof(AiffInfo));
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
                16 => (short)ReadBigEndianUInt16(raw, byteIndex),
                24 => SignExtend24(ReadBigEndianUInt24(raw, byteIndex)),
                32 => ReadBigEndianInt32(raw, byteIndex),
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

    private static ushort ReadBigEndianUInt16(byte[] b, int o) =>
        (ushort)((b[o] << 8) | b[o + 1]);

    private static int ReadBigEndianUInt24(byte[] b, int o) =>
        (b[o] << 16) | (b[o + 1] << 8) | b[o + 2];

    private static int ReadBigEndianInt32(byte[] b, int o) =>
        (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PcmStream?.Dispose();
    }
}

public static class AiffReader
{
    public static AiffInfo Open(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("AIFF file not found.", path);

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);

        var form = new byte[12];
        if (fs.Read(form, 0, 12) != 12)
            throw new InvalidDataException("AIFF file too small to contain a FORM header.");

        if (form[0] != (byte)'F' || form[1] != (byte)'O' ||
            form[2] != (byte)'R' || form[3] != (byte)'M')
            throw new InvalidDataException("Not a FORM file.");

        string formType = Encoding.ASCII.GetString(form, 8, 4);
        if (formType != "AIFF" && formType != "AIFC")
            throw new InvalidDataException($"Not an AIFF file (form type '{formType}').");

        int  channels = 0, sampleRate = 0, bitsPerSample = 0;
        long dataOffset = -1, dataLength = 0;
        bool haveComm = false;

        var chunkHeader = new byte[8];
        while (true)
        {
            int read = fs.Read(chunkHeader, 0, 8);
            if (read < 8) break;

            int size = ReadBigEndianInt32(chunkHeader, 4);
            long chunkDataStart = fs.Position;
            string id = Encoding.ASCII.GetString(chunkHeader, 0, 4);

            if (id == "COMM")
            {
                var comm = new byte[18];
                if (fs.Read(comm, 0, 18) != 18)
                    throw new InvalidDataException("Truncated 'COMM' chunk.");

                channels       = ReadBigEndianInt16(comm, 0);
                bitsPerSample  = ReadBigEndianInt16(comm, 6);
                sampleRate     = (int)ReadExtended(comm, 8);

                haveComm = true;
                fs.Position = chunkDataStart + size;
            }
            else if (id == "SSND")
            {
                var ssnd = new byte[8];
                if (fs.Read(ssnd, 0, 8) != 8)
                    throw new InvalidDataException("Truncated 'SSND' chunk.");

                uint offset = ReadBigEndianUInt32(ssnd, 0);
                uint blockSize = ReadBigEndianUInt32(ssnd, 4);

                long ssndDataStart = fs.Position;
                long ssndDataEnd   = chunkDataStart + size;

                dataOffset = ssndDataStart + offset;
                dataLength = ssndDataEnd - dataOffset;

                break;
            }
            else
            {
                fs.Position = chunkDataStart + size;
            }

            if (fs.Position % 2 == 1) fs.Position++;
        }

        if (!haveComm)
            throw new InvalidDataException("AIFF file is missing a 'COMM' chunk.");

        if (dataOffset < 0)
            throw new InvalidDataException("AIFF file is missing a 'SSND' chunk.");

        int bytesPerFrame = channels * (bitsPerSample / 8);
        if (bytesPerFrame <= 0)
            throw new InvalidDataException("Invalid channel/bit configuration.");

        long actualSampleCount = dataLength / bytesPerFrame;

        var pcm = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        pcm.Seek(dataOffset, SeekOrigin.Begin);
        var limited = new BoundedStream(pcm, dataLength);

        return new AiffInfo
        {
            SourcePath    = path,
            Channels      = channels,
            SampleRate    = sampleRate,
            BitsPerSample = bitsPerSample,
            SampleCount   = actualSampleCount,
            PcmStream     = limited,
        };
    }

    private static int    ReadBigEndianInt16 (byte[] b, int o) => (short)((b[o] << 8) | b[o + 1]);
    private static ushort ReadBigEndianUInt16(byte[] b, int o) => (ushort)((b[o] << 8) | b[o + 1]);
    private static int    ReadBigEndianInt32 (byte[] b, int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
    private static uint   ReadBigEndianUInt32(byte[] b, int o) => (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);

    private static double ReadExtended(byte[] b, int o)
    {
        ushort exponent = ReadBigEndianUInt16(b, o);
        ulong  mantissa = ((ulong)ReadBigEndianUInt32(b, o + 2) << 32) | ReadBigEndianUInt32(b, o + 6);

        if (exponent == 0 && mantissa == 0) return 0.0;

        int sign = (exponent & 0x8000) != 0 ? -1 : 1;
        int expValue = exponent & 0x7FFF;

        return sign * (mantissa / Math.Pow(2, 63)) * Math.Pow(2, expValue - 16383);
    }
}
