using System.Buffers;

namespace UotanStudio.Firmware.VendorFirmware.HarmonyOS;

/// <summary>
/// Provides a seekable view over a forward-only stream with a bounded sliding cache.
/// <para>通过有界滑动缓存，为前向流提供可定位视图。</para>
/// </summary>
internal sealed class ForwardSeekableStream(Stream source, long length, long maximumCacheBytes = HarmonyUpdateBinReader.MaximumMetadataLength)
    : Stream
{
    private readonly Stream _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly MemoryStream _cache = new();
    private readonly long _length = length >= 0 ? length : throw new ArgumentOutOfRangeException(nameof(length));
    private readonly long _maximumCacheBytes = maximumCacheBytes > 0 ? maximumCacheBytes : throw new ArgumentOutOfRangeException(nameof(maximumCacheBytes));
    private long _cacheStart;
    private long _sourcePosition;
    private long _position;
    private bool _disposed;

    public override bool CanRead => !_disposed && _source.CanRead;
    public override bool CanSeek => !_disposed;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_position >= _length || buffer.IsEmpty)
        {
            return 0;
        }

        var wanted = (int)Math.Min(buffer.Length, _length - _position);
        EnsureCached(checked(_position + wanted));
        if (_position < _cacheStart)
        {
            throw new IOException("The requested position is outside the bounded cache.");
        }

        _cache.Position = _position - _cacheStart;
        var read = _cache.Read(buffer[..wanted]);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(_position + offset),
            SeekOrigin.End => checked(_length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        if (target < 0 || target > _length)
        {
            throw new IOException("The requested position is outside the stream.");
        }
        if (target < _cacheStart)
        {
            throw new IOException("The requested position is outside the bounded cache.");
        }
        if (target > _cacheStart + _cache.Length)
        {
            EnsureCached(target);
        }

        _position = target;
        return target;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _cache.Dispose();
            _source.Dispose();
        }
        base.Dispose(disposing);
    }

    private void EnsureCached(long required)
    {
        if (required <= _cacheStart + _cache.Length)
        {
            return;
        }
        if (_position < _cacheStart)
        {
            throw new IOException("The requested position is outside the bounded cache.");
        }

        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (_sourcePosition < required)
            {
                if (_cache.Length >= _maximumCacheBytes)
                {
                    _cache.SetLength(0);
                    _cacheStart = _sourcePosition;
                }

                var remainingCache = _maximumCacheBytes - _cache.Length;
                var wanted = (int)Math.Min(buffer.Length, Math.Min(required - _sourcePosition, remainingCache));
                if (wanted <= 0)
                {
                    continue;
                }

                var read = _source.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    throw new EndOfStreamException("The nested update.bin entry ended before the requested range.");
                }
                _cache.Position = _cache.Length;
                _cache.Write(buffer, 0, read);
                _sourcePosition += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}