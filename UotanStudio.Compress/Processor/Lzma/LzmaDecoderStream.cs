namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// LZMA decode stream over the managed LZMA codec decoder, in the shape vendor containers need: LZMA1 whose five coder
/// property bytes the container stores outside the payload, with the encoded and decoded sizes supplied by the caller.
/// <para>LZMA 解码流，基于托管 LZMA 编解码器托管解码器，采用厂商容器需要的形态：LZMA1 的 5 字节编码器属性由容器存放在载荷之外，
/// 编码与解码长度由调用方给出。</para>
/// </summary>
/// <remarks>
/// The managed LZMA1 coder is internal to the managed LZMA codec, which exposes the LZMA-alone framing instead. This type
/// therefore replays a synthetic eight-byte size field in front of the caller's bounded payload, so the managed reader
/// sees exactly the framing it accepts without copying those bytes.
/// The caller keeps its own validation: it declares the encoded and decoded lengths, bounds the input itself and checks
/// afterwards that the payload was consumed to its last byte. This type reports a decode failure from the reader rather
/// than deciding what a short read means.
/// <para>托管 LZMA1 编码器在托管 LZMA 编解码器中是 internal，对外公开的是 LZMA-alone 封装。因此本类型在调用方的有界载荷
/// 之前重放一个合成的 8 字节大小字段，使托管读取器看到它确实接受的封装，且不复制这些字节。
/// 校验仍由调用方掌握：它声明编码与解码长度、自行界定输入，并在事后检查载荷是否被读到最后一个字节。本类型只把读取器的
/// 解码失败上报出去，不判定读取不足意味着什么。</para>
/// </remarks>
public sealed class LzmaDecoderStream : Stream
{
    private readonly LzmaNet.LzmaAloneDecompressStream _coder;

    /// <summary>
    /// Creates an LZMA1 decode stream over a payload whose sizes are already known.
    /// <para>在大小已知的 LZMA1 载荷上创建解码流。</para>
    /// </summary>
    /// <param name="coderProperties">The five coder-properties byte stored outside the payload: the lc/lp/pb packing in the first byte and the
    /// little-endian dictionary size that follows.
    /// <para>存于载荷之外的 5 字节编码器属性：首字节的 lc/lp/pb 打包，随后是小端字典大小。</para></param>
    /// <param name="input">Stream positioned at the first encoded byte and left open; the payload follows the properties the caller
    /// already consumed.
    /// <para>定位在首个编码字节处的流，调用后保持打开；调用方已消费属性字节，其后续即载荷。</para></param>
    /// <param name="compressedSize">Encoded byte count the caller declared, which bounds how much of <paramref name="input"/> the engine
    /// consumes.
    /// <para>调用方声明的编码字节数，用于限定引擎从 <paramref name="input"/> 消耗多少内容。</para></param>
    /// <param name="decompressedSize">Plaintext byte count the caller declared, which is the exact length the engine decodes to.
    /// <para>调用方声明的明文字节数，即引擎要解码到的精确长度。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="coderProperties"/> or <paramref name="input"/> is <see langword="null"/>. <para><paramref name="coderProperties"/> 或 <paramref name="input"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="compressedSize"/> or <paramref name="decompressedSize"/> is negative.
    /// <para><paramref name="compressedSize"/> 或 <paramref name="decompressedSize"/> 为负数。</para></exception>
    public LzmaDecoderStream(byte[] coderProperties, Stream input, long compressedSize, long decompressedSize)
    {
        ArgumentNullException.ThrowIfNull(coderProperties);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfNegative(compressedSize);
        ArgumentOutOfRangeException.ThrowIfNegative(decompressedSize);

        _coder = new LzmaNet.LzmaAloneDecompressStream(
            new PrefixingStream(coderProperties, compressedSize, decompressedSize, input),
            null,
            leaveOpen: true);
    }

    /// <summary>
    /// Creates a decode stream for an LZMA2 payload whose framing is carried by the payload itself.
    /// <para>为封装由载荷自身携带的 LZMA2 数据创建解码流。</para>
    /// </summary>
    /// <param name="dictionaryProperties">The single dictionary-size byte an LZMA2 stream declares, which selects the
    /// chunked framing; the array is forwarded verbatim, so its length is what the engine reads.
    /// <para>LZMA2 流声明的单个字典大小字节，用于选择分块封装；该数组原样转发，因此引擎读取的就是它的长度。</para></param>
    /// <param name="input">Stream positioned at the first payload byte and left open.
    /// <para>定位在首个载荷字节处的流，调用后保持打开。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="dictionaryProperties"/> or <paramref name="input"/> is
    /// <see langword="null"/>.
    /// <para><paramref name="dictionaryProperties"/> 或 <paramref name="input"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">Always. The chunked LZMA2 framing has no public entry point in the managed LZMA codec: its
    /// decoder is internal, and none of the exported readers accepts a raw LZMA2 chunk stream. An LZMA2 payload therefore
    /// cannot be decoded through this library any more.
    /// <para>始终抛出。分块的 LZMA2 封装在托管 LZMA 编解码器中没有公开入口：其解码器是 internal，且已导出的读取器都不接受原始
    /// LZMA2 分块流。因此这类载荷已无法再经本库解码。</para></exception>
    public LzmaDecoderStream(byte[] dictionaryProperties, Stream input)
    {
        ArgumentNullException.ThrowIfNull(dictionaryProperties);
        ArgumentNullException.ThrowIfNull(input);

        throw new NotSupportedException(
            "Decoding a raw LZMA2 chunk stream is not supported: the managed LZMA codec exposes no public LZMA2 decoder, "
            + "and its legacy, XZ and MicroLZMA readers all reject LZMA2 framing.");
    }

    /// <inheritdoc/>
    public override bool CanRead => _coder.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("An LZMA decoder stream has no known length.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("An LZMA decoder stream has no seekable position.");
        set => throw new NotSupportedException("An LZMA decoder stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => _coder.Read(buffer, offset, count);

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer) => _coder.Read(buffer);

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("An LZMA decoder stream is read-only.");

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An LZMA decoder stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("An LZMA decoder stream cannot resize.");

    /// <summary>
    /// Releases the decoder and its buffers, leaving the input stream the caller owns open.
    /// <para>释放解码器及其缓冲区，调用方拥有的输入流保持打开。</para>
    /// </summary>
    /// <param name="disposing">Set by <see cref="Stream.Dispose()"/> when the instance is released deliberately rather than finalized.
    /// <para>由 <see cref="Stream.Dispose()"/> 在实例被主动释放（而非由终结器回收）时设置。</para></param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _coder.Dispose();
        }

        base.Dispose(disposing);
    }
}