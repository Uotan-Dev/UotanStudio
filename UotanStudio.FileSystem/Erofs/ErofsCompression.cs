using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.KiteDeflate;
using UotanStudio.Compress.Processor.Lz4;
using UotanStudio.Compress.Processor.Zstd;
using UotanStudio.Diagnostics;
using UotanStudio.FileSystem.Erofs.Models;
using ErofsLzmaDecoder = UotanStudio.Compress.Processor.Lzma.LzmaDecoder;
using ErofsLzmaEncoder = UotanStudio.Compress.Processor.Lzma.LzmaEncoder;

namespace UotanStudio.FileSystem.Erofs;

/// <summary>
/// EROFS on-disk compression algorithm identifiers recorded in inodes and the superblock algorithm bitmap.
/// <para>EROFS 磁盘侧压缩算法标识，记录于 inode、超级块算法位图中。</para>
/// </summary>
public enum ErofsCompressionAlgorithm
{
    /// <summary>LZ4 block format, the codec carried by legacy (pre-5.13) compatibility images. <para>LZ4 块格式，legacy（pre-5.13）兼容镜像所使用的编解码器。</para></summary>
    Lz4 = 0,

    /// <summary>MicroLZMA stream without a size header or EOS marker. <para>不含大小头与 EOS 标记的 MicroLZMA 流。</para></summary>
    Lzma = 1,

    /// <summary>Raw DEFLATE stream (RFC 1951, no zlib header or footer). <para>原始 DEFLATE 流（RFC 1951，无 zlib 头/尾）。</para></summary>
    Deflate = 2,

    /// <summary>Zstandard frame format. <para>Zstandard 帧格式。</para></summary>
    Zstd = 3,
}

/// <summary>Selects the DEFLATE encoder this build asks for. Every encoder emits a raw DEFLATE stream (RFC 1951),
/// which is the only form an EROFS image stores, so the choice changes the emitted bytes' density and speed
/// but never the on-disk algorithm id. <c>Kite</c> is the in-house <c>kite_deflate</c> encoder, <c>Zlib</c> is the
/// in-box zlib engine, and <c>LibDeflate</c> names an alternative DEFLATE encoder; this build accepts it for
/// caller compatibility and still routes it through the in-box zlib engine because no libdeflate binding exists
/// in this stack.
/// <para>选择本次构建使用的 DEFLATE 编码器。所有编码器都输出 EROFS 镜像唯一存放的原始 DEFLATE 流（RFC 1951），
/// 因此该选择只改变输出字节的密度与速度，不改变磁盘算法 id。<c>Kite</c> 即内置的 <c>kite_deflate</c> 编码器，
/// <c>Zlib</c> 为内置 zlib 引擎，<c>LibDeflate</c> 是另一种 DEFLATE 编码器名称；本次构建为兼容调用方而接受它，
/// 但由于本技术栈没有 libdeflate 绑定，仍让它走内置 zlib 引擎。</para></summary>
public enum ErofsDeflateEncoder
{
    /// <summary>The in-box zlib engine.<para>内置 zlib 引擎。</para></summary>
    Zlib = 0,

    /// <summary>The alternative DEFLATE encoder name; currently backed by the same engine.
    /// <para>另一种 DEFLATE 编码器名称；当前由同一引擎承载。</para></summary>
    LibDeflate = 1,

    /// <summary>The in-house <c>kite_deflate</c> encoder, the default.
    /// <para>内置的 <c>kite_deflate</c> 编码器，默认值。</para></summary>
    Kite = 2,
}

/// <summary>
/// One resolved codec selection: the on-disk algorithm plus the encoder parameters a build applies to it.
/// It is what the planners pass around, so a dual-algorithm build can plan one node with the primary codec and
/// the same node with the secondary codec without cloning the whole option object.
/// <para>一次已解析的编解码器选择：磁盘算法与该构建应用于它的编码参数。规划器传递该值，使双算法构建可以用主编解码器
/// 规划一个节点、再用次编解码器规划同一节点，而无需克隆整个选项对象。</para>
/// </summary>
/// <param name="Algorithm">On-disk algorithm this selection encodes with.<para>该选择用于编码的磁盘算法。</para></param>
/// <param name="Level">Requested level, validated against the algorithm's range.<para>请求的等级，已按算法范围校验。</para></param>
/// <param name="Lz4HighCompression">Whether LZ4 uses the HC searcher.<para>LZ4 是否使用 HC 搜索器。</para></param>
/// <param name="DictionarySize">Configured dictionary in bytes, or <c>0</c> for the codec default.<para>配置的字典字节数；<c>0</c> 表示编解码器默认。</para></param>
/// <param name="WindowBits">Configured DEFLATE window bits or ZSTD window log, or <c>0</c> for the codec default.<para>配置的 DEFLATE 窗口位数或 ZSTD 窗口对数；<c>0</c> 表示编解码器默认。</para></param>
/// <param name="DeflateEncoder">DEFLATE encoder name to honour.<para>要兑现的 DEFLATE 编码器名称。</para></param>
internal readonly record struct ErofsCodec(
    ErofsCompressionAlgorithm Algorithm,
    int Level,
    bool Lz4HighCompression,
    int DictionarySize,
    int WindowBits,
    ErofsDeflateEncoder DeflateEncoder)
{
    /// <summary>Resolves the primary codec from validated options.<para>从已校验选项解析主编解码器。</para></summary>
    /// <param name="options">Validated build options.<para>已校验的构建选项。</para></param>
    /// <returns>The primary codec selection.<para>主编解码器选择。</para></returns>
    internal static ErofsCodec FromOptions(ErofsOptions options)
        => new(options.Algorithm, options.CompressionLevel,
            options.Algorithm == ErofsCompressionAlgorithm.Lz4 && options.Lz4HighCompression,
            options.DictionarySize, options.WindowBits, options.DeflateEncoder);

    /// <summary>Resolves the secondary codec from validated options.<para>从已校验选项解析次编解码器。</para></summary>
    /// <param name="options">Validated build options carrying a secondary declaration.<para>携带次算法声明的已校验构建选项。</para></param>
    /// <returns>The secondary codec selection.<para>次编解码器选择。</para></returns>
    /// <exception cref="InvalidOperationException">No secondary algorithm is declared.
    /// <para>未声明次算法。</para></exception>
    internal static ErofsCodec SecondaryFromOptions(ErofsOptions options)
    {
        var algorithm = options.SecondaryAlgorithm
            ?? throw new InvalidOperationException("No secondary EROFS compression algorithm is declared.");
        return new ErofsCodec(algorithm,
            options.SecondaryCompressionLevel ?? options.CompressionLevel,
            algorithm == ErofsCompressionAlgorithm.Lz4 && options.SecondaryLz4HighCompression,
            options.SecondaryDictionarySize ?? 0,
            options.SecondaryWindowBits ?? 0,
            options.DeflateEncoder);
    }

    /// <summary>Reports whether the selection encodes with the HC LZ4 searcher.
    /// <para>判断该选择是否使用 HC LZ4 搜索器。</para></summary>
    /// <value><see langword="true"/> only for an LZ4 selection carrying the HC flag.
    /// <para>仅当 LZ4 选择携带 HC 标志时为 <see langword="true"/>。</para></value>
    internal bool UsesLz4HighCompression
        => Algorithm == ErofsCompressionAlgorithm.Lz4 && Lz4HighCompression;
}

internal static class ErofsCompression
{
    public const int PclusterIndexSize = 8;

    public const byte FlagPlain = 0x01;

    public const int MaxPclusterSize = 1 << 20;

    public const int MaxPclusterDecompressedSize = 12 << 20;

    /// <summary>LZ4 history window size written into the compression configuration record (LZ4_DISTANCE_MAX).<para>写入压缩配置记录的最大 LZ4 匹配距离（LZ4_DISTANCE_MAX）。</para></summary>
    public const ushort Lz4DistanceMax = 65535;

    public const int LzmaHeaderSize = 13;

    /// <summary>
    /// Computes the number of pclusters required for a file.
    /// <para>计算文件所需 pcluster 数量。</para>
    /// </summary>
    /// <param name="size">Logical file size in bytes; a size of <c>0</c> needs no pcluster at all.
    /// <para>文件逻辑字节数；为 <c>0</c> 时不需要任何 pcluster。</para></param>
    /// <param name="clusterSize">Logical cluster width in bytes that the size is divided by.
    /// <para>用于切分该大小的逻辑簇宽度（字节）。</para></param>
    /// <returns>The number of pclusters covering <paramref name="size"/> bytes, rounded up.
    /// <para>向上取整后覆盖 <paramref name="size"/> 字节所需的 pcluster 数量。</para></returns>
    public static int PclusterCount(ulong size, int clusterSize)
    {
        if (size == 0)
        {
            return 0;
        }

        var count = (size - 1) / (ulong)clusterSize + 1;
        if (count > int.MaxValue)
        {
            throw new FileSystemCorruptedException($"Pcluster count {count} exceeds the supported limit of {int.MaxValue}.");
        }

        return (int)count;
    }

