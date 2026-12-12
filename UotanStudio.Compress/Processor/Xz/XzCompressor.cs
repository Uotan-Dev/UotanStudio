using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.IO;
using XZ = LzmaNet;
namespace UotanStudio.Compress.Processor.Xz;

/// <summary>
/// XZ container codec: LZMA2 payload wrapped in the standard stream header, block, padding, index and footer layout
/// with a CRC-32 or CRC-64 check over the uncompressed data, provided by the Lzma.Net container implementation.
/// <para>XZ 容器编解码器：把 LZMA2 负载包装为标准的流头、块、填充、索引与尾部布局，并对未压缩数据计算 CRC-32 或
/// CRC-64 校验；容器实现由 Lzma.Net 提供。</para>
/// </summary>
/// <remarks>
/// The container framing comes from the XZ container implementation: the stream header, the block header, the dictionary property
/// encoding, the block check, the index and the footer come from the container implementation, so a stream this type
/// writes is accepted by the reference xz tool and a stream that tool writes is accepted back. Decoding is intentionally
/// stricter than a plain read-until-end loop: a container followed by unrelated bytes is rejected instead of being
/// silently accepted, because a reader that stops exactly at the declared container boundary (a squashfs xz block) is the
/// shape the format-domain callers pass in. This type remains the only source of the <c>.xz</c> container in the
/// repository.
/// The whole repository now takes its LZMA from one package, Lzma.Net, on two different container forms: this type drives
/// the public <c>LzmaNet.Xz*</c> container, while <see cref="UotanStudio.Compress.Processor.Lzma.LzmaCompressor"/> drives
/// the plain LZMA1 stream and assembles the <c>.lzma</c> LZMA-alone frame itself, because Lzma.Net keeps
/// <c>LzmaNet.Lzma.*</c> internal and exposes only the MicroLZMA frame form and the legacy <c>LzmaAlone*</c> streams
/// publicly.
/// Sharing a package does not make the two interchangeable. An <c>.xz</c> container carries a stream header, block
/// headers, padding, an index and a footer, plus a CRC-32 or CRC-64 check over the uncompressed data and LZMA2 chunk
/// framing. The MicroLZMA form the rest of the library uses is a range-coded stream fronted by a single negated
/// properties byte: no block structure, no index, no footer and no container check. Rebuilding the container on that form
/// would mean writing the v1.0 stream and block headers, the LZMA2 property encoding, the block check, the index and the
/// footer here, plus an LZMA2 chunk coder, which is the container implementation this type already delegates to. The two
/// entry points therefore split by product: this one produces and reads the <c>.xz</c> container, and
/// <see cref="UotanStudio.Compress.Processor.Lzma.LzmaCompressor"/> produces and reads the <c>.lzma</c> LZMA-alone frame.
/// Neither can replace the other.
/// <para>容器框架由 XZ 容器实现提供：流头、块头、字典属性编码、块校验、索引与尾部都来自容器实现，因此本类型写出的流能被
/// 参考 xz 工具接受，该工具写出的流也能被读回。解码比「读到末尾为止」的朴素循环更严格：容器之后跟有无关字节会按损坏拒绝，
/// 而不是静默接受，因为恰好停在容器声明边界（squashfs 的 xz 块）结束的读取器正是格式域调用方传入的形态。本类型仍是仓库内
/// <c>.xz</c> 容器的唯一来源。</para>
/// <para>全仓 LZMA 现已统一到同一个包 Lzma.Net，但落在两种不同的容器形态上：本类型驱动公开的 <c>LzmaNet.Xz*</c> 容器，
/// 而 <see cref="UotanStudio.Compress.Processor.Lzma.LzmaCompressor"/> 驱动普通 LZMA1 流并自行拼装 <c>.lzma</c> LZMA-alone
/// 帧，因为 Lzma.Net 把 <c>LzmaNet.Lzma.*</c> 保持为 internal，只公开 MicroLZMA 帧形态与 legacy <c>LzmaAlone*</c> 流。</para>
/// <para>同一个包并不代表两者可以互换。<c>.xz</c> 容器带流头、块头、填充、索引与尾部，并对未压缩数据计算 CRC-32 或
/// CRC-64 校验，外加 LZMA2 分块框架；本库其余部分使用的 MicroLZMA 形态则是前面带一个取反属性字节的区间编码流：没有块结构、
/// 没有索引、没有尾部，也没有容器校验。要在这种形态上重建容器，就得在这里自己写 v1.0 流头与块头、LZMA2 属性编码、块校验、
/// 索引与尾部，外加一个 LZMA2 分块编码器——而这正是本类型已经委派的容器实现。因此这两个入口按产物分工：本类型产出并读取
/// <c>.xz</c> 容器，<see cref="UotanStudio.Compress.Processor.Lzma.LzmaCompressor"/> 产出并读取 <c>.lzma</c> LZMA-alone
/// 帧。两者不可互相替代。</para>
/// </remarks>
public sealed class XzCompressor : ICompressionMethod, IByteArrayCompressor, IByteArrayDecompressor, IStreamCompressor, IStreamDecompressor, IIncrementalDecompressionSource
{
    /// <summary>Singleton instance of this compression method.<para>该压缩方法的单例实例。</para></summary>
    public static readonly XzCompressor Instance = new();

