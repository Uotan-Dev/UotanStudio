using UotanStudio.Compress.Processor.KiteDeflate;
using UotanStudio.Compress.Processor.Lz4;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One configured compression algorithm: the on-disk algorithm id, whether a whole-buffer encoder exists (which
/// licenses unaligned extents), the resolved dictionary size and the fill-the-destination encoder itself
/// (<c>compress_destsize</c>).
/// <para>一种已配置的压缩算法：磁盘算法 id、是否存在
/// 整缓冲编码器（它才允许非对齐 extent）、已解析的字典大小，以及填满目标的编码器（<c>compress_destsize</c>）。</para>
/// </summary>
/// <remarks>
/// <para>This file is the single adaptation point between the planner and <c>UotanStudio.Compress</c>: the
/// vendored codec entry points are called here and nowhere else, so a signature change in that library is a
/// change to this file only. The two primitives used are the destination-size LZ4 entry points
/// (<c>LZ4_compress_destSize</c> / <c>LZ4_compress_HC_destSize</c>) and <c>kite_deflate</c> for DEFLATE, because
/// both report how much input they consumed, which is what fixes the pcluster split.</para>
/// <para>本文件是规划器与 <c>UotanStudio.Compress</c> 之间唯一的适配点：内嵌编解码器入口只在这里调用，因此该库的
/// 签名变化只改本文件。所用的两个原语是目标尺寸版 LZ4 入口（<c>LZ4_compress_destSize</c> /
/// <c>LZ4_compress_HC_destSize</c>）与 DEFLATE 的 <c>kite_deflate</c>，因为两者都报告消耗了多少输入，
/// 而正是它决定了 pcluster 的切分。</para>
/// </remarks>
internal abstract class ErofsPclusterCompressor
{
    /// <summary>On-disk algorithm id this compressor records (<c>z_erofs_get_compress_algorithm_id</c>).
    /// <para>本压缩器记录的磁盘算法 id（<c>z_erofs_get_compress_algorithm_id</c>）。</para></summary>
    internal abstract byte AlgorithmId { get; }

    /// <summary>Whether a whole-buffer encoder exists (<c>alg-&gt;c-&gt;compress != NULL</c>), which is what licenses
    /// unaligned compressed extents. <para>是否存在整缓冲编码器（<c>alg-&gt;c-&gt;compress != NULL</c>），
    /// 正是它允许非对齐压缩 extent。</para></summary>
    internal abstract bool SupportsUnalignedExtents { get; }

    /// <summary>Resolved dictionary size of this algorithm (<c>c-&gt;dict_size</c>); zero when it carries none.
    /// <para>本算法已解析的字典字节数（<c>c-&gt;dict_size</c>）；不携带字典时为零。</para></summary>
    internal abstract int DictionarySize { get; }

    /// <summary>Encodes the longest source prefix whose frame fits the destination
    /// (<c>erofs_compress_destsize</c>). <para>编码帧能放进目标的最长源前缀（<c>erofs_compress_destsize</c>）。</para></summary>
    /// <param name="source">Input bytes offered to the encoder. <para>提供给编码器的输入字节。</para></param>
    /// <param name="destination">Frame limit the emitted frame must fit. <para>发出的帧必须装入的目标上限。</para></param>
    /// <param name="sourceSize">Length offered on entry, encoded length on return.
    /// <para>入口为提供的长度，返回为已编码的长度。</para></param>
    /// <returns>The encoded byte count, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>编码字节数，或负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    internal abstract int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize);
}

/// <summary>
/// The LZ4 block compressor, covering both the fast searcher (<c>lz4</c>) and the high-compression one
/// (<c>lz4hc</c>): EROFS records the same algorithm id for both and only the emitted block differs.
/// <para>LZ4 块压缩器，覆盖快速搜索（<c>lz4</c>）与高压缩搜索（<c>lz4hc</c>）：EROFS 为两者记录同一算法 id，
/// 只有发出的块不同。</para>
/// </summary>
internal sealed class ErofsLz4PclusterCompressor : ErofsPclusterCompressor
{
    /// <summary>Largest match distance LZ4 records (<c>LZ4_DISTANCE_MAX</c>).
    /// <para>LZ4 记录的最大匹配距离（<c>LZ4_DISTANCE_MAX</c>）。</para></summary>
    internal const int MaximumDistance = 65535;

    private readonly bool _highCompression;
    private readonly int _level;

    /// <summary>Creates the LZ4 compressor for one build.
    /// <para>为单次构建创建 LZ4 压缩器。</para></summary>
    /// <param name="highCompression">Whether the HC searcher is used (<c>-zlz4hc</c>).
    /// <para>是否使用 HC 搜索器（<c>-zlz4hc</c>）。</para></param>
    /// <param name="level">HC search depth; negative selects the encoder default.
    /// <para>HC 搜索深度；负值使用编码器默认值。</para></param>
    internal ErofsLz4PclusterCompressor(bool highCompression, int level)
    {
        _highCompression = highCompression;
        _level = level;
    }

    /// <inheritdoc/>
    internal override byte AlgorithmId => 0;

    /// <inheritdoc/>
    internal override bool SupportsUnalignedExtents => false;

    /// <inheritdoc/>
    internal override int DictionarySize => 0;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        var written = _highCompression
            ? Lz4BlockCodec.EncodeHighDestSize(source, destination, out var consumed, _level)
            : Lz4BlockCodec.EncodeFastDestSize(source, destination, out consumed, 1);
        if (written <= 0)
        {
            // An empty answer from the destination-size encoder maps to -EFAULT.
            // 目标尺寸编码器的空答案映射为 -EFAULT。
            return ErofsPlannerStatus.Fault;
        }

        sourceSize = consumed;
        return written;
    }
}