    /// <summary>Compresses one pcluster with the managed LZ4 block encoder, returning the compressed byte count or zero when the stream does not fit the destination.
    /// <para>用托管 LZ4 块编码器压缩单个 pcluster，返回压缩字节数；输出放不进目标缓冲区时返回 0。</para></summary>
    /// <param name="source">Buffer holding the uncompressed pcluster bytes.
    /// <para>存放未压缩 pcluster 字节的缓冲区。</para></param>
    /// <param name="sourceIndex">Start index of the input range inside <paramref name="source"/>.
    /// <para><paramref name="source"/> 内输入区间的起始索引。</para></param>
    /// <param name="sourceLength">Input bytes to encode; <c>0</c> writes nothing and returns <c>0</c>.
    /// <para>参与编码的字节数；为 <c>0</c> 时不写入任何内容并返回 <c>0</c>。</para></param>
    /// <param name="target">Buffer receiving the encoded LZ4 block.
    /// <para>接收 LZ4 编码结果的缓冲区。</para></param>
    /// <param name="targetIndex">Start index of the destination range inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 内目标区间的起始索引。</para></param>
    /// <param name="targetLength">Capacity reserved for the block; <c>0</c> skips encoding and returns <c>0</c>.
    /// <para>为压缩块预留的容量；为 <c>0</c> 时跳过编码并返回 <c>0</c>。</para></param>
    /// <param name="compressionLevel">EROFS LZ4 level: ignored by the fast searcher, which always runs at
    /// acceleration 1, and used as the LZ4HC search depth when the HC
    /// encoder is selected (a negative value means its default 9).
    /// <para>EROFS 的 LZ4 等级：快速搜索器忽略它并恒以加速度 1 运行；选择 HC 编码器时
    /// 用作搜索深度（负值表示其默认 9）。</para></param>
    /// <returns>Bytes written at <paramref name="targetIndex"/>, or <c>0</c> when the block does not fit the destination or the encoder consumed less than <paramref name="sourceLength"/> input bytes.
    /// <para>写入 <paramref name="targetIndex"/> 处的字节数；块放不进目标区间或编码器消耗字节数少于 <paramref name="sourceLength"/> 时返回 <c>0</c>。</para></returns>
    public static int Compress(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel)
        => CompressLz4(source, sourceIndex, sourceLength, target, targetIndex, targetLength, compressionLevel,
            highCompression: false);

    /// <summary>Decompresses a single pcluster with LZ4, the pre-5.13 codec, returning the decompressed byte count.
    /// <para>以 pre-5.13 编解码器 LZ4 解压单个 pcluster，返回解压字节数。</para></summary>
    /// <param name="source">Buffer holding the encoded LZ4 block.<para>存放 LZ4 编码块的缓冲区。</para></param>
    /// <param name="sourceIndex">Start index of the compressed range inside <paramref name="source"/>.
    /// <para><paramref name="source"/> 内压缩区间的起始索引。</para></param>
    /// <param name="sourceLength">Compressed bytes offered to the decoder.
    /// <para>交给解码器的压缩字节数。</para></param>
    /// <param name="target">Buffer receiving the recovered pcluster bytes.
    /// <para>接收还原 pcluster 字节的缓冲区。</para></param>
    /// <param name="targetIndex">Start index of the destination range inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 内目标区间的起始索引。</para></param>
    /// <param name="targetLength">Capacity reserved for the decoded block.
    /// <para>为解码结果预留的目标容量（字节）。</para></param>
    /// <returns>Bytes written at <paramref name="targetIndex"/>, or <c>0</c> when the block is malformed or the destination range is smaller than the decoded output.
    /// <para>写入 <paramref name="targetIndex"/> 处的字节数；块格式非法或目标区间小于解码输出时返回 <c>0</c>。</para></returns>
    public static int Decompress(byte[] source, int sourceIndex, int sourceLength, byte[] target, int targetIndex, int targetLength)
        => DecompressLz4(source, sourceIndex, sourceLength, target, targetIndex, targetLength);

    /// <summary>
    /// Computes the maximum LZ4 output size for a given input length.
    /// <para>计算 LZ4 压缩所需的最大输出字节数。</para>
    /// </summary>
    /// <param name="length">Number of uncompressed input bytes. <para>未压缩输入的字节数。</para></param>
    /// <returns>The LZ4 output bound in bytes for <paramref name="length"/>.
    /// <para>LZ4 针对 <paramref name="length"/> 可能输出的字节数上界。</para></returns>
    public static int MaximumOutputSize(int length) => Lz4BlockCodec.MaximumOutputSize(length);

    /// <summary>
    /// Computes a conservative maximum output size bound for the given algorithm.
    /// <para>计算指定算法压缩所需的安全最大输出字节数（保守上界）。</para>
    /// </summary>
    /// <param name="algorithm">Codec branch whose bound is requested. <para>需要求上界的编解码分支。</para></param>
    /// <param name="length">Number of uncompressed input bytes. <para>未压缩输入的字节数。</para></param>
    /// <returns>The number of destination bytes guaranteed to hold the compressed form of
    /// <paramref name="length"/> input bytes.
    /// <para>足以容纳 <paramref name="length"/> 字节输入压缩结果的目标字节数。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative, or
    /// <paramref name="algorithm"/> is not a known EROFS codec.
    /// <para><paramref name="length"/> 为负数，或 <paramref name="algorithm"/> 不是已知的 EROFS 算法。</para></exception>
    public static int MaximumOutputSize(ErofsAlgorithm algorithm, int length)
    {
        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        return algorithm switch
        {
            ErofsAlgorithm.Lz4 => Lz4BlockCodec.MaximumOutputSize(length),
            ErofsAlgorithm.Lzma => LzmaMaximumOutputSize(length),
            ErofsAlgorithm.Deflate => DeflateMaximumOutputSize(length),
            ErofsAlgorithm.Zstd => ZstdMaximumOutputSize(length),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown EROFS compression algorithm."),
        };
    }

    /// <summary>Algorithm-dispatched compression (dictSize/windowBits use the codec defaults).
    /// <para>按算法分派压缩（dictSize/windowBits 使用算法默认值）。</para>
    /// The DEFLATE branch uses <see cref="ErofsDeflateEncoder.Kite"/>; only the overloads taking <see cref="ErofsOptions"/>
    /// can select another encoder. <para>DEFLATE 分支使用 <see cref="ErofsDeflateEncoder.Kite"/>；只有接受
    /// <see cref="ErofsOptions"/> 的重载才能选择其他编码器。</para></summary>
    /// <param name="algorithm">EROFS codec branch selected for this call.
    /// <para>本次调用选择的 EROFS 编解码分支。</para></param>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into.
    /// <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为输出预留的字节数。</para></param>
    /// <param name="compressionLevel">Codec level: steers the LZ4 search (LZ4HC values above 9 are clamped to 9), selects the LZMA algorithm and num-fast-bytes, is clamped to 0..9 for DEFLATE and -5..22 for ZSTD.
    /// <para>编解码级别：影响 LZ4 搜索（LZ4HC 超过 9 的取值截断到 9）、决定 LZMA 算法与 num-fast-bytes，DEFLATE 限制到 0..9，ZSTD 限制到 -5..22。</para></param>
    /// <returns>The number of compressed bytes written to <paramref name="target"/>; the LZ4 and DEFLATE branches return zero when the encoded stream does not fit the destination.
    /// <para>写入 <paramref name="target"/> 的压缩字节数；LZ4 与 DEFLATE 分支在编码流放不下目标时返回 0。</para></returns>
    public static int AlgorithmCompress(
        ErofsAlgorithm algorithm,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel)
        => AlgorithmCompress(algorithm, source, sourceIndex, sourceLength, target, targetIndex, targetLength,
            compressionLevel, 0, 0);

    /// <summary>Algorithm-dispatched compression, returning the compressed byte count.
    /// <para>按算法分派压缩，返回压缩字节数。</para>
    /// The DEFLATE branch uses <see cref="ErofsDeflateEncoder.Kite"/>; only the overloads taking <see cref="ErofsOptions"/>
    /// can select another encoder. <para>DEFLATE 分支使用 <see cref="ErofsDeflateEncoder.Kite"/>；只有接受
    /// <see cref="ErofsOptions"/> 的重载才能选择其他编码器。</para></summary>
    /// <param name="algorithm">EROFS codec branch selected for this call.
    /// <para>本次调用选择的 EROFS 编解码分支。</para></param>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into.
    /// <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为输出预留的字节数。</para></param>
    /// <param name="compressionLevel">Codec level: steers the LZ4 search (LZ4HC values above 9 are clamped to 9), selects the LZMA algorithm and num-fast-bytes, is clamped to 0..9 for DEFLATE and -5..22 for ZSTD.
    /// <para>编解码级别：影响 LZ4 搜索（LZ4HC 超过 9 的取值截断到 9）、决定 LZMA 算法与 num-fast-bytes，DEFLATE 限制到 0..9，ZSTD 限制到 -5..22。</para></param>
    /// <param name="dictSize">MicroLZMA dictionary size in bytes; <c>0</c> derives one from the input length, other codecs ignore it.
    /// <para>MicroLZMA 字典字节数；<c>0</c> 按输入长度推导，其余算法忽略。</para></param>
    /// <param name="windowBits">DEFLATE window bits (8..15, <c>0</c> for the default) and ZSTD window log; ignored by LZ4 and LZMA.
    /// <para>DEFLATE 窗口位数（8..15，<c>0</c> 为默认）与 ZSTD 窗口对数；LZ4 与 LZMA 忽略。</para></param>
    /// <returns>The number of compressed bytes written to <paramref name="target"/>; the LZ4 and DEFLATE branches return zero when the encoded stream does not fit the destination.
    /// <para>写入 <paramref name="target"/> 的压缩字节数；LZ4 与 DEFLATE 分支在编码流放不下目标时返回 0。</para></returns>
    public static int AlgorithmCompress(
        ErofsAlgorithm algorithm,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        int dictSize,
        int windowBits)
        => AlgorithmCompress(algorithm, source, sourceIndex, sourceLength, target, targetIndex, targetLength,
            compressionLevel, highCompression: false, dictSize, windowBits);

