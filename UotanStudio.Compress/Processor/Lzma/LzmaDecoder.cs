using System.Buffers.Binary;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.IO;

namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// LZMA1 decoder over the managed LZMA codec engine, seeded with the coder-properties byte a format recorded instead of a
/// container header it reads back, and framed by nothing beyond the sizes the caller declares.
/// <para>LZMA1 解码器，基于托管 LZMA 编解码器托管引擎，以格式记录的编码器属性字节初始化（而不是从容器头读回），
/// 除调用方声明的大小之外不做任何封装。</para>
/// </summary>
/// <remarks>
/// the managed LZMA codec keeps its raw LZMA1 coder internal and exposes the <c>.lzma</c> LZMA-alone framing instead, whose payload is
/// exactly a plain LZMA1 range-coded stream preceded by five property bytes and an eight-byte size. This type therefore
/// decodes by presenting that framing to <c>LzmaAloneDecompressStream</c>: the recorded property bytes, the size the
/// caller declares, then the payload. Nothing is copied; a replaying prefix stream supplies the header in front of the
/// caller's own source.
/// <para>托管 LZMA 编解码器把裸 LZMA1 coder 保持为 internal，转而公开 <c>.lzma</c> LZMA-alone 封装：其载荷正是普通 LZMA1 区间编码流，
/// 前面是 5 字节属性与 8 字节大小。因此本类型把该封装呈现给 <c>LzmaAloneDecompressStream</c>：已记录属性、调用方声明的
/// 大小，随后是载荷。整个过程不复制字节；由一条重放前缀流在调用方自己的源之前补出该头部。</para>
/// </remarks>
public sealed class LzmaDecoder
{
    private readonly Lock _gate = new();

    private byte[]? _properties;

    /// <summary>Creates a decoder whose coder properties the caller applies before the first decode, which is how a pooled decoder is built once and reconfigured per frame.
    /// <para>创建一个由调用方在首次解码前应用编码器属性的解码器，用于池化解码器只构建一次、逐帧重新配置的场景。</para></summary>
    public LzmaDecoder()
    {
    }

    /// <summary>Swaps the coder properties of a retained decoder, so a pooled decoder serves the next frame.
    /// <para>替换保留解码器的编码器属性，使池化解码器服务下一帧。</para></summary>
    /// <param name="coderProperties">The five LZMA-alone property bytes. <para>5 字节的 LZMA-alone 属性。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="coderProperties"/> is <see langword="null"/>.
    /// <para><paramref name="coderProperties"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="coderProperties"/> is shorter than five bytes.
    /// <para><paramref name="coderProperties"/> 短于 5 字节。</para></exception>
    public void SetProperties(byte[] coderProperties)
    {
        ArgumentNullException.ThrowIfNull(coderProperties);
        if (coderProperties.Length < 5)
        {
            throw new ArgumentException("The LZMA coder properties must be five bytes.", nameof(coderProperties));
        }

        var copy = new byte[5];
        Array.Copy(coderProperties, copy, 5);
        lock (_gate)
        {
            _properties = copy;
        }
    }

    /// <summary>Creates a decoder for the given five LZMA-alone property bytes.
    /// <para>按给定的 5 字节 LZMA-alone 属性创建解码器。</para></summary>
    /// <param name="coderProperties">The five coder-properties byte: the lc/lp/pb packing in the first byte and the
    /// little-endian dictionary size that follows, exactly as the writer stored them. <para>5 字节的编码器属性：首字节的
    /// lc/lp/pb 打包，随后是小端字典大小，与写入方存储的完全一致。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="coderProperties"/> is <see langword="null"/>.
    /// <para><paramref name="coderProperties"/> 为 <see langword="null"/>。</para></exception>
    public LzmaDecoder(byte[] coderProperties)
    {
        ArgumentNullException.ThrowIfNull(coderProperties);
        SetProperties(coderProperties);
    }

