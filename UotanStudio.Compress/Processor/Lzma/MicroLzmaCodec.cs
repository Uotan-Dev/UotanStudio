using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// Decodes one raw MicroLZMA frame, the LZMA1 variant EROFS stores in a compressed pcluster: the frame starts with
/// the bitwise-negated coder-properties byte in place of the range coder's leading zero and carries no size field or
/// end marker. Decoding can be exact, where the destination is the complete plaintext, or prefix, where the
/// destination is a leading part of a plaintext that continues; the two forms mirror liblzma's
/// <c>lzma_microlzma_decoder</c> with <c>uncomp_size_is_exact</c> set or cleared.
/// <para>解码单个原始 MicroLZMA 帧，即 EROFS 压缩 pcluster 存放的 LZMA1 变体：帧以按位取反的编码器属性字节代替
/// 区间编码器的前导零，且不含长度字段或结束标记。解码可为精确形态（目标即完整明文）或前缀形态（目标只是仍在继续的
/// 明文的前一段），二者对应 liblzma <c>lzma_microlzma_decoder</c> 中 <c>uncomp_size_is_exact</c> 置位与清除的语义。</para>
/// </summary>
/// <remarks>
/// The prefix form is what a partially referenced pcluster needs: whole-file dedupe lets one inode own a pcluster
/// whose plaintext also serves other inodes, and a referencing inode owns only its leading bytes, so requiring a
/// complete frame would reject the valid stream as a boundary mismatch. The prefix form still demands that the
/// requested prefix be produced; it never reports a short or corrupt stream as success.
/// <para>被部分引用的 pcluster 需要前缀形态：整文件去重让一个 inode 拥有的 pcluster 明文同时服务其他 inode，
/// 引用方只拥有其前段字节，因此要求完整帧会把合法流误判为边界不匹配。前缀形态仍要求产出所请求的前缀，
/// 绝不会把过短或损坏的流报告为成功。</para>
/// </remarks>
public static class MicroLzmaCodec
{
    /// <summary>Smallest dictionary the format can declare, in bytes.
    /// <para>该格式可声明的最小字典字节数。</para></summary>
    public const int MinimumDictionarySize = 1 << 12;

    /// <summary>Largest dictionary the format can declare, in bytes (<c>Z_EROFS_LZMA_MAX_DICT_SIZE</c>).
    /// <para>该格式可声明的最大字典字节数（<c>Z_EROFS_LZMA_MAX_DICT_SIZE</c>）。</para></summary>
    public const int MaximumDictionarySize = 1 << 23;

    /// <summary>Decodes a complete MicroLZMA frame: the destination is the frame's entire plaintext.
    /// <para>解码完整 MicroLZMA 帧：目标即该帧的全部明文。</para></summary>
    /// <param name="source">Frame bytes starting at the coder-properties byte.
    /// <para>自编码器属性字节起始的帧字节。</para></param>
    /// <param name="destination">Plaintext destination, whose length is the exact decoded size.
    /// <para>明文目标，其长度即精确的解码字节数。</para></param>
    /// <param name="dictionarySize">Window the frame may reference, in bytes.
    /// <para>帧可引用的窗口字节数。</para></param>
    /// <returns>Plaintext bytes written, always the destination length.
    /// <para>写入的明文字节数，总是等于目标长度。</para></returns>
    /// <exception cref="CompressionException">The frame is corrupt, truncated, or decodes to a different length.
    /// <para>帧损坏、被截断，或解码长度不一致。</para></exception>
    public static int Decode(ReadOnlySpan<byte> source, Span<byte> destination, int dictionarySize)
        => Decode(source, destination, dictionarySize, exactSize: true);

    /// <summary>Decodes the leading part of a MicroLZMA frame whose plaintext continues past the destination.
    /// <para>解码一个明文超出目标的 MicroLZMA 帧的前段。</para></summary>
    /// <param name="source">Frame bytes starting at the coder-properties byte.
    /// <para>自编码器属性字节起始的帧字节。</para></param>
    /// <param name="destination">Plaintext destination, whose length is the requested prefix.
    /// <para>明文目标，其长度即所请求的前缀。</para></param>
    /// <param name="dictionarySize">Window the frame may reference, in bytes.
    /// <para>帧可引用的窗口字节数。</para></param>
    /// <returns>Plaintext bytes written, always the destination length.
    /// <para>写入的明文字节数，总是等于目标长度。</para></returns>
    /// <exception cref="CompressionException">The frame is corrupt, truncated, or does not cover the requested prefix.
    /// <para>帧损坏、被截断，或未覆盖所请求的前缀。</para></exception>
    public static int DecodePrefix(ReadOnlySpan<byte> source, Span<byte> destination, int dictionarySize)
        => Decode(source, destination, dictionarySize, exactSize: false);

    /// <summary>Decodes one MicroLZMA frame with an explicit account of what the destination means.
    /// <para>以对目标含义的显式说明解码单个 MicroLZMA 帧。</para></summary>
    /// <param name="source">Frame bytes starting at the coder-properties byte.
    /// <para>自编码器属性字节起始的帧字节。</para></param>
    /// <param name="destination">Plaintext destination. <para>明文目标。</para></param>
    /// <param name="dictionarySize">Window the frame may reference, in bytes.
    /// <para>帧可引用的窗口字节数。</para></param>
    /// <param name="exactSize"><see langword="true"/> when the destination is the frame's entire plaintext and
    /// the stream must end there; <see langword="false"/> when it is a prefix and the stream may continue.
    /// <para>为 <see langword="true"/> 时目标是该帧的全部明文且流必须在此结束；为 <see langword="false"/> 时目标只是前缀，流可以继续。</para></param>
    /// <returns>Plaintext bytes written, always the destination length.
    /// <para>写入的明文字节数，总是等于目标长度。</para></returns>
    /// <exception cref="ArgumentException">The frame is empty.
    /// <para>帧为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The dictionary is outside 4096 through 8388608 bytes.
    /// <para>字典超出 4096 至 8388608 字节。</para></exception>
    /// <exception cref="CompressionException">The frame is corrupt, truncated, or decodes to a different length.
    /// <para>帧损坏、被截断，或解码长度不一致。</para></exception>
    public static int Decode(ReadOnlySpan<byte> source, Span<byte> destination, int dictionarySize, bool exactSize)
    {
        if (source.IsEmpty)
        {
            throw new ArgumentException("A MicroLZMA frame is required.", nameof(source));
        }

        if (dictionarySize is < MinimumDictionarySize or > MaximumDictionarySize)
        {
            throw new ArgumentOutOfRangeException(nameof(dictionarySize), dictionarySize,
                "MicroLZMA dictionaries must be between 4096 and 8388608 bytes.");
        }

        if (destination.IsEmpty)
        {
            return 0;
        }

        try
        {
            return LzmaNet.MicroLzma.Decode(source, destination, dictionarySize, exactSize);
        }
        catch (LzmaNet.LzmaException exception)
        {
            throw new CompressionException(exactSize
                ? "MicroLZMA decompression failed: the frame is corrupt, truncated, or decodes to a different length."
                : "MicroLZMA prefix decompression failed: the frame is corrupt, truncated, or lacks the requested prefix.",
                exception);
        }
    }
}