    /// <summary>Algorithm-dispatched compression with an explicit LZ4 encoder identity.
    /// <para>按算法分派压缩，并显式指定 LZ4 编码器身份。</para>
    /// The DEFLATE branch uses <see cref="ErofsDeflateEncoder.Kite"/>; only the overloads taking <see cref="ErofsOptions"/>
    /// can select another encoder. <para>DEFLATE 分支使用 <see cref="ErofsDeflateEncoder.Kite"/>；只有接受
    /// <see cref="ErofsOptions"/> 的重载才能选择其他编码器。</para></summary>
    /// <param name="algorithm">EROFS codec branch selected for this call.
    /// <para>本次调用选择的 EROFS 编解码分支。</para></param>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into.
    /// <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为输出预留的字节数。</para></param>
    /// <param name="compressionLevel">Codec level: steers the LZ4 search (LZ4HC values above 9 are clamped to 9), selects LZMA algorithm and num-fast-bytes, is clamped to 0..9 for DEFLATE and -5..22 for ZSTD.
    /// <para>编解码级别：影响 LZ4 搜索（LZ4HC 超过 9 的取值截断到 9）、决定 LZMA 算法与 num-fast-bytes，DEFLATE 限制到 0..9，ZSTD 限制到 -5..22。</para></param>
    /// <param name="highCompression">Uses the LZ4HC search for LZ4 payloads instead of the fast single-hash matcher; ignored by the other codecs.
    /// <para>对 LZ4 数据使用 LZ4HC 搜索而非快速单哈希匹配器；其余算法忽略。</para></param>
    /// <param name="dictSize">MicroLZMA dictionary size in bytes; <c>0</c> derives one from the input length, other codecs ignore it.
    /// <para>MicroLZMA 字典字节数；<c>0</c> 按输入长度推导，其余算法忽略。</para></param>
    /// <param name="windowBits">DEFLATE window bits (8..15, <c>0</c> for the default) and ZSTD window log; ignored by LZ4 and LZMA.
    /// <para>DEFLATE 窗口位数（8..15，<c>0</c> 为默认）与 ZSTD 窗口对数；LZ4 与 LZMA 忽略。</para></param>
    /// <returns>The number of compressed bytes written to <paramref name="target"/>; the LZ4 and DEFLATE branches return zero when the encoded stream does not fit the destination.
    /// <para>写入 <paramref name="target"/> 的压缩字节数；LZ4 与 DEFLATE 分支在编码流放不下目标时返回 0。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="target"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 或 <paramref name="target"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A region exceeds its buffer, <paramref name="algorithm"/> is unknown, or <paramref name="dictSize"/>/<paramref name="windowBits"/> fall outside the codec limits.
    /// <para>区域超出缓冲区、<paramref name="algorithm"/> 未知，或 <paramref name="dictSize"/>/<paramref name="windowBits"/> 超出编解码上限。</para></exception>
    /// <exception cref="InvalidOperationException">ZSTD output exceeds the destination buffer, or the LZMA encoder misbehaves.
    /// <para>ZSTD 输出超出目标缓冲区，或 LZMA 编码器行为异常。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The LZMA payload does not fit the destination buffer.
    /// <para>LZMA 压缩数据放不进目标缓冲区。</para></exception>
    public static int AlgorithmCompress(
        ErofsAlgorithm algorithm,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        bool highCompression,
        int dictSize,
        int windowBits)
    {
        ValidateRange(source, sourceIndex, sourceLength, nameof(source));
        ValidateRange(target, targetIndex, targetLength, nameof(target));

        return algorithm switch
        {
            ErofsAlgorithm.Lz4 => CompressLz4(source, sourceIndex, sourceLength, target, targetIndex, targetLength,
                compressionLevel, highCompression),
            ErofsAlgorithm.Lzma => CompressLzma(source, sourceIndex, sourceLength, target, targetIndex, targetLength, compressionLevel, dictSize, context: null),
            ErofsAlgorithm.Deflate => CompressDeflate(source, sourceIndex, sourceLength, target, targetIndex, targetLength,
                compressionLevel, windowBits, ErofsDeflateEncoder.Kite, context: null),
            ErofsAlgorithm.Zstd => CompressZstd(source, sourceIndex, sourceLength, target, targetIndex, targetLength, compressionLevel, windowBits, reusableCompressor: null),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown EROFS compression algorithm."),
        };
    }

    /// <summary>Compresses one pcluster with the codec parameters carried by the options, including the LZ4 encoder identity selected by <see cref="ErofsOptions.Lz4HighCompression"/>.
    /// <para>按选项中的编解码参数压缩单个 pcluster，包含 <see cref="ErofsOptions.Lz4HighCompression"/> 选择的 LZ4 编码器身份，
    /// 以及 <see cref="ErofsOptions.DeflateEncoder"/> 选择的 DEFLATE 编码器身份。</para></summary>
    /// <param name="options">Image-wide codec settings supplying the algorithm, level, LZ4 encoder identity, dictionary size and window; the level is raised to at least 1, LZ4HC levels above 9 are clamped to 9, and a zero window becomes 20 for ZSTD.
    /// <para>提供算法、等级、LZ4 编码器身份、字典大小与窗口的镜像级编解码设置；等级至少取 1，LZ4HC 超过 9 的等级截断到 9，ZSTD 在窗口为 0 时使用 20。</para></param>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into.
    /// <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为输出预留的字节数。</para></param>
    /// <returns>The number of compressed bytes written to <paramref name="target"/>; the LZ4 and DEFLATE branches return zero when the encoded stream does not fit the destination.
    /// <para>写入 <paramref name="target"/> 的压缩字节数；LZ4 与 DEFLATE 分支在编码流放不下目标时返回 0。</para></returns>
    public static int AlgorithmCompress(
        ErofsOptions options,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength)
        => AlgorithmCompress(ErofsCodec.FromOptions(options), options, context: null, source, sourceIndex,
            sourceLength, target, targetIndex, targetLength);

    /// <summary>Compresses one pcluster through a caller-owned codec context, so a planning loop reuses the
    /// retained ZSTD compressors, one MicroLZMA encoder and its encoding buffer across all of its probes
    /// instead of constructing them per probe. The emitted bytes are identical to the context-free overload:
    /// every backend receives its full parameter set before each encode, which the codec-state pool
    /// guarantees by keying each retained ZSTD compressor on its level and window log, by re-applying the
    /// LZMA coder properties whenever the level and dictionary size change, and by resetting the encoding
    /// buffer before every use.
    /// <para>经调用方持有的编解码器上下文压缩单个 pcluster，使规划循环在全部探测之间复用保留的 ZSTD 压缩器、一个
    /// MicroLZMA 编码器及其编码缓冲，而不是每次探测都构造。输出字节与不带上下文的重载逐字节相同：每个后端在每次
    /// 编码前都会收到完整参数集，编解码状态池以级别与窗口对数作为每个保留 ZSTD 压缩器的键，在级别与字典大小变化时
    /// 重新应用 LZMA 编码属性，并在每次使用前重置编码缓冲。</para>
    /// </summary>
    /// <param name="options">Image-wide codec settings; the level, dictionary size and window are resolved
    /// exactly as the context-free overload resolves them. <para>镜像级编解码设置；级别、字典大小与窗口的解析方式
    /// 与不带上下文的重载完全相同。</para></param>
    /// <param name="context">Encoder state borrowed for this payload, or <see langword="null"/> to allocate
    /// private state for this call. <para>为本负载借用的编码器状态；为 <see langword="null"/> 时仅为本调用分配
    /// 私有状态。</para></param>
    /// <param name="source">Buffer holding the uncompressed input. <para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into. <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为输出预留的字节数。</para></param>
    /// <returns>The number of compressed bytes written to <paramref name="target"/>; the LZ4 and DEFLATE
    /// branches return zero when the encoded stream does not fit the destination. <para>写入
    /// <paramref name="target"/> 的压缩字节数；LZ4 与 DEFLATE 分支在编码流放不下目标时返回 0。</para></returns>
    internal static int AlgorithmCompress(
        ErofsOptions options,
        ErofsEncoderContext? context,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength)
        => AlgorithmCompress(ErofsCodec.FromOptions(options), options, context, source, sourceIndex,
            sourceLength, target, targetIndex, targetLength);

    /// <summary>Compresses one pcluster through an explicit codec selection, resolving the level, dictionary and
    /// window the way <see cref="AlgorithmCompress(ErofsOptions, ErofsEncoderContext?, byte[], int, int, byte[], int, int)"/>
    /// does. A dual-algorithm planner calls this with the secondary codec for the same payload.
    /// <para>经显式编解码器选择压缩单个 pcluster，并按与选项重载相同的方式解析等级、字典与窗口。双算法规划器对同一负载用
    /// 次编解码器调用本重载。</para></summary>
    internal static int AlgorithmCompress(
        ErofsCodec codec,
        ErofsOptions options,
        ErofsEncoderContext? context,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength)
    {
        ValidateRange(source, sourceIndex, sourceLength, nameof(source));
        ValidateRange(target, targetIndex, targetLength, nameof(target));
        var level = ResolveLevel(codec);
        var windowBits = ResolveWindowBits(options, codec);
        var dictionarySize = ResolveDictionarySize(options, codec);
        return codec.Algorithm switch
        {
            ErofsCompressionAlgorithm.Lz4 => CompressLz4(source, sourceIndex, sourceLength, target, targetIndex,
                targetLength, level, codec.UsesLz4HighCompression),
            ErofsCompressionAlgorithm.Lzma => CompressLzma(source, sourceIndex, sourceLength, target, targetIndex,
                targetLength, level, dictionarySize, context),
            ErofsCompressionAlgorithm.Deflate => CompressDeflate(source, sourceIndex, sourceLength, target,
                targetIndex, targetLength, level, windowBits, codec.DeflateEncoder, context),
            ErofsCompressionAlgorithm.Zstd => CompressZstd(source, sourceIndex, sourceLength, target, targetIndex,
                targetLength, level, windowBits,
                context?.RentZstd(Math.Clamp(level, ErofsCompressionLevel.ZstdLowest,
                    ErofsCompressionLevel.ZstdBest), windowBits)),
            _ => throw new ArgumentOutOfRangeException(nameof(codec), codec.Algorithm,
                "Unknown EROFS compression algorithm."),
        };
    }

