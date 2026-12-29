namespace UotanStudio.Compress.Processor.Lzma;

internal sealed class BoundedReadStream : Stream
{
    private readonly Stream _inner;

    private readonly long _limit;

    private long _read;

    /// <summary>Wraps the stream so it yields at most the given number of bytes.
    /// <para>包装该流，使其最多产出给定数量的字节。</para></summary>
    /// <param name="inner">Stream the bytes come from; it is not owned by this view.
    /// <para>提供字节的流；本视图不拥有它。</para></param>
    /// <param name="limit">Byte count after which this view reports end of data.
    /// <para>本视图报告数据结束的字节数。</para></param>
    public BoundedReadStream(Stream inner, long limit)
    {
        _inner = inner;
        _limit = limit;
    }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => _limit;

    /// <inheritdoc/>
    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        var remaining = _limit - _read;
        if (remaining <= 0)
        {
            return 0;
        }

        var wanted = (int)Math.Min(buffer.Length, remaining);
        var read = _inner.Read(buffer[..wanted]);
        _read += read;
        return read;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}