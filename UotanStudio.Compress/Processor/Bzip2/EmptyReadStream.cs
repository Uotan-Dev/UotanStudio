namespace UotanStudio.Compress.Processor.Bzip2;

/// <summary>
/// Readable stream that ends immediately, used when a payload carries no bzip2 stream to decode.
/// <para>立即结束的可读流，用于载荷中不含可解码 bzip2 流的情形。</para>
/// </summary>
/// <remarks>
/// An empty payload is a valid no-op for the facade: it produces zero decoded bytes rather than a format error, which
/// matches the previous codec's behaviour on zero-length input.
/// <para>对门面而言空载荷是合法的空操作：产生零个解码字节，不报告格式错误。</para>
/// </remarks>
internal sealed class EmptyReadStream : Stream
{
    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => 0;

    /// <inheritdoc/>
    public override long Position
    {
        get => 0;
        set => throw new NotSupportedException("An empty stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => 0;

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer) => 0;

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An empty stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("An empty stream cannot resize.");

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("An empty stream is read-only.");
}