    /// <summary>Algorithm-dispatched decompression (dictSize/windowBits use the codec defaults).
    /// <para>按算法分派解压（dictSize/windowBits 使用默认值）。</para></summary>
    /// <param name="algorithm">EROFS codec branch used to decode.
    /// <para>用于解码的 EROFS 编解码分支。</para></param>
    /// <param name="source">Buffer holding the compressed input.<para>存放压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the compressed region starts.
    /// <para><paramref name="source"/> 中压缩区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of compressed bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的压缩字节数。</para></param>
    /// <param name="target">Buffer the decompressed bytes are written into.
    /// <para>写入解压字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>, which for LZMA and DEFLATE is also the exact expected decompressed size.
    /// <para><paramref name="target"/> 中为输出预留的字节数；对 LZMA 与 DEFLATE 同时是期望的解压长度。</para></param>
    /// <returns>The number of decompressed bytes written to <paramref name="target"/>.
    /// <para>写入 <paramref name="target"/> 的解压字节数。</para></returns>
    public static int AlgorithmDecompress(
        ErofsAlgorithm algorithm,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength)
        => AlgorithmDecompress(algorithm, source, sourceIndex, sourceLength, target, targetIndex, targetLength,
            0, 0);

    /// <summary>Algorithm-dispatched decompression, returning the decompressed byte count.
    /// <para>按算法分派解压，返回解压字节数。</para></summary>
    /// <param name="algorithm">EROFS codec branch used to decode.
    /// <para>用于解码的 EROFS 编解码分支。</para></param>
    /// <param name="source">Buffer holding the compressed input.<para>存放压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the compressed region starts.
    /// <para><paramref name="source"/> 中压缩区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of compressed bytes read from <paramref name="sourceIndex"/>.
    /// <para>自 <paramref name="sourceIndex"/> 起读取的压缩字节数。</para></param>
    /// <param name="target">Buffer the decompressed bytes are written into.
    /// <para>写入解压字节的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the output region starts.
    /// <para><paramref name="target"/> 中输出区域的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the output inside <paramref name="target"/>, which for LZMA and DEFLATE is also the exact expected decompressed size.
    /// <para><paramref name="target"/> 中为输出预留的字节数；对 LZMA 与 DEFLATE 同时是期望的解压长度。</para></param>
    /// <param name="dictSize">MicroLZMA dictionary size in bytes; <c>0</c> uses 8 MiB and values below 4096 are raised to 4096, after which the window is capped to the frame's own decoded length rounded up to a power of two, other codecs ignore it.
    /// <para>MicroLZMA 字典字节数；<c>0</c> 使用 8 MiB，小于 4096 的值提升到 4096；随后窗口被限制到该帧自身解码长度向上取整的 2 的幂，其余算法忽略。</para></param>
    /// <param name="windowBits">Validated DEFLATE window bits (8..15 or <c>0</c>) and the ZSTD maximum window log; ignored by LZ4 and LZMA.
    /// <para>经校验的 DEFLATE 窗口位数（8..15 或 <c>0</c>）与 ZSTD 最大窗口对数；LZ4 与 LZMA 忽略。</para></param>
    /// <param name="context">Decoder state held by the reading context, so consecutive pclusters reuse one ZSTD
    /// decompressor and one MicroLZMA decoder instead of rebuilding their workspace; <see langword="null"/>
    /// allocates private state for this call. <para>读取上下文持有的解码器状态，使相邻 pcluster 复用一个 ZSTD
    /// 解压器与一个 MicroLZMA 解码器而不必重建工作区；为 <see langword="null"/> 时仅为本调用分配私有状态。</para></param>
    /// <returns>The number of decompressed bytes written to <paramref name="target"/>.
    /// <para>写入 <paramref name="target"/> 的解压字节数。</para></returns>
    public static int AlgorithmDecompress(
        ErofsAlgorithm algorithm,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int dictSize,
        int windowBits,
        ErofsDecoderContext? context = null)
    {
        ValidateRange(source, sourceIndex, sourceLength, nameof(source));
        ValidateRange(target, targetIndex, targetLength, nameof(target));

        return algorithm switch
        {
            ErofsAlgorithm.Lz4 => DecompressLz4(source, sourceIndex, sourceLength, target, targetIndex, targetLength),
            ErofsAlgorithm.Lzma => DecompressLzma(source, sourceIndex, sourceLength, target, targetIndex, targetLength, dictSize, context),
            ErofsAlgorithm.Deflate => DecompressDeflate(source, sourceIndex, sourceLength, target, targetIndex, targetLength, windowBits),
            ErofsAlgorithm.Zstd => DecompressZstd(source, sourceIndex, sourceLength, target, targetIndex, targetLength, windowBits, context),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown EROFS compression algorithm."),
        };
    }

    /// <summary>
    /// Encodes the longest input prefix whose LZ4 block fits <paramref name="targetLength"/>, and reports how
    /// many input bytes that prefix covers. The bounded block encoder has no fill-output mode: it either fits
    /// the whole input or reports nothing, so the span is searched here instead. Every probe encodes into a
    /// scratch buffer sized to the codec bound, never into the caller's frame limit, because a destination
    /// capped at the limit would change which sequences the encoder accepts. The accepted prefix is re-encoded
    /// once into <paramref name="target"/>, so the emitted frame always decodes to exactly <c>consumed</c> bytes.
    /// <para>编码 LZ4 块能放进 <paramref name="targetLength"/> 的最长输入前缀，并报告该前缀覆盖的输入字节数。有界块
    /// 编码器没有填满目标的模式：它要么装下整份输入，要么什么都不输出，因此这里改为搜索该跨度。每次探测都编码进一块
    /// 按编解码器上界分配的暂存缓冲，绝不使用调用方的帧上限，因为把目标限制到上限会改变编码器接受的序列。被接受的前缀
    /// 随后再编码一次写入 <paramref name="target"/>，因此发出的帧总是恰好解码出 <c>consumed</c> 字节。</para>
    /// </summary>
    /// <param name="codec">Codec selection supplying the LZ4 level and encoder identity.
    /// <para>提供 LZ4 等级与编码器身份的编解码器选择。</para></param>
    /// <param name="context">Encoder state borrowed by the calling worker, or <see langword="null"/> to
    /// allocate private state for this call. <para>调用工作者借用的编码器状态；为 <see langword="null"/> 时仅为
    /// 本调用分配私有状态。</para></param>
    /// <param name="source">Buffer holding the uncompressed input. <para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes offered to the encoder.
    /// <para>提供给编码器的输入字节数。</para></param>
    /// <param name="target">Buffer the compressed bytes are written into.
    /// <para>写入压缩字节的缓冲区。</para></param>
    /// <param name="targetLength">Frame limit the emitted block has to fit; the encoder accepts the longest
    /// input prefix whose block stays within it. <para>发出的块必须装入的帧上限；编码器接受块仍在该上限内的
    /// 最长输入前缀。</para></param>
    /// <param name="consumed">Input bytes the emitted frame decodes to, or <c>0</c> when nothing was encoded.
    /// <para>发出的帧所解码出的输入字节数；未编码任何内容时为 <c>0</c>。</para></param>
    /// <returns>The encoded byte count, or <c>0</c> when the input or destination is empty or when not even one
    /// input byte fits the frame limit. <para>编码字节数；输入或目标为空、或连一个输入字节都放不进帧上限时为
    /// <c>0</c>。</para></returns>
    internal static int CompressLz4Fill(
        ErofsCodec codec,
        ErofsEncoderContext? context,
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetLength,
        out int consumed)
    {
        consumed = 0;
        ValidateRange(source, sourceIndex, sourceLength, nameof(source));
        ValidateRange(target, 0, targetLength, nameof(target));
        if (sourceLength == 0 || targetLength == 0)
        {
            return 0;
        }

        var highCompression = codec.UsesLz4HighCompression;
        ResolveLz4Encoder(highCompression, ResolveLevel(codec), out var level);
        var sourceSpan = source.AsSpan(sourceIndex, sourceLength);
        var targetSpan = target.AsSpan(0, targetLength);

        var written = highCompression
            ? Lz4BlockCodec.EncodeHighDestSize(sourceSpan, targetSpan, out consumed, level)
            : Lz4BlockCodec.EncodeFastDestSize(sourceSpan, targetSpan, out consumed, level);
        if (written <= 0 || written > targetLength || consumed <= 0)
        {
            consumed = 0;
            return 0;
        }

        return written;
    }

    /// <summary>
    /// Encodes one LZ4 block with the managed block encoder and reports a block that does not fit the
    /// destination as zero. This is the whole-block contract of <c>LZ4_compress_fast</c> and
    /// <c>LZ4_compress_HC</c>: the input is encoded in one pass, and nothing is emitted when the result would
    /// exceed the destination, so every caller that treats a zero return as "did not fit" keeps its predicate.
    /// A planner that wants the encoder to fill the destination and report a shorter consumed span must ask
    /// <see cref="CompressLz4Fill"/> instead; this path never truncates its input.
    /// <para>用托管块编码器输出一个 LZ4 块，并把它放不进目标的情形报为零。这正是 <c>LZ4_compress_fast</c> 与
    /// <c>LZ4_compress_HC</c> 的整块契约：输入一次编码完成，结果超出目标时不输出任何字节，因此把零返回值视为
    /// 「放不下」的调用方保持原有判定。需要编码器填满目标并报告更短消耗跨度的规划器应改用
    /// <see cref="CompressLz4Fill"/>；本路径从不截断输入。</para>
    /// </summary>
    private static int CompressLz4(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        bool highCompression)
    {
        if (sourceLength == 0 || targetLength == 0)
        {
            return 0;
        }

        ResolveLz4Encoder(highCompression, compressionLevel, out var level);
        var sourceSpan = source.AsSpan(sourceIndex, sourceLength);
        var targetSpan = target.AsSpan(targetIndex, targetLength);
        return highCompression
            ? Lz4BlockCodec.EncodeHigh(sourceSpan, targetSpan, level)
            : Lz4BlockCodec.EncodeFast(sourceSpan, targetSpan, level);
    }

