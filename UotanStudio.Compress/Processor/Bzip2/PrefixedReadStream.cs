namespace UotanStudio.Compress.Processor.Bzip2;

internal sealed class PrefixedReadStream : Stream
{
    private readonly byte[] _prefix;
    private readonly Stream _source;
    private int _consumed;
    private bool _disposed;

    /// <summary>
    /// Initializes the replaying stream.
    /// <para>初始化重放流。</para>
    /// </summary>
    /// <param name="prefix">Bytes already consumed from <paramref name="source"/>, replayed first.
    /// <para>已从 <paramref name="source"/> 消费、需先重放的字节。</para></param>
    /// <param name="source">Source positioned immediately after the prefix; it is not closed by this stream.
    /// <para>紧随前缀之后的源；本流不会关闭它。</para></param>
    internal PrefixedReadStream(byte[] prefix, Stream source)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(source);
        _prefix = prefix;
        _source = source;
    }

    /// <inheritdoc/>
    public override bool CanRead => !_disposed;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("A prefixed stream has no known length.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("A prefixed stream has no seekable position.");
        set => throw new NotSupportedException("A prefixed stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, buffer.Length - offset);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return 0;
        }

        var remaining = _prefix.Length - _consumed;
        if (remaining > 0)
        {
            var take = Math.Min(remaining, buffer.Length);
            _prefix.AsSpan(_consumed, take).CopyTo(buffer);
            _consumed += take;
            return take;
        }

        return _source.Read(buffer);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A prefixed stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("A prefixed stream cannot resize.");

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("A prefixed stream is read-only.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }
}