using UotanStudio.Compress.Processor.KiteDeflate;
using UotanStudio.Compress.Processor.Lz4;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal abstract class ErofsPclusterCompressor
{
    internal abstract byte AlgorithmId { get; }

    internal abstract bool SupportsUnalignedExtents { get; }

    internal abstract int DictionarySize { get; }

    /// <summary>Encodes the longest source prefix whose frame fits the destination.
    /// <para>编码帧能放进目标的最长源前缀。</para></summary>
    /// <param name="source">Input bytes offered to the encoder. <para>提供给编码器的输入字节。</para></param>
    /// <param name="destination">Frame limit the emitted frame must fit. <para>发出的帧必须装入的目标上限。</para></param>
    /// <param name="sourceSize">Length offered on entry, encoded length on return.
    /// <para>入口为提供的长度，返回为已编码的长度。</para></param>
    /// <returns>The encoded byte count, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>编码字节数，或负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    internal abstract int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize);
}

internal sealed class ErofsLz4PclusterCompressor : ErofsPclusterCompressor
{
    internal const int MaximumDistance = 65535;

    private readonly bool _highCompression;
    private readonly int _level;

    /// <summary>Creates the LZ4 compressor for one build.
    /// <para>为单次构建创建 LZ4 压缩器。</para></summary>
    /// <param name="highCompression">Whether the HC searcher is used.
    /// <para>是否使用 HC 搜索器。</para></param>
    /// <param name="level">HC search depth; negative selects the encoder default.
    /// <para>HC 搜索深度；负值使用编码器默认值。</para></param>
    internal ErofsLz4PclusterCompressor(bool highCompression, int level)
    {
        _highCompression = highCompression;
        _level = level;
    }

    internal override byte AlgorithmId => 0;

    internal override bool SupportsUnalignedExtents => false;

    internal override int DictionarySize => 0;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        var written = _highCompression
            ? Lz4BlockCodec.EncodeHighDestSize(source, destination, out var consumed, _level)
            : Lz4BlockCodec.EncodeFastDestSize(source, destination, out consumed, 1);
        if (written <= 0)
        {
            return ErofsPlannerStatus.Fault;
        }

        sourceSize = consumed;
        return written;
    }
}

internal sealed class ErofsKiteDeflatePclusterCompressor : ErofsPclusterCompressor
{
    internal const int DefaultDictionarySize = 1 << 15;

    private readonly int _level;
    private readonly int _dictionarySize;

    /// <summary>Creates the DEFLATE compressor for one build.
    /// <para>为单次构建创建 DEFLATE 压缩器。</para></summary>
    /// <param name="level">Compression level from 1 through 9.
    /// <para>1 到 9 的压缩级别。</para></param>
    /// <param name="dictionarySize">Window in bytes; zero selects the fixed 32 KiB window.
    /// <para>以字节计的窗口；零选择固定 32 KiB 窗口。</para></param>
    internal ErofsKiteDeflatePclusterCompressor(int level, int dictionarySize)
    {
        _level = level;
        _dictionarySize = dictionarySize == 0 ? DefaultDictionarySize : dictionarySize;
    }

    internal override byte AlgorithmId => 2;

    internal override bool SupportsUnalignedExtents => false;

    internal override int DictionarySize => _dictionarySize;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        var written = KiteDeflateCodec.Compress(source, destination, _level, _dictionarySize, out var consumed);
        if (written <= 0)
        {
            return ErofsPlannerStatus.Fault;
        }

        sourceSize = consumed;
        return written;
    }
}