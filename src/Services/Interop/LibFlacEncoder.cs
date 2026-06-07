using System;
using System.IO;
using System.Runtime.InteropServices;
using Isolate.Models;

namespace Isolate.Services.Interop;

public static class LibFlacEncoder
{
    private const string LibFlac = "libFLAC.dll";

    private const int FLAC__INIT_STATUS_OK = 0;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ProgressCallback(IntPtr encoder, ulong bytes, ulong samples, uint frames, IntPtr client);

    public static void Encode(
        IPcmSource               source,
        string                   flacPath,
        Action<EncoderProgress>? onProgress = null)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (string.IsNullOrEmpty(flacPath)) throw new ArgumentException("flacPath is required.", nameof(flacPath));

        if (!File.Exists(LibFlac) && !TryLocateLibFlac())
            throw new DllNotFoundException(
                $"libFLAC.dll not found on PATH. Install libFLAC or place {LibFlac} next to the executable.");

        IntPtr encoder = NativeMethods.FLAC__stream_encoder_new();
        if (encoder == IntPtr.Zero)
            throw new InvalidOperationException("FLAC__stream_encoder_new returned null.");

        ProgressCallback? callback = null;
        try
        {
            CheckOk(NativeMethods.FLAC__stream_encoder_set_verify          (encoder, 0),                          nameof(NativeMethods.FLAC__stream_encoder_set_verify));
            CheckOk(NativeMethods.FLAC__stream_encoder_set_channels       (encoder, (uint)source.Channels),      nameof(NativeMethods.FLAC__stream_encoder_set_channels));
            CheckOk(NativeMethods.FLAC__stream_encoder_set_bits_per_sample(encoder, (uint)source.BitsPerSample), nameof(NativeMethods.FLAC__stream_encoder_set_bits_per_sample));
            CheckOk(NativeMethods.FLAC__stream_encoder_set_sample_rate    (encoder, (uint)source.SampleRate),    nameof(NativeMethods.FLAC__stream_encoder_set_sample_rate));
            CheckOk(NativeMethods.FLAC__stream_encoder_set_compression_level(encoder, 5),                        nameof(NativeMethods.FLAC__stream_encoder_set_compression_level));


            if (onProgress is not null)
            {
                long totalSamples = source.SampleCount * source.Channels;
                string sourcePath = source.SourcePath;
                callback = (_, __, samples, ___, ____) =>
                {
                    onProgress(EncoderProgress.Create(sourcePath, totalSamples, (long)samples));
                };
            }

            int initStatus = NativeMethods.FLAC__stream_encoder_init_file(
                encoder,
                flacPath,
                callback is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(callback),
                IntPtr.Zero);

            if (initStatus != FLAC__INIT_STATUS_OK)
                throw new InvalidOperationException($"FLAC__stream_encoder_init_file failed with status {initStatus}.");

            const int framesPerChunk = 4096;
            int[]? buffer;
            while ((buffer = source.ReadFrames(framesPerChunk)).Length > 0)
            {
                uint frames = (uint)(buffer.Length / source.Channels);
                CheckOk(NativeMethods.FLAC__stream_encoder_process_interleaved(encoder, buffer, frames),
                    nameof(NativeMethods.FLAC__stream_encoder_process_interleaved));
            }

            CheckOk(NativeMethods.FLAC__stream_encoder_finish(encoder),
                nameof(NativeMethods.FLAC__stream_encoder_finish));
        }
        finally
        {
            // Keep the callback delegate alive until the encoder is fully done
            // (including finish). If collected earlier, libFLAC's unmanaged
            // function pointer would point to freed memory.
            GC.KeepAlive(callback);
            NativeMethods.FLAC__stream_encoder_delete(encoder);
        }
    }

    private static bool TryLocateLibFlac()
    {
        string? path = Path.GetDirectoryName(typeof(LibFlacEncoder).Assembly.Location);
        if (path is not null && File.Exists(Path.Combine(path, LibFlac))) return true;

        string? envPath = Environment.GetEnvironmentVariable("PATH");
        if (envPath is null) return false;

        foreach (var dir in envPath.Split(Path.PathSeparator))
        {
            if (File.Exists(Path.Combine(dir, LibFlac))) return true;
        }
        return false;
    }

    private static void CheckOk(int result, string op)
    {
        if (result == 0) throw new InvalidOperationException($"FLAC encoder call '{op}' returned false.");
    }

    private static class NativeMethods
    {
        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr FLAC__stream_encoder_new();

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern void FLAC__stream_encoder_delete(IntPtr encoder);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_set_verify(IntPtr encoder, int value);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_set_channels(IntPtr encoder, uint value);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_set_bits_per_sample(IntPtr encoder, uint value);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_set_sample_rate(IntPtr encoder, uint value);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_set_compression_level(IntPtr encoder, uint value);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_init_file(IntPtr encoder, [MarshalAs(UnmanagedType.LPStr)] string filename, IntPtr progress_callback, IntPtr client_data);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_process_interleaved(IntPtr encoder, int[] buffer, uint samples);

        [DllImport(LibFlac, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FLAC__stream_encoder_finish(IntPtr encoder);
    }
}