    /// <summary>
    /// Resolves the level the EROFS LZ4 path hands to the selected searcher. The fast path always runs at
    /// acceleration 1; the high-complexity path uses the level directly, capped
    /// at <see cref="ErofsCompressionLevel.Lz4HighCompressionBest"/>. Levels 10 through 12 select the optimal parser,
    /// which byte-matches liblz4 1.10.0, so no cap is needed to keep it off the format path.
    /// <para>解析 EROFS LZ4 路径交给所选搜索器的等级。快速路径恒以加速度 1 运行；
    /// 高复杂度路径直接使用该等级，上限为 <see cref="ErofsCompressionLevel.Lz4HighCompressionBest"/>。10 至 12 级
    /// 选择最优解析器，其输出与 liblz4 1.10.0 逐字节相同，因此无需再用等级上限把它挡在格式路径之外。</para>
    /// </summary>
    /// <param name="highCompression"><see langword="true"/> for the LZ4HC searcher.
    /// <para>为 <see langword="true"/> 时使用 LZ4HC 搜索器。</para></param>
    /// <param name="compressionLevel">Validated level. The fast path ignores it and runs at acceleration 1; the HC
    /// path uses it as the search depth, or 9 for a negative value.
    /// <para>经校验的等级。快速路径忽略它并以加速度 1 运行；HC 路径把它用作搜索深度，
    /// 负值取 9。</para></param>
    /// <param name="level">Level handed to the selected searcher.
    /// <para>交给所选搜索器的等级。</para></param>
    private static void ResolveLz4Encoder(bool highCompression, int compressionLevel, out int level)
    {
        level = highCompression
            ? compressionLevel < 0
                ? ErofsCompressionLevel.Lz4HighCompressionDefault
                : Math.Min(compressionLevel, ErofsCompressionLevel.Lz4HighCompressionBest)
            : 1;
    }

    private static int DecompressLz4(byte[] source, int sourceIndex, int sourceLength, byte[] target, int targetIndex, int targetLength)
        => Lz4BlockCodec.Decode(source.AsSpan(sourceIndex, sourceLength), target.AsSpan(targetIndex, targetLength));

    private const int LzmaPosStateBits = 2;
    private const int LzmaLitPosBits = 0;
    private const int LzmaLitContextBits = 3;
    private const byte MicroLzmaPropertyByte =
        unchecked((byte)~((LzmaPosStateBits * 5 + LzmaLitPosBits) * 9 + LzmaLitContextBits));

    /// <summary>
    /// Compresses data into an EROFS MicroLZMA stream without a size header or EOS marker. A caller-owned
    /// <paramref name="context"/> supplies the retained encoder and intermediate buffer, whose coder
    /// properties are re-applied only when the level or dictionary size changes; without a context this
    /// call allocates both privately. The emitted bytes never depend on a previous frame, because every
    /// encode starts from reset stream state and from a buffer whose length is reset to zero.
    /// <para>将数据压缩为不含大小头和 EOS 标记的 EROFS MicroLZMA 流。调用方持有的 <paramref name="context"/>
    /// 提供保留的编码器与中间缓冲，仅当等级或字典大小变化时才重新应用编码属性；不带上下文时本调用自行分配两者。
    /// 输出字节从不依赖上一帧，因为每次编码都从重置的流状态和长度已清零的缓冲开始。</para>
    /// </summary>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>; <c>0</c>
    /// writes nothing and returns <c>0</c>. <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数；为
    /// <c>0</c> 时不写入任何内容并返回 <c>0</c>。</para></param>
    /// <param name="target">Buffer the MicroLZMA frame is written into.
    /// <para>写入 MicroLZMA 帧的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the frame starts.
    /// <para><paramref name="target"/> 中帧的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the frame inside <paramref name="target"/>.
    /// <para><paramref name="target"/> 中为帧预留的字节数。</para></param>
    /// <param name="compressionLevel">Level selecting the LZMA algorithm and fast-byte count.
    /// <para>选择 LZMA 算法与 fast-bytes 数量的等级。</para></param>
    /// <param name="dictSize">Requested dictionary size in bytes; <c>0</c> derives one capped to the frame
    /// length. <para>请求的字典字节数；<c>0</c> 按帧长推导并封顶。</para></param>
    /// <param name="context">Encoder state borrowed from <see cref="ErofsCodecStatePool"/>, or
    /// <see langword="null"/> to allocate private state for this call.
    /// <para>从 <see cref="ErofsCodecStatePool"/> 借用的编码器状态；为 <see langword="null"/> 时仅为本调用分配
    /// 私有状态。</para></param>
    /// <returns>Bytes written at <paramref name="targetIndex"/>.
    /// <para>写入 <paramref name="targetIndex"/> 处的字节数。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The frame does not fit <paramref name="targetLength"/>.
    /// <para>帧放不进 <paramref name="targetLength"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The encoder did not emit its leading size byte.
    /// <para>编码器未输出其前导大小字节。</para></exception>
    private static int CompressLzma(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        int dictSize,
        ErofsEncoderContext? context)
    {
        if (sourceLength == 0)
        {
            return 0;
        }

        var dictionarySize = ResolveLzmaDictionarySize(sourceLength, dictSize);
        var encoder = context is null ? new ErofsLzmaEncoder() : context.RentLzma(compressionLevel, dictionarySize);
        if (context is null)
        {
            ConfigureLzmaEncoder(encoder, compressionLevel, dictionarySize);
        }

        using var input = new MemoryStream(source, sourceIndex, sourceLength, writable: false);
        using var output = new BoundedWriteStream(target, targetIndex, targetLength);
        var start = output.Position;

        output.WriteByte(MicroLzmaPropertyByte);
        var raw = context?.LzmaOutput ?? new MemoryStream();
        try
        {
            raw.SetLength(0);
            encoder.Code(input, raw, sourceLength, sourceLength);
            var rawBytes = raw.GetBuffer();
            if (raw.Length <= 0 || rawBytes[0] != 0)
            {
                throw new InvalidOperationException("LZMA encoder did not produce its leading 0x00 byte.");
            }

            var payload = raw.Length - 1;
            var room = targetLength - (int)output.Position;
            if (payload > room)
            {
                throw new FileSystemCorruptedException("LZMA compressed data exceeds the destination buffer.");
            }

            output.Write(rawBytes, 1, checked((int)payload));
            return checked((int)(output.Position - start));
        }
        finally
        {
            if (context is null)
            {
                raw.Dispose();
            }
            else
            {
                context.TrimLzmaOutput();
            }
        }
    }

    /// <summary>
    /// Applies the EROFS MicroLZMA coder properties (dictionary size, pb/lc/lp, algorithm and fast-byte count)
    /// to a reusable encoder. Applying unchanged values is equivalent to skipping the call, so the codec
    /// state pool only re-applies them when the level or the frame-capped dictionary size actually changes.
    /// <para>把 EROFS MicroLZMA 编码属性（字典大小、pb/lc/lp、算法与 fast-bytes 数量）应用到可复用编码器。
    /// 应用相同取值等价于跳过该调用，因此编解码状态池只在等级或按帧长封顶的字典大小确实变化时重新应用。</para>
    /// </summary>
    /// <param name="encoder">Encoder to configure. <para>待配置的编码器。</para></param>
    /// <param name="compressionLevel">Level selecting the LZMA algorithm and fast-byte count.
    /// <para>选择 LZMA 算法与 fast-bytes 数量的等级。</para></param>
    /// <param name="dictionarySize">Dictionary size in bytes already capped to the frame length.
    /// <para>已按帧长封顶的字典字节数。</para></param>
    internal static void ConfigureLzmaEncoder(ErofsLzmaEncoder encoder, int compressionLevel, int dictionarySize)
    {
        var preset = ErofsCompressionLevel.ResolveLzmaPreset(compressionLevel);
        encoder.Configure(
            dictionarySize: dictionarySize,
            posStateBits: LzmaPosStateBits,
            litContextBits: LzmaLitContextBits,
            litPosBits: LzmaLitPosBits,
            preset: preset.Preset,
            extreme: preset.Extreme);
    }

    /// <summary>
    /// LZMA decompression accepting the EROFS MicroLZMA stream (a negated property byte followed by raw LZMA
    /// data, without the .lzma 8-byte size header or an EOS marker). The frame is presented to the decoder
    /// through a zero-copy stream that reintroduces the leading zero byte, and the dictionary is tightened to
    /// the frame's own decoded length so the decoder window stays small.
    /// <para>LZMA 解压，接受 erofs 的 MicroLZMA 流（首字节为属性字节取反，随后为原始 LZMA 数据，无 .lzma
    /// 8 字节大小头与 EOS）。帧经零拷贝流（补回前导零字节）交给解码器，字典收紧到该帧自身的解码长度，
    /// 使解码窗口保持较小。</para>
    /// </summary>
    private static int DecompressLzma(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int dictSize,
        ErofsDecoderContext? context)
    {
        if (sourceLength == 0)
        {
            return 0;
        }

        if (sourceLength < 1)
        {
            throw new FileSystemCorruptedException("LZMA compressed data is empty.");
        }

        var propertyByte = (byte)~(source[sourceIndex] & 0xFF);
        var dictionarySize = dictSize > 0
            ? dictSize
            : 8 << 20;
        if (dictionarySize < (1 << 12))
        {
            dictionarySize = 1 << 12;
        }
        dictionarySize = TightenLzmaDictionarySize(dictionarySize, targetLength);

        var properties = context?.LzmaProperties ?? new byte[5];
        properties[0] = propertyByte;
        BinaryPrimitives.WriteUInt32LittleEndian(properties.AsSpan(1), (uint)dictionarySize);

        var decoder = context?.LzmaDecoder ?? new ErofsLzmaDecoder();
        decoder.SetProperties(properties);

        using var input = new MicroLzmaInputStream(source, sourceIndex, sourceLength);
        using var output = new BoundedWriteStream(target, targetIndex, targetLength);

        decoder.Code(input, output, sourceLength, targetLength);
        if (output.Position != targetLength)
        {
            throw new FileSystemCorruptedException(
                $"LZMA stream produced {output.Position} bytes, expected {targetLength}.");
        }

        return checked((int)output.Position);
    }

