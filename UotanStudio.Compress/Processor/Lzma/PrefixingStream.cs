using System.Buffers.Binary;

namespace UotanStudio.Compress.Processor.Lzma;

internal sealed class PrefixingStream : Stream
{
    private const int HeaderLength = 5 + 8;

    private readonly byte[] _header = new byte[HeaderLength];
    private readonly Stream _source;
    private long _payloadRemaining;
    private int _headerPosition;
    private bool _disposed;

    /// <summary>
    /// Initializes the replaying stream.
    /// <para>初始化重放流。</para>
    /// </summary>
    /// <param name="coderProperties">The five property bytes the container recorded beside the payload.
    /// <para>容器存放在载荷旁的 5 个属性字节。</para></param>
    /// <param name="compressedSize">Declared encoded byte count, which bounds how much of the source is read.
    /// <para>声明的编码字节数，用于界定从源读取多少内容。</para></param>
    /// <param name="decompressedSize">Declared plaintext byte count written into the synthesised size field.
    /// <para>写入合成大小字段的声明明文字节数。</para></param>
    /// <param name="source">Payload stream positioned at its first encoded byte; it is not closed by this stream.
    /// <para>定位在首个编码字节处的载荷流；本流不会关闭它。</para></param>
    internal PrefixingStream(byte[] coderProperties, long compressedSize, long decompressedSize, Stream source)
    {
        ArgumentNullException.ThrowIfNull(coderProperties);
        ArgumentNullException.ThrowIfNull(source);

        var propertyBytes = Math.Min(coderProperties.Length, 5);
        Array.Copy(coderProperties, _header, propertyBytes);
        BinaryPrimitives.WriteInt64LittleEndian(_header.AsSpan(5), decompressedSize);

        _source = source;
        _payloadRemaining = compressedSize;
    }

    /// <inheritdoc/>
    public override bool CanRead => !_disposed;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("A prefixing stream has no known length.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("A prefixing stream has no seekable position.");
        set => throw new NotSupportedException("A prefixing stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        var copied = 0;
        if (_headerPosition < HeaderLength)
        {
            copied = Math.Min(buffer.Length, HeaderLength - _headerPosition);
            _header.AsSpan(_headerPosition, copied).CopyTo(buffer);
            _headerPosition += copied;
            if (copied == buffer.Length)
            {
                return copied;
            }
        }

        var wanted = (int)Math.Min(buffer.Length - copied, _payloadRemaining);
        if (wanted <= 0)
        {
            return copied;
        }

        var read = _source.Read(buffer.Slice(copied, wanted));
        _payloadRemaining -= read;
        return copied + read;
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A prefixing stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("A prefixing stream cannot resize.");

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("A prefixing stream is read-only.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }
}