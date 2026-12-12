namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// Read-only view that reports end of data after a fixed byte count, used to give a coder the bounded input a declared
/// size describes without copying the bytes.
/// <para>在固定字节数之后报告数据结束的只读视图，用于在不复制字节的前提下，把声明大小所描述的有界输入交给编解码器。</para>
/// </summary>
/// <remarks>
/// Disposing this view leaves the caller's stream open, because the stream is only borrowed for one coding pass.
/// <para>释放该视图不会关闭调用方的流，因为该流只在一趟编解码期间被借用。</para>
/// </remarks>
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
