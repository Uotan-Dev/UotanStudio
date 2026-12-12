using System.Buffers.Binary;

namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// Read-only stream that replays a legacy LZMA-alone header and then yields exactly the declared number of payload
/// bytes from the caller's own stream, so the managed reader receives framing it accepts without the payload being
/// copied and without reading past its declared extent.
/// <para>只读流，先重放一段 legacy LZMA-alone 头部，随后从调用方自己的流中精确产出声明数量的载荷字节，
/// 使托管读取器收到它接受的封装，既不复制载荷，也不读到声明边界之外。</para>
/// </summary>
/// <remarks>
/// The five property bytes come from the container that stored them beside the payload; only the eight-byte plaintext
/// size field is synthesised, because the managed reader decodes exactly the length that field declares.
/// Disposing this stream leaves the caller's source open, since the source belongs to the caller for the whole decode.
/// <para>5 个属性字节来自容器存放在载荷旁的那一份；只有 8 字节明文字段是合成的，因为托管读取器恰好解码该字段声明的长度。
/// 释放本流不会关闭调用方的源，因为源在整个解码期间都属于调用方。</para>
/// </remarks>
internal sealed class PrefixingStream : Stream
{
    /// <summary>Length of the legacy header this stream replays: five property bytes plus the eight-byte size.
    /// <para>本流重放的 legacy 头部长度：5 个属性字节加 8 字节大小。</para></summary>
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