    /// <summary>Decodes the input stream into the output stream.
    /// <para>把输入流解码写入输出流。</para></summary>
    /// <param name="input">Stream supplying the encoded bytes from its current position; it is left open.
    /// <para>从其当前位置提供编码字节的流，调用后保持打开。</para></param>
    /// <param name="output">Stream receiving the plaintext at its current position and left open; a stream that bounds its own capacity reports the overflow itself.
    /// <para>在其当前位置接收明文且本调用不会关闭的流；自带容量限制的流会自行报告越界。</para></param>
    /// <param name="inSize">Number of encoded bytes the decoder may read, or <c>-1</c> to read the payload to end of stream.
    /// <para>解码器可以读取的编码字节数；<c>-1</c> 表示把载荷读到流末尾。</para></param>
    /// <param name="outSize">Number of plaintext bytes the payload decodes to; a format that stores the decompressed
    /// size passes it here. A non-positive value is rejected: the managed reader needs a real size, and its
    /// "unknown" sentinel does not fall back to end-marker decoding, so an end-marker payload must be decoded by a
    /// caller that knows the length.
    /// <para>载荷解码出的明文字节数；存储解压后大小的格式把该值传到这里。非正值会被拒绝：托管读取器需要真实尺寸，
    /// 且它的「未知」哨兵不会回退到结束标记解码，因此以结束标记收尾的载荷必须由已知长度的调用方解码。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The properties were not set before the first decode.
    /// <para>首次解码前未设置属性。</para></exception>
    /// <exception cref="CompressionException">The payload is corrupt or truncated.
    /// <para>载荷损坏或被截断。</para></exception>
    public void Code(Stream input, Stream output, long inSize, long outSize)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        byte[] properties;
        lock (_gate)
        {
            properties = _properties ?? throw new InvalidOperationException("The LZMA decoder properties were not set.");
        }

        try
        {
            using var framed = BuildLegacyFrame(input, properties, inSize, outSize);
            using var decoder = new LzmaNet.LzmaAloneDecompressStream(framed, null, leaveOpen: true);
            ExactCopy.ToEnd(decoder, output);
        }
        catch (Exception ex) when (ex is not CompressionException)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "LZMA decompression failed.", ex);
        }
    }

    /// <summary>
    /// Presents the caller's payload as the <c>.lzma</c> LZMA-alone framing the managed decoder accepts, without copying the
    /// payload: a replaying stream emits the recorded property bytes and the declared size, then continues with the
    /// caller's own source.
    /// <para>把调用方的载荷呈现为托管解码器接受的 <c>.lzma</c> LZMA-alone 封装，且不复制载荷：一条重放流先发出已记录属性与
    /// 声明大小，随后续接调用方自己的源。</para>
    /// </summary>
    /// <param name="input">Payload positioned at its first encoded byte. <para>定位在首个编码字节处的载荷。</para></param>
    /// <param name="properties">The five recorded property bytes. <para>5 字节已记录属性。</para></param>
    /// <param name="inSize">Declared encoded length, or <c>-1</c> for "to end of stream".
    /// <para>声明的编码长度；<c>-1</c> 表示读到流末尾。</para></param>
    /// <param name="outSize">Declared plaintext length, or <c>-1</c> for an end-marker payload.
    /// <para>声明的明文长度；<c>-1</c> 表示以结束标记收尾的载荷。</para></param>
    /// <returns>A readable stream over header plus payload. <para>覆盖头部与载荷的可读流。</para></returns>
    private static Stream BuildLegacyFrame(Stream input, byte[] properties, long inSize, long outSize)
    {
        if (outSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outSize), outSize,
                "LZMA decoding needs the plaintext length the managed reader decodes to.");
        }

        var header = new byte[properties.Length + 8];
        Array.Copy(properties, header, properties.Length);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(properties.Length), outSize);

        var payload = inSize >= 0 ? new BoundedReadStream(input, inSize) : input;
        return new PrefixedSourceStream(header, payload);
    }
}