    /// <inheritdoc/>
    public CompressionFormat Format => CompressionFormat.Xz;

    /// <inheritdoc/>
    public string Name => "xz";

    /// <summary>Default LZMA2 dictionary window recorded in the block filter properties.
    /// <para>写入块过滤器属性的默认 LZMA2 字典窗口。</para></summary>
    public const uint DefaultDictionarySize = 1u << 23;

    /// <summary>Check identifier stored in the stream footer for CRC-32.
    /// <para>流尾部存储的 CRC-32 校验类型标识。</para></summary>
    public const byte CheckTypeCrc32 = 0x01;

    /// <summary>Check identifier stored in the stream footer for CRC-64.
    /// <para>流尾部存储的 CRC-64 校验类型标识。</para></summary>
    public const byte CheckTypeCrc64 = 0x04;

    /// <summary>Smallest dictionary window the container implementation accepts.
    /// <para>容器实现接受的最小字典窗口。</para></summary>
    private const uint MinimumDictionarySize = 4096;

    /// <summary>Largest dictionary window the container implementation accepts for compression.
    /// <para>容器实现压缩时接受的最大字典窗口。</para></summary>
    private const uint MaximumDictionarySize = 1u << 30;

    /// <summary>Preset whose dictionary, match finder and parser suit the windows this codec is given.
    /// <para>与本编解码器所给窗口相称的预设，其字典、匹配查找器与解析器保持一致。</para></summary>
    private const int Preset = 6;