/// <summary>
/// The built-in <c>kite_deflate</c> compressor, the only DEFLATE encoder this image stack ships.
/// <para>内置 <c>kite_deflate</c> 压缩器，是本镜像栈唯一自带的 DEFLATE 编码器。</para>
/// </summary>
internal sealed class ErofsKiteDeflatePclusterCompressor : ErofsPclusterCompressor
{
    /// <summary>Fixed 32 KiB window the built-in encoder always uses (<c>default_dictsize</c>).
    /// <para>内置编码器恒用的固定 32 KiB 窗口（<c>default_dictsize</c>）。</para></summary>
    internal const int DefaultDictionarySize = 1 << 15;

    private readonly int _level;
    private readonly int _dictionarySize;

    /// <summary>Creates the DEFLATE compressor for one build.
    /// <para>为单次构建创建 DEFLATE 压缩器。</para></summary>
    /// <param name="level">Compression level from 1 through 9 (<c>kite_deflate</c> scale).
    /// <para>1 到 9 的压缩级别（<c>kite_deflate</c> 尺度）。</para></param>
    /// <param name="dictionarySize">Window in bytes; zero selects the fixed 32 KiB window.
    /// <para>以字节计的窗口；零选择固定 32 KiB 窗口。</para></param>
    internal ErofsKiteDeflatePclusterCompressor(int level, int dictionarySize)
    {
        _level = level;
        _dictionarySize = dictionarySize == 0 ? DefaultDictionarySize : dictionarySize;
    }

    /// <inheritdoc/>
    internal override byte AlgorithmId => 2;

    /// <inheritdoc/>
    internal override bool SupportsUnalignedExtents => false;

    /// <inheritdoc/>
    internal override int DictionarySize => _dictionarySize;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        var written = KiteDeflateCodec.Compress(source, destination, _level, _dictionarySize, out var consumed);
        if (written <= 0)
        {
            // The deflate wrapper reports -EFAULT for a negative or empty answer.
            // deflate 包装对负值或空答案报 -EFAULT。
            return ErofsPlannerStatus.Fault;
        }

        sourceSize = consumed;
        return written;
    }
}