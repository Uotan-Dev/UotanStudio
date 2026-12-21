using System.Buffers;

namespace UotanStudio.Firmware.Formats.HarmonyUpdateBin;

/// <summary>
/// Provides a seekable view over a forward-only stream with a bounded sliding cache. Forward seeks beyond the
/// cached window discard the skipped source bytes instead of buffering them, and a read may span window
/// refills without losing its starting position.
/// <para>通过有界滑动缓存，为前向流提供可定位视图。超出缓存窗口的前向定位会丢弃被跳过的源字节而不是把它们缓冲，
/// 一次读取跨过窗口重填时也不会丢失起始位置。</para>
/// </summary>
internal sealed class ForwardSeekableStream(Stream source, long length, long maximumCacheBytes = 256 * 1024)
    : Stream
{
    private const int CopyBufferBytes = 64 * 1024;

    private readonly Stream _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly MemoryStream _cache = new();
    private readonly byte[] _buffer = ArrayPool<byte>.Shared.Rent(CopyBufferBytes);
    private readonly long _length = length >= 0 ? length : throw new ArgumentOutOfRangeException(nameof(length));
    private readonly long _maximumCacheBytes = maximumCacheBytes > 0 ? maximumCacheBytes : throw new ArgumentOutOfRangeException(nameof(maximumCacheBytes));
    private long _cacheStart;
    private long _sourcePosition;
    private long _position;
    private bool _disposed;

    /// <inheritdoc/>
    public override bool CanRead => !_disposed && _source.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => !_disposed;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => _length;

    /// <inheritdoc/>
    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_position >= _length || buffer.IsEmpty)
        {
            return 0;
        }

        var wanted = (int)Math.Min(buffer.Length, _length - _position);
        var total = 0;
        while (total < wanted)
        {
            if (_position < _cacheStart)
            {
                throw new IOException("The requested position is outside the bounded cache.");
            }

            var cacheEnd = _cacheStart + _cache.Length;
            if (_position < cacheEnd)
            {
                _cache.Position = _position - _cacheStart;
                var take = (int)Math.Min(wanted - total, cacheEnd - _position);
                var read = _cache.Read(buffer.Slice(total, take));
                _position += read;
                total += read;
                continue;
            }

            if (_cache.Length >= _maximumCacheBytes)
            {
                _cache.SetLength(0);
                _cacheStart = _sourcePosition;
            }

            var room = (int)Math.Min(_maximumCacheBytes - _cache.Length, _length - _sourcePosition);
            if (room <= 0)
            {
                throw new IOException("The requested position is outside the bounded cache.");
            }

            var count = _source.Read(_buffer, 0, Math.Min(_buffer.Length, room));
            if (count <= 0)
            {
                throw new EndOfStreamException("The nested update.bin entry ended before the requested range.");
            }

            _cache.Position = _cache.Length;
            _cache.Write(_buffer, 0, count);
            _sourcePosition += count;
        }

        return total;
    }

    /// <inheritdoc/>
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

        var cacheEnd = _cacheStart + _cache.Length;
        if (target > cacheEnd)
        {
            SkipSourceTo(target);
            _cache.SetLength(0);
            _cacheStart = _sourcePosition;
        }

        _position = target;
        return target;
    }

    /// <inheritdoc/>
    public override void Flush() { }

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            ArrayPool<byte>.Shared.Return(_buffer);
            _cache.Dispose();
            _source.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SkipSourceTo(long target)
    {
        while (_sourcePosition < target)
        {
            var wanted = (int)Math.Min(_buffer.Length, target - _sourcePosition);
            var read = _source.Read(_buffer, 0, wanted);
            if (read <= 0)
            {
                throw new EndOfStreamException("The nested update.bin entry ended before the requested range.");
            }

            _sourcePosition += read;
        }
    }
}