    /// <summary>
    /// Tightens the MicroLZMA dictionary to the distance one independent frame can actually reference: a
    /// match never reaches further back than the frame's own decoded length, so that length rounded up to a
    /// power of two (at least 4096 bytes) yields a window the frame fully fits and keeps the decoder's window
    /// buffer small for small frames. Valid frames decode to exactly the same bytes because no distance can
    /// exceed the bytes the frame has already produced.
    /// <para>把 MicroLZMA 字典收紧到单个独立帧实际可能引用的距离：匹配最远只回溯到该帧自身已解出的长度，
    /// 因此把该长度向上取整到 2 的幂（至少 4096 字节）即可得到完全容纳该帧的窗口，小帧也只需很小的解码窗口
    /// 缓冲。合法帧的解码字节完全相同，因为任何距离都不会超过该帧已经产出的字节数。</para>
    /// </summary>
    private static int TightenLzmaDictionarySize(int dictionarySize, int targetLength)
    {
        if (targetLength <= 0)
        {
            return 1 << 12;
        }

        if (targetLength >= dictionarySize || targetLength > (1 << 30))
        {
            return dictionarySize;
        }

        var required = (int)BitOperations.RoundUpToPowerOf2((uint)targetLength);
        return Math.Min(dictionarySize, Math.Max(required, 1 << 12));
    }

    /// <summary>
    /// Resolves the MicroLZMA encoder dictionary: an explicit size is validated against the EROFS supported
    /// range, while <c>0</c> derives the smallest power of two that still covers the frame (at least 4096
    /// bytes). A dictionary larger than the frame can never be referenced, so capping it to the frame keeps
    /// both the encoder and the decoder workspace as small as the frame allows.
    /// <para>解析 MicroLZMA 编码字典：显式大小按 EROFS 支持区间校验，<c>0</c> 则推导仍能覆盖该帧的最小 2 的幂
    /// （至少 4096 字节）。大于帧的字典永远不可能被引用，因此按帧封顶可使编码器与解码器工作区都尽可能小。</para>
    /// </summary>
    private static int ResolveLzmaDictionarySize(int sourceLength, int dictSize)
    {
        if (dictSize > 0)
        {
            if (dictSize is < 4096 or > 8 << 20)
            {
                throw new ArgumentOutOfRangeException(nameof(dictSize), dictSize,
                    "EROFS MicroLZMA dictionaries must be between 4096 and 8388608 bytes.");
            }

            return dictSize;
        }

        var d = 1 << 12;
        while (d < sourceLength && d < (1 << 23))
        {
            d <<= 1;
        }

        return d;
    }

    /// <summary>Resolves the level handed to the selected codec. The level is used as validated: LZ4 maps it inside
    /// <c>ResolveLz4Encoder</c> (ignored for the fast searcher, which runs at acceleration 1), MicroLZMA and
    /// DEFLATE resolve a negative value to their codec defaults inside their encoders, and Zstandard passes a
    /// negative value to the engine.
    /// <para>解析交给所选编解码器的等级，取值按已校验值：LZ4 在 <c>ResolveLz4Encoder</c> 内映射（快速搜索器忽略它，
    /// 恒以加速度 1 运行），MicroLZMA 与 DEFLATE 在各自编码器内把负值解析为默认值，
    /// Zstandard 把负值交给引擎。</para></summary>
    /// <param name="codec">Codec selection whose level is resolved.
    /// <para>待解析等级的编解码器选择。</para></param>
    /// <returns>The level the encoder receives.<para>编码器收到的等级。</para></returns>
    internal static int ResolveLevel(ErofsCodec codec)
        => codec.Level;

    /// <summary>
    /// Resolves the compression-configuration dictionary size for one codec:
    /// a MicroLZMA image without an explicit dictionary takes <c>min(8 MiB, pclusterblks_max &lt;&lt; 2)</c> with
    /// a 32 KiB floor, a Zstandard image takes <c>min(1 MiB, pclusterblks_max &lt;&lt; 3)</c> rounded down to a
    /// power of two, and DEFLATE takes its fixed 32 KiB window. The LZ4 record carries no dictionary.
    /// <para>解析某个编解码器的压缩配置字典大小：未显式指定字典的 MicroLZMA 镜像取
    /// <c>min(8 MiB, pclusterblks_max &lt;&lt; 2)</c> 且下限 32 KiB；Zstandard 镜像取
    /// <c>min(1 MiB, pclusterblks_max &lt;&lt; 3)</c> 并向下取 2 的幂；DEFLATE 取固定的 32 KiB 窗口。LZ4 记录不携带字典。
    /// </para></summary>
    /// <param name="options">Validated build options carrying the pcluster budget.
    /// <para>携带 pcluster 预算的已校验构建选项。</para></param>
    /// <param name="codec">Codec whose dictionary is resolved.
    /// <para>待解析字典的编解码器。</para></param>
    /// <returns>The dictionary size in bytes, or <c>0</c> for a codec without a dictionary field.
    /// <para>字典字节数；无字典字段的编解码器为 <c>0</c>。</para></returns>
    internal static int ResolveDictionarySize(ErofsOptions options, ErofsCodec codec)
    {
        if (codec.DictionarySize > 0)
        {
            return codec.DictionarySize;
        }

        // A zero pcluster budget means the block size (no pcluster cap was requested), so the derived dictionary has
        // to resolve it the same way; using the raw zero would collapse the default window onto its 1 KiB floor.
        // 零 pcluster 预算表示块大小（未给出 pcluster 上限时），派生的字典必须同样解析；直接使用零会把默认窗口
        // 塌到 1 KiB 下限。
        var pclusterBudget = options.MaxPclusterSize == 0 ? options.BlockSize : options.MaxPclusterSize;
        return codec.Algorithm switch
        {
            ErofsCompressionAlgorithm.Lzma => Math.Max(32 * 1024,
                (int)Math.Min(8 << 20, (long)pclusterBudget * 4)),
            ErofsCompressionAlgorithm.Zstd => FloorPowerOfTwo(
                Math.Min(1 << 20, (long)pclusterBudget * 8)),
            ErofsCompressionAlgorithm.Deflate => 1 << 15,
            _ => 0,
        };
    }

    /// <summary>
    /// Resolves the window field one codec's compression-configuration record carries: DEFLATE's window bits,
    /// or a Zstandard frame window log. An explicit option wins; otherwise DEFLATE keeps its fixed 15 and
    /// Zstandard derives the log from its dictionary size, which is what the record stores.
    /// <para>解析某个编解码器压缩配置记录携带的窗口字段：DEFLATE 的窗口位数，或 Zstandard 的帧窗口对数。显式选项优先；
    /// 否则 DEFLATE 保持固定的 15，Zstandard 由字典大小推导对数，这正是记录存放的值。</para>
    /// </summary>
    /// <param name="options">Validated build options carrying the window declaration.
    /// <para>携带窗口声明的已校验构建选项。</para></param>
    /// <param name="codec">Codec whose window is resolved.
    /// <para>待解析窗口的编解码器。</para></param>
    /// <returns>The window bits or window log the record stores, or <c>0</c> when the codec has no window field.
    /// <para>记录存放的窗口位数或窗口对数；无窗口字段的编解码器为 <c>0</c>。</para></returns>
    internal static int ResolveWindowBits(ErofsOptions options, ErofsCodec codec)
    {
        if (codec.WindowBits > 0)
        {
            return codec.WindowBits;
        }

        return codec.Algorithm switch
        {
            ErofsCompressionAlgorithm.Deflate => 15,
            ErofsCompressionAlgorithm.Zstd => Math.Clamp(
                BitOperations.Log2((uint)ResolveDictionarySize(options, codec)), 10, 20),
            _ => 0,
        };
    }

    /// <summary>Rounds a positive value down to a power of two, which is the form Zstandard dictionaries must take.
    /// <para>把正值向下取到 2 的幂，即 Zstandard 字典必须采用的形态。</para></summary>
    /// <param name="value">Value to round; non-positive values yield <c>0</c>.
    /// <para>待取整的值；非正值返回 <c>0</c>。</para></param>
    /// <returns>The rounded power of two.<para>取整后的 2 的幂。</para></returns>
    private static int FloorPowerOfTwo(long value)
    {
        if (value < 1)
        {
            return 0;
        }

        var clamped = (uint)Math.Min(value, uint.MaxValue);
        var rounded = BitOperations.RoundUpToPowerOf2(clamped);
        return (int)(rounded > clamped ? rounded >> 1 : rounded);
    }