    /// <summary>XZ compression.<para>XZ 压缩。</para></summary>
    /// <param name="data">Plaintext encoded in full from the array; an empty array produces a valid container holding no block data.
    /// <para>从数组整块编码的明文；空数组产出一个不含块数据的合法容器。</para></param>
    /// <param name="dictionarySize">Dictionary window recorded in the block filter properties, in bytes; a value below the format minimum is raised to it.
    /// <para>写入块过滤器属性的字典窗口字节数；小于格式下限的取值会被提升到下限。</para></param>
    /// <param name="checkType">Check stored per block: <see cref="CheckTypeCrc32"/> or <see cref="CheckTypeCrc64"/>; any other value is encoded as CRC-32.
    /// <para>逐块存储的校验类型：<see cref="CheckTypeCrc32"/> 或 <see cref="CheckTypeCrc64"/>；其他取值按 CRC-32 编码。</para></param>
    /// <param name="maxDegreeOfParallelism">Worker thread count for the encoder, or <see langword="null"/> and <c>1</c> for one thread.
    /// <para>编码器的工作线程数；<see langword="null"/> 与 <c>1</c> 都表示单线程。</para></param>
    /// <returns>The complete single-stream container, including the block check, the padding and the index.
    /// <para>完整的单流容器，包含块校验、填充与索引。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The container writer failed.
    /// <para>容器写入失败。</para></exception>
    public byte[] Compress(byte[] data, uint dictionarySize = DefaultDictionarySize, byte checkType = CheckTypeCrc32, int? maxDegreeOfParallelism = null)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        try
        {
            return XZ.XzCompressor.Compress(data, Options(dictionarySize, checkType, maxDegreeOfParallelism));
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "XZ compression failed.", ex);
        }
    }

    /// <summary>Streaming XZ compression: the container is written as the input is consumed, so a large source is never
    /// held in memory as one array.
    /// <para>流式 XZ 压缩：容器随输入消费逐段写出，大体积来源不会被整体驻留为单个数组。</para></summary>
    /// <param name="input">Readable source drained from its current position; it is not closed by this call.
    /// <para>从其当前位置读空的可读来源；本调用不会关闭它。</para></param>
    /// <param name="output">Writable destination receiving the container at its current position and left open.
    /// <para>在其当前位置接收容器、且本调用不会关闭的写入目标。</para></param>
    /// <param name="dictionarySize">Dictionary window recorded in the block filter properties, in bytes.
    /// <para>写入块过滤器属性的字典窗口字节数。</para></param>
    /// <param name="checkType">Check stored per block: <see cref="CheckTypeCrc32"/> or <see cref="CheckTypeCrc64"/>; any other value is encoded as CRC-32.
    /// <para>逐块存储的校验类型：<see cref="CheckTypeCrc32"/> 或 <see cref="CheckTypeCrc64"/>；其他取值按 CRC-32 编码。</para></param>
    /// <param name="maxDegreeOfParallelism">Worker thread count for the encoder, or <see langword="null"/> and <c>1</c> for one thread.
    /// <para>编码器的工作线程数；<see langword="null"/> 与 <c>1</c> 都表示单线程。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The container writer failed, or writing to <paramref name="output"/> failed.
    /// <para>容器写入失败，或写入 <paramref name="output"/> 失败。</para></exception>
    public void Compress(Stream input, Stream output, uint dictionarySize = DefaultDictionarySize,
        byte checkType = CheckTypeCrc32, int? maxDegreeOfParallelism = null)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        if (output == null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        try
        {
            using var encoder = new XZ.XzCompressStream(output, Options(dictionarySize, checkType, maxDegreeOfParallelism), leaveOpen: true);
            ExactCopy.ToEnd(input, encoder);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "XZ compression failed.", ex);
        }
    }

    /// <summary>XZ decompression.<para>XZ 解压。</para></summary>
    /// <param name="data">
    /// Complete <c>.xz</c> stream treated as untrusted input: the whole decoded result is held in memory and is not capped.
    /// <para>完整的 <c>.xz</c> 流，按不可信输入处理：解码结果整体驻留内存且没有上限。</para></param>
    /// <returns>The decoded bytes of the container.<para>容器解码后的字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The container is malformed or truncated, a stored check does not match, the filter or check type is unsupported, or any other read or decode failure occurred; the original error is kept as <see cref="Exception.InnerException"/>.
    /// <para>容器非法或被截断、存储的校验不匹配、过滤器或校验类型不受支持，或发生其他读取/解码失败；原始异常保留在 <see cref="Exception.InnerException"/> 中。</para></exception>
    public byte[] Decompress(byte[] data)
    {
        try
        {
            return XZ.XzCompressor.Decompress(data);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "XZ decompression failed.", ex);
        }
    }

    /// <summary>Streaming XZ decompression: blocks are decoded and forwarded as they are read, so a large container is
    /// never held in memory as one array.
    /// <para>流式 XZ 解压：逐块解码并转发，大体积容器不会被整体驻留为单个数组。</para></summary>
    /// <param name="input">Readable <c>.xz</c> payload positioned at its magic; it is not closed by this call, and a reader
    /// that ends exactly at the container boundary is accepted.
    /// <para>定位在魔数处的可读 <c>.xz</c> 数据；本调用不会关闭它，恰好停在容器边界结束的读取器同样被接受。</para></param>
    /// <param name="output">Writable destination fed as blocks decode, with no cap on the total size and no closing; a failure
    /// partway leaves the bytes already written.
    /// <para>随块解码即写入的写入目标，总大小不设上限、不会被本调用关闭；中途失败时已写字节会保留。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The container is malformed or truncated, a stored check does not match, the filter or check type is unsupported, or writing to <paramref name="output"/> failed.
    /// <para>容器非法或被截断、存储的校验不匹配、过滤器或校验类型不受支持，或写入 <paramref name="output"/> 失败。</para></exception>
    public void Decompress(Stream input, Stream output)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        if (output == null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        try
        {
            using var decoder = new XZ.XzDecompressStream(input, leaveOpen: true);
            ExactCopy.ToEnd(decoder, output);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "XZ decompression failed.", ex);
        }
    }

    /// <summary>
    /// Creates the incremental XZ reader over a caller-owned container.
    /// <para>在调用方持有的容器数据上创建增量 XZ 读取器。</para>
    /// </summary>
    /// <param name="input">Readable <c>.xz</c> payload positioned at its magic; the reader takes the stream header, the blocks and the index as it goes.
    /// <para>定位在魔数处的可读 <c>.xz</c> 数据；读取器按需取得流头、数据块与索引。</para></param>
    /// <returns>A readable stream of decoded bytes that verifies the stored check as the container ends and leaves <paramref name="input"/> open when disposed.
    /// <para>解码字节的可读流，在容器末尾校验存储的校验值，释放时不关闭 <paramref name="input"/>。</para></returns>
    public Stream CreateDecompressionStream(Stream input)
        => new XZ.XzDecompressStream(input, leaveOpen: true);

    /// <summary>
    /// Detects whether the data is in XZ format (magic FD 37 7A 58 5A 00).
    /// <para>检测数据是否为 XZ 格式（魔数 FD 37 7A 58 5A 00）。</para>
    /// </summary>
    /// <param name="data">
    /// Leading bytes of a candidate payload; must be a non-<see langword="null"/> array.
    /// <para>候选数据的前若干字节；必须是非 <see langword="null"/> 的数组。</para></param>
    /// <returns>
    /// <see langword="true"/> when six or more bytes match the full magic, including the trailing format-flag byte; the stream flags and block structure are not examined.
    /// <para>字节数不少于六个且与完整魔数（含末尾的格式标志字节）一致时为 <see langword="true"/>；不检查流标志与块结构。</para></returns>
    /// <exception cref="NullReferenceException"><paramref name="data"/> is <see langword="null"/>; the length is read without a null check.
    /// <para><paramref name="data"/> 为 <see langword="null"/>；读取长度前未做空值检查。</para></exception>
    public static bool IsXzFormat(byte[] data)
    {
        return data.Length >= 6 &&
               data[0] == 0xFD && data[1] == 0x37 && data[2] == 0x7A &&
               data[3] == 0x58 && data[4] == 0x5A && data[5] == 0x00;
    }

    /// <summary>
    /// Builds the container options from the codec arguments, clamping the dictionary to the range the container
    /// implementation accepts and collapsing no-preference and one worker to a single thread.
    /// <para>按编解码参数构建容器选项，把字典夹到容器实现接受的区间，并把「无偏好」与单工作者统一为单线程。</para>
    /// </summary>
    /// <param name="dictionarySize">Requested dictionary window in bytes. <para>请求的字典窗口字节数。</para></param>
    /// <param name="checkType">Requested check identifier. <para>请求的校验类型标识。</para></param>
    /// <param name="maxDegreeOfParallelism">Requested worker count. <para>请求的工作线程数。</para></param>
    /// <returns>Options the container implementation accepts. <para>容器实现接受的选项。</para></returns>
    private static XZ.XzCompressOptions Options(uint dictionarySize, byte checkType, int? maxDegreeOfParallelism)
        => new()
        {
            Preset = Preset,
            DictionarySize = (int)Math.Clamp(dictionarySize, MinimumDictionarySize, MaximumDictionarySize),
            CheckType = ToCheckType(checkType),
            Threads = maxDegreeOfParallelism is > 1 ? maxDegreeOfParallelism.Value : 1,
        };

    /// <summary>
    /// Maps a stored check identifier to the container check type. Only <see cref="CheckTypeCrc32"/> and
    /// <see cref="CheckTypeCrc64"/> are distinguishable here; any other identifier is written as CRC-32, which keeps a
    /// stream decodable instead of declaring a check this codec cannot compute.
    /// <para>把存储的校验标识映射到容器校验类型。此处只能区分 <see cref="CheckTypeCrc32"/> 与 <see cref="CheckTypeCrc64"/>；
    /// 其他标识按 CRC-32 写出，使流仍可解码，而不是声明一个本编解码器算不出的校验。</para>
    /// </summary>
    /// <param name="checkType">Stored check identifier. <para>存储的校验标识。</para></param>
    /// <returns>The container check type to compute. <para>要计算的容器校验类型。</para></returns>
    private static XZ.XzCheckType ToCheckType(byte checkType)
        => checkType == CheckTypeCrc64 ? XZ.XzCheckType.Crc64 : XZ.XzCheckType.Crc32;

    byte[] IByteArrayCompressor.Compress(byte[] data, CompressionOptions? options) => Compress(data, options?.DictionarySize ?? DefaultDictionarySize, maxDegreeOfParallelism: options?.MaxDegreeOfParallelism);
    void IStreamCompressor.Compress(Stream input, Stream output, CompressionOptions? options) => Compress(input, output, options?.DictionarySize ?? DefaultDictionarySize, maxDegreeOfParallelism: options?.MaxDegreeOfParallelism);
}