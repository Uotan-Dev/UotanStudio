namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// Read-only stream that replays a small header and then continues with an underlying source, so a caller can hand a
/// managed decoder the framing it expects without copying the payload.
/// <para>只读流，先重放一小段头部，随后续接底层源，使调用方无需复制载荷就能把托管解码器需要的封装交给它。</para>
/// </summary>
/// <remarks>
/// Disposing this stream leaves the underlying source open, because the source belongs to the caller for the whole
/// decode. This is the Bzip2 prefixed-stream idea kept local to the LZMA folder so the two processors stay independent.
/// <para>释放本流不会关闭底层源，因为源在整个解码期间都属于调用方。这是 Bzip2 前缀流思路在 LZMA 目录内的本地副本，
/// 以使两个处理器保持互不引用。</para>
/// </remarks>
internal sealed class PrefixedSourceStream : Stream
{
    private readonly byte[] _prefix;
    private readonly Stream _source;
    private int _consumed;
    private bool _disposed;

    /// <summary>Initializes the replaying stream.
    /// <para>初始化重放流。</para></summary>
    /// <param name="prefix">Bytes emitted before the source. <para>在源之前发出的字节。</para></param>
    /// <param name="source">Source positioned immediately after the prefix; it is not closed by this stream.
    /// <para>紧随前缀之后的源；本流不会关闭它。</para></param>
    internal PrefixedSourceStream(byte[] prefix, Stream source)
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
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (buffer.Length - offset < count)
        {
            throw new ArgumentException("The offset and count exceed the buffer length.", nameof(count));
        }

        var copied = 0;
        if (_consumed < _prefix.Length)
        {
            copied = Math.Min(count, _prefix.Length - _consumed);
            Array.Copy(_prefix, _consumed, buffer, offset, copied);
            _consumed += copied;
            if (copied == count)
            {
                return copied;
            }
        }

        return copied + _source.Read(buffer, offset + copied, count - copied);
    }

    /// <inheritdoc/>
    public override void Flush()
    {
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