    /// <summary>
    /// DEFLATE compression producing a raw DEFLATE stream (no zlib header/footer, RFC 1951, negative-window
    /// semantics) through the requested <paramref name="encoder"/>. The <see cref="ErofsDeflateEncoder.Kite"/>
    /// branch encodes straight into <paramref name="target"/> and returns <c>0</c> unless the encoder consumed the
    /// whole input, because a partial frame would leave the recorded pcluster length disagreeing with the span the
    /// decoder reads. The zlib branches encode into a private worst-case buffer and copy it only when it fits.
    /// Every branch therefore reports <c>0</c> for "does not fit", which is the planner's no-fit signal.
    /// <para>DEFLATE 压缩，经请求的 <paramref name="encoder"/> 输出原始 DEFLATE 流（无 zlib 头/尾，RFC 1951，负
    /// windowBits 语义）。<see cref="ErofsDeflateEncoder.Kite"/> 分支直接编码进 <paramref name="target"/>，只要编码器
    /// 未消耗全部输入就返回 <c>0</c>，因为不完整的帧会让记录下来的 pcluster 长度与解码器读取的跨度不一致。zlib 分支
    /// 先写入私有的最坏情况缓冲，仅在放得下时复制。因此每个分支都以 <c>0</c> 表示「放不下」，这正是规划器的信号。</para>
    /// </summary>
    /// <param name="source">Buffer holding the uncompressed input.<para>存放未压缩输入的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the input region starts.
    /// <para><paramref name="source"/> 中输入区域的起始偏移。</para></param>
    /// <param name="sourceLength">Number of input bytes read from <paramref name="sourceIndex"/>; <c>0</c>
    /// writes nothing and returns <c>0</c>. <para>自 <paramref name="sourceIndex"/> 起读取的输入字节数；为
    /// <c>0</c> 时不写入任何内容并返回 <c>0</c>。</para></param>
    /// <param name="target">Buffer the raw DEFLATE stream is written into.
    /// <para>写入原始 DEFLATE 流的缓冲区。</para></param>
    /// <param name="targetIndex">Offset in <paramref name="target"/> where the stream starts.
    /// <para><paramref name="target"/> 中流的起始偏移。</para></param>
    /// <param name="targetLength">Number of bytes reserved for the stream; a stream larger than this returns
    /// <c>0</c>. <para>为流预留的字节数；流大于该值时返回 <c>0</c>。</para></param>
    /// <param name="compressionLevel">Requested level: clamped to the 0-9 range the zlib engine accepts, and mapped
    /// onto the kite encoder's 1-9 range where <c>0</c> (store-only for zlib) becomes <c>1</c>, because the kite
    /// encoder has no store-only level. <para>请求的等级：zlib 引擎截断到 0-9；交给 kite 时映射到其 1-9 区间，其中
    /// <c>0</c>（对 zlib 表示仅存储）变为 <c>1</c>，因为 kite 编码器没有仅存储等级。</para></param>
    /// <param name="windowBits">Validated DEFLATE window size. The zlib branches also use a value in 1-14 to select
    /// Huffman-only encoding; the kite encoder has no such mode, so the value is only recorded in the compression
    /// configuration and never changes its output. <para>已校验的 DEFLATE 窗口大小。zlib 分支还用它选择 Huffman-only
    /// 编码（取值 1-14）；kite 编码器没有该模式，因此该值只记录进压缩配置，绝不影响其输出。</para></param>
    /// <param name="encoder">Encoder to run: <see cref="ErofsDeflateEncoder.Kite"/> for the in-house
    /// <c>kite_deflate</c>, otherwise the in-box zlib engine, which also backs the <c>libdeflate</c> option name.
    /// <para>要运行的编码器：<see cref="ErofsDeflateEncoder.Kite"/> 对应内置的 <c>kite_deflate</c>，
    /// 否则为内置 zlib 引擎，<c>libdeflate</c> 选项名同样由它承载。</para></param>
    /// <param name="context">Encoder state borrowed by the calling planner, so consecutive probes reuse one kite
    /// encoder per level instead of allocating a match finder per probe; <see langword="null"/> allocates a
    /// throw-away encoder for this call. <para>调用规划器借用的编码器状态，使相邻探测按级别复用一个 kite 编码器，
    /// 而不是每次探测都分配匹配表；为 <see langword="null"/> 时仅为本调用新建一次性编码器。</para></param>
    /// <returns>Bytes written at <paramref name="targetIndex"/>, or <c>0</c> when the stream does not fit, the
    /// kite encoder did not consume the whole input, or the input is empty.
    /// <para>写入 <paramref name="targetIndex"/> 处的字节数；流放不下、kite 编码器未消耗全部输入或输入为空时为
    /// <c>0</c>。</para></returns>
    private static int CompressDeflate(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        int windowBits,
        ErofsDeflateEncoder encoder,
        ErofsEncoderContext? context)
    {
        ValidateDeflateWindowBits(windowBits);
        if (sourceLength == 0 || targetLength == 0)
        {
            return 0;
        }

        if (encoder == ErofsDeflateEncoder.Kite)
        {
            if (targetLength < KiteDeflateCodec.MinimumDestinationSize)
            {
                return 0;
            }

            var kiteLevel = compressionLevel <= 0
                ? 1
                : Math.Min(compressionLevel, KiteDeflateCodec.MaximumLevel);
            var kite = context?.RentKite(kiteLevel)
                ?? new KiteDeflateEncoder(kiteLevel, ErofsEncoderContext.KiteDictionarySize);
            var kiteProduced = kite.Compress(source.AsSpan(sourceIndex, sourceLength),
                target.AsSpan(targetIndex, targetLength), out var kiteConsumed);
            return kiteConsumed == sourceLength ? kiteProduced : 0;
        }

        var bound = DeflateMaximumOutputSize(sourceLength);
        var buffer = ArrayPool<byte>.Shared.Rent(bound);
        try
        {
            using var raw = new MemoryStream(buffer, 0, buffer.Length, writable: true, publiclyVisible: false);
            using (var deflate = new DeflateStream(raw, DeflateEncoderOptions(compressionLevel, windowBits),
                       leaveOpen: true))
            {
                deflate.Write(source, sourceIndex, sourceLength);
            }

            var produced = checked((int)raw.Position);
            if (produced > bound)
            {
                throw new InvalidOperationException(
                    "DEFLATE output exceeded its documented worst-case bound.");
            }

            if (produced <= 0 || produced > targetLength)
            {
                return 0;
            }

            buffer.AsSpan(0, produced).CopyTo(target.AsSpan(targetIndex, produced));
            return produced;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Builds the raw DEFLATE encoder options: the clamped level plus the Huffman-only strategy used for
    /// ZLIB4C semi-compressed pclusters, which request a reduced window size.
    /// <para>构建原始 DEFLATE 编码器选项：截断后的等级，以及 ZLIB4C 半压缩 pcluster 传入缩小窗口时
    /// 请求的 Huffman-only 策略。</para>
    /// </summary>
    /// <param name="compressionLevel">Requested level, clamped to the 0-9 range the encoder accepts.
    /// <para>请求的等级，截断到编码器接受的 0-9 区间。</para></param>
    /// <param name="windowBits">Validated window size; a value in 1-14 selects Huffman-only encoding.
    /// <para>已校验的窗口大小；取值 1-14 时选择 Huffman-only 编码。</para></param>
    /// <returns>Options producing a raw DEFLATE stream. <para>产生原始 DEFLATE 流的选项。</para></returns>
    private static ZLibCompressionOptions DeflateEncoderOptions(int compressionLevel, int windowBits)
        => new()
        {
            CompressionLevel = ErofsCompressionLevel.ResolveDeflateLevel(compressionLevel),
            CompressionStrategy = windowBits is > 0 and < 15
                ? ZLibCompressionStrategy.HuffmanOnly
                : ZLibCompressionStrategy.Default,
        };

    /// <summary>
    /// DEFLATE decompression accepting a raw DEFLATE stream (no zlib header, RFC 1951).
    /// <para>DEFLATE 解压，接受原始 DEFLATE 流（无 zlib 头，RFC 1951）。</para>
    /// </summary>
    private static int DecompressDeflate(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int windowBits)
    {
        ValidateDeflateWindowBits(windowBits);
        if (sourceLength == 0)
        {
            return 0;
        }

        try
        {
            using var input = new MemoryStream(source, sourceIndex, sourceLength, writable: false);
            using var inflater = new DeflateStream(input, CompressionMode.Decompress, leaveOpen: true);
            var written = 0;
            while (written < targetLength)
            {
                var read = inflater.Read(target, targetIndex + written, targetLength - written);
                if (read == 0)
                {
                    return written;
                }

                written += read;
            }

            if (inflater.ReadByte() != -1)
            {
                throw new FileSystemCorruptedException("DEFLATE decompressed output exceeds the destination buffer.");
            }

            return written;
        }
        catch (InvalidDataException exception)
        {
            throw new FileSystemCorruptedException("EROFS DEFLATE compressed cluster data is invalid.", exception);
        }
    }

    private static void ValidateDeflateWindowBits(int windowBits)
    {
        if (windowBits != 0 && windowBits is < 8 or > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(windowBits), "DEFLATE windows must be between 8 and 15 bits, or zero for the default.");
        }
    }

    /// <summary>
    /// ZSTD compression (the runtime's managed zstd engine) producing a standard zstd frame; when windowLog &gt; 0 the frame window log is set accordingly.
    /// <para>ZSTD 压缩（运行时内置的托管 zstd 引擎），输出标准 zstd 帧；windowLog &gt; 0 时写入帧的窗口对数。</para>
    /// </summary>
    private static int CompressZstd(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int compressionLevel,
        int windowLog,
        ZstdEncoder? reusableCompressor)
    {
        if (sourceLength == 0)
        {
            return 0;
        }

        if (reusableCompressor is null)
        {
            using var compressor = new ZstdEncoder(
                Math.Clamp(compressionLevel, ErofsCompressionLevel.ZstdLowest, ErofsCompressionLevel.ZstdBest),
                windowLog: Math.Max(0, windowLog));
            return CompressZstdFrame(compressor, source, sourceIndex, sourceLength, target, targetIndex, targetLength);
        }

        return CompressZstdFrame(reusableCompressor, source, sourceIndex, sourceLength, target, targetIndex, targetLength);
    }

    private static int CompressZstdFrame(ZstdEncoder compressor, byte[] source, int sourceIndex, int sourceLength,
        byte[] target, int targetIndex, int targetLength)
    {
        try
        {
            return compressor.Compress(source.AsSpan(sourceIndex, sourceLength), target.AsSpan(targetIndex, targetLength));
        }
        catch (CompressionException ex)
        {
            throw new InvalidOperationException(
                "ZSTD compressed output exceeds the destination buffer, or the compression parameters are invalid.", ex);
        }
    }

    /// <summary>
    /// ZSTD decompression (the runtime's managed zstd engine); when windowLog &gt; 0 the maximum window log is constrained accordingly.
    /// <para>ZSTD 解压（运行时内置的托管 zstd 引擎）；windowLog &gt; 0 时约束最大窗口对数。</para>
    /// </summary>
    private static int DecompressZstd(
        byte[] source,
        int sourceIndex,
        int sourceLength,
        byte[] target,
        int targetIndex,
        int targetLength,
        int windowLog,
        ErofsDecoderContext? context)
    {
        if (sourceLength == 0)
        {
            return 0;
        }

        if (context is null)
        {
            using var decompressor = new ZstdDecoder(maximumWindowLog: windowLog);
            return DecompressZstdFrame(decompressor, source, sourceIndex, sourceLength, target, targetIndex, targetLength);
        }

        return DecompressZstdFrame(context.RentZstd(windowLog), source, sourceIndex, sourceLength, target, targetIndex,
            targetLength);
    }

    private static int DecompressZstdFrame(ZstdDecoder decompressor, byte[] source, int sourceIndex,
        int sourceLength, byte[] target, int targetIndex, int targetLength)
    {
        try
        {
            return decompressor.Decompress(source.AsSpan(sourceIndex, sourceLength), target.AsSpan(targetIndex, targetLength));
        }
        catch (CompressionException ex)
        {
            throw new FileSystemCorruptedException(
                "ZSTD decompression failed: the compressed data is corrupt or the destination buffer is too small.", ex);
        }
    }

    /// <summary>
    /// Conservative LZMA alone-stream bound (13-byte header + input + 25% + 128, per liblzma's lzma_stream_buffer_bound).
    /// <para>.lzma 流的保守压缩上界（13 字节头 + 输入 + 25% + 128，参考 liblzma lzma_stream_buffer_bound）。</para>
    /// </summary>
    private static int LzmaMaximumOutputSize(int length) => LzmaHeaderSize + length + (length >> 2) + 128;

    /// <summary>
    /// Raw-DEFLATE worst-case bound: the larger of the stored-block form (one five-byte block header per
    /// at most 65535 input bytes) and zlib's certified one-shot bound, plus a safety margin for a final
    /// partial block and the Huffman-only strategy. The result never exceeds
    /// <see cref="int.MaxValue"/>.
    /// <para>原始 DEFLATE 的最坏情况上界：取「每至多 65535 输入字节一个 5 字节块头」的存储块形式与 zlib
    /// 经认证的一次性上界中的较大者，再加一段安全余量以覆盖末尾不完整块与 Huffman-only 策略；结果不超过
    /// <see cref="int.MaxValue"/>。</para>
    /// </summary>
    /// <param name="length">Number of uncompressed input bytes. <para>未压缩输入的字节数。</para></param>
    /// <returns>Destination bytes guaranteed to hold the encoded raw DEFLATE stream.
    /// <para>保证容纳编码后原始 DEFLATE 流的目标字节数。</para></returns>
    private static int DeflateMaximumOutputSize(int length)
    {
        var storedBlocks = ((long)length + 65534) / 65535;
        var stored = (long)length + 5 * storedBlocks + 16;
        var dynamic = (long)length + (long)(length >> 3) + 64;
        return (int)Math.Min(int.MaxValue, Math.Max(stored, dynamic));
    }

    /// <summary>
    /// Conservative ZSTD bound (the ZSTD_compressBound formula).
    /// <para>ZSTD 的保守压缩上界（ZSTD_compressBound 公式）。</para>
    /// </summary>
    private static int ZstdMaximumOutputSize(int length)
    {
        var bound = length + (length >> 8);
        if (length < (128 << 10))
        {
            bound += (128 << 10) - length;
        }

        return bound;
    }

    /// <summary>
    /// Routes the buffer-range bounds check through the shared range validator and translates the failure into
    /// <see cref="ArgumentOutOfRangeException"/> so the codec entry points keep their documented parameter contract.
    /// <para>将缓冲区范围校验交由共享范围校验器完成，并把失败转换为 <see cref="ArgumentOutOfRangeException"/>，
    /// 使编解码入口保持其文档化的参数契约。</para>
    /// </summary>
    private static void ValidateRange(byte[] buffer, int offset, int length, string paramName)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        try
        {
            Core.FileExtraction.ValidateRange(offset, length, buffer.Length, paramName);
        }
        catch (InvalidDataException)
        {
            throw new ArgumentOutOfRangeException(paramName,
                $"{paramName} range [{offset}..{offset + length}) exceeds the buffer length {buffer.Length}.");
        }
    }

