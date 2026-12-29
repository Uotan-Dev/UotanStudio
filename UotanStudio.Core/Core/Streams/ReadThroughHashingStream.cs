using UotanStudio.Hash.Digests;

namespace UotanStudio.Core.Streams;

internal sealed class ReadThroughHashingStream : Stream
{
    private readonly Stream inner;
    private readonly bool leaveOpen;
    private readonly DigestAccumulator hash = Sha256.CreateAccumulator();
    private readonly Action<int>? bytesRead;
    private bool disposed;
    private string? digestHex;

    /// <summary>
    /// Wraps a readable stream so its bytes are digested as they pass through.
    /// <para>包装可读流，使其字节在通过时被计入摘要。</para>
    /// </summary>
    /// <param name="inner">Readable stream whose bytes are digested.
    /// <para>其字节会被计入摘要的可读流。</para></param>
    /// <param name="leaveOpen">When <see langword="true"/>, disposing this wrapper leaves
    /// <paramref name="inner"/> open. <para>为 <see langword="true"/> 时，释放本包装器后 <paramref name="inner"/>
    /// 仍保持打开。</para></param>
    /// <param name="bytesRead">Optional sink receiving every byte count returned to the caller; may be
    /// <see langword="null"/>. <para>可选回调，接收每个交给调用方的字节数；可为 <see langword="null"/>。</para></param>
    internal ReadThroughHashingStream(Stream inner, bool leaveOpen, Action<int>? bytesRead = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (!inner.CanRead)
        {
            throw new ArgumentException("The stream must be readable.", nameof(inner));
        }
        this.inner = inner;
        this.leaveOpen = leaveOpen;
        this.bytesRead = bytesRead;
    }

    internal string DigestHex => digestHex ??= Convert.ToHexStringLower(hash.GetCurrentHash());

    /// <inheritdoc/>
    public override bool CanRead => !disposed;

    /// <inheritdoc/>
    public override bool CanSeek => !disposed && inner.CanSeek;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => inner.Length;

    /// <inheritdoc/>
    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count), buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer) => Count(inner.Read(buffer), buffer);

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), buffer.Span);

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    /// <inheritdoc/>
    public override void Flush() => inner.Flush();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>
    /// Appends the bytes the inner stream returned and forwards the byte count to the sink.
    /// <para>把底层流返回的字节追加进摘要，并把字节数转发给回调。</para>
    /// </summary>
    /// <param name="read">Byte count returned by the inner stream.
    /// <para>底层流返回的字节数。</para></param>
    /// <param name="buffer">Buffer the bytes were stored in.
    /// <para>存放这些字节的缓冲区。</para></param>
    /// <returns>The same count, so the wrapper stays transparent.
    /// <para>同一个字节数，使包装器保持透明。</para></returns>
    private int Count(int read, ReadOnlySpan<byte> buffer)
    {
        if (read > 0)
        {
            hash.Append(buffer[..read]);
            bytesRead?.Invoke(read);
        }
        return read;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (!disposed && disposing)
        {
            digestHex ??= Convert.ToHexStringLower(hash.GetCurrentHash());
            hash.Dispose();
            if (!leaveOpen)
            {
                inner.Dispose();
            }
            disposed = true;
        }
        base.Dispose(disposing);
    }
}