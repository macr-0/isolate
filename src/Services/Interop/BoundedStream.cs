using System;
using System.IO;

namespace Isolate.Services.Interop;

public sealed class BoundedStream : Stream
{
    private readonly Stream _inner;
    private readonly long   _max;
    private long _read;
    private bool  _disposed;

    public BoundedStream(Stream inner, long max)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _max   = max;
    }

    public override bool CanRead  => true;
    public override bool CanSeek  => false;
    public override bool CanWrite => false;
    public override long Length   => _max;
    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(BoundedStream));
        long remaining = _max - _read;
        if (remaining <= 0) return 0;
        int toRead = (int)Math.Min(count, remaining);
        int read = _inner.Read(buffer, offset, toRead);
        _read += read;
        return read;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing) _inner.Dispose();
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin)     => throw new NotSupportedException();
    public override void SetLength(long value)                   => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