    /// <summary>
    /// Read-only stream presenting one EROFS MicroLZMA frame to <see cref="ErofsLzmaDecoder"/> without copying it: the
    /// stream yields the synthetic leading zero byte the LZMA range coder expects, then the frame bytes after
    /// the property byte, exactly the sequence a rented copy would expose.
    /// <para>向 <see cref="ErofsLzmaDecoder"/> 呈现单个 EROFS MicroLZMA 帧而不复制它的只读流：先产出 LZMA 区间编码器
    /// 期望的前导零字节，随后是属性字节之后的帧字节，与租借缓冲复制出的序列完全一致。</para>
    /// </summary>
    private sealed class MicroLzmaInputStream(byte[] source, int sourceIndex, int length) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int ReadByte()
        {
            if (_position >= length)
            {
                return -1;
            }

            var value = _position == 0 ? 0 : source[sourceIndex + _position];
            _position++;
            return value;
        }

        public override int Read(Span<byte> buffer)
        {
            var count = Math.Min(buffer.Length, length - _position);
            if (count <= 0)
            {
                return 0;
            }

            if (_position == 0)
            {
                buffer[0] = 0;
                if (count > 1)
                {
                    source.AsSpan(sourceIndex + 1, count - 1).CopyTo(buffer[1..]);
                }
            }
            else
            {
                source.AsSpan(sourceIndex + _position, count).CopyTo(buffer);
            }

            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}

internal readonly struct PclusterIndex
{
    public const int Size = 8;

    public uint BlockAddress { get; }

    public ushort CompressedLength { get; }

    public byte Flags { get; }

    public bool IsPlain => (Flags & ErofsCompression.FlagPlain) != 0;

    /// <summary>
    /// Creates an index entry.
    /// <para>创建索引条目。</para>
    /// </summary>
    /// <param name="blockAddress">Value stored in the four-byte blkaddr field of the index entry.
    /// <para>写入索引条目 4 字节 blkaddr 字段的值。</para></param>
    /// <param name="compressedLength">Value stored in the two-byte len field, holding the recorded size of the
    /// pcluster in bytes up to <c>65535</c>. <para>写入 2 字节 len 字段的值，记录 pcluster 的字节长度，上限为 <c>65535</c>。</para></param>
    /// <param name="flags">Raw one-byte flag field; <see cref="IsPlain"/> reports whether the plain bit
    /// <c>0x01</c> is set. <para>原始 1 字节标志字段；<see cref="IsPlain"/> 反映 <c>0x01</c> 明文标志位是否置位。</para></param>
    public PclusterIndex(uint blockAddress, ushort compressedLength, byte flags)
    {
        BlockAddress = blockAddress;
        CompressedLength = compressedLength;
        Flags = flags;
    }

    /// <summary>
    /// Parses an index entry from bytes.
    /// <para>从字节解析索引条目。</para>
    /// </summary>
    /// <param name="data">Little-endian record starting at the first byte: four-byte blkaddr, two-byte len and
    /// the flags byte at offset <c>6</c>; the trailing byte is ignored.
    /// <para>自首字节开始的小端记录：4 字节 blkaddr、2 字节 len，偏移 <c>6</c> 处为标志字节；末尾字节被忽略。</para></param>
    /// <returns>The entry decoded from the first <c>8</c> bytes of <paramref name="data"/>.
    /// <para>由 <paramref name="data"/> 前 <c>8</c> 字节解码得到的索引条目。</para></returns>
    public static PclusterIndex FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < Size)
        {
            throw ErrorCodeTag.Tag(
                new FormatException("Pcluster index region too short."), FirmwareErrorCodes.FileSystemCorrupted);
        }

        return new PclusterIndex(
            BinaryPrimitives.ReadUInt32LittleEndian(data),
            BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4)),
            data[6]);
    }

    /// <summary>
    /// Writes the index entry into a buffer of at least 8 bytes.
    /// <para>将索引条目写入缓冲区（长度至少 8 字节）。</para>
    /// </summary>
    /// <param name="destination">Destination span of at least <c>8</c> bytes; its first eight bytes are cleared,
    /// then blkaddr, len and flags are written little-endian and the last byte stays zero.
    /// <para>至少 <c>8</c> 字节的目标区间；先清零前 8 字节，再按小端写入 blkaddr、len 与 flags，最后一字节保持为 0。</para></param>
    public void WriteTo(Span<byte> destination)
    {
        if (destination.Length < Size)
        {
            throw new ArgumentException("Pcluster index destination buffer is too small.", nameof(destination));
        }

        destination.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(destination, BlockAddress);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4), CompressedLength);
        destination[6] = Flags;
        destination[7] = 0;
    }
}

internal sealed class BoundedWriteStream : Stream
{
    private readonly byte[] _buffer;
    private readonly int _offset;
    private readonly int _length;
    private int _position;

    public BoundedWriteStream(byte[] buffer, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || length < 0 || offset > buffer.Length - length)
        {
            throw new ArgumentOutOfRangeException(nameof(length),
                $"BoundedWriteStream region [{offset}..{offset + length}) exceeds the buffer length {buffer.Length}.");
        }

        _buffer = buffer;
        _offset = offset;
        _length = length;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset > buffer.Length - count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        WriteCore(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer) => WriteCore(buffer);

    public override void WriteByte(byte value)
    {
        if (_position >= _length)
        {
            throw new InvalidOperationException("Compressed output exceeds the destination buffer length.");
        }

        _buffer[_offset + _position++] = value;
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    private void WriteCore(ReadOnlySpan<byte> buffer)
    {
        var end = checked(_position + buffer.Length);
        if (end > _length)
        {
            throw new InvalidOperationException(
                "Compressed output exceeds the destination buffer length. Allocate a larger destination buffer.");
        }

        buffer.CopyTo(_buffer.AsSpan(_offset + _position));
        _position = end;
    }
}