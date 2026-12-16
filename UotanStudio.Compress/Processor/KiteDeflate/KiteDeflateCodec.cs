// SPDX-License-Identifier: MIT
//
// Copyright (C) 2023, Alibaba Cloud
// Copyright (C) 2023, Gao Xiang <xiang@kernel.org>
// Dual-licensed under GPL-2.0+ OR MIT; this distribution selects MIT.

namespace UotanStudio.Compress.Processor.KiteDeflate;

/// <summary>
/// One-shot entry point for the raw DEFLATE encoder.
/// <para>裸 DEFLATE 编码器的一次性入口。</para>
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Compress"/> allocates a <see cref="KiteDeflateEncoder"/> for the requested level and dictionary size on
/// every call, so each call starts from a freshly initialized encoder. Hold a <see cref="KiteDeflateEncoder"/> instance
/// directly when several buffers must share one match finder window.
/// </para>
/// <para>
/// 每次调用 <see cref="Compress"/> 都会按请求的级别与字典大小新建 <see cref="KiteDeflateEncoder"/>，因此每次压缩都从新初始化的编码器开始。
/// 需要在多个缓冲区之间共享同一个匹配窗口时，直接持有 <see cref="KiteDeflateEncoder"/> 实例。</para>
/// </remarks>
public static class KiteDeflateCodec
{
    /// <summary>Highest compression level the encoder supports. <para>编码器支持的最高压缩级别。</para></summary>
    public const int MaximumLevel = 9;

    /// <summary>Smallest destination buffer the encoder accepts. <para>编码器接受的最小目标缓冲区长度。</para></summary>
    public const int MinimumDestinationSize = 2;

    /// <summary>
    /// Returns a conservative destination size that lets one <see cref="Compress"/> call encode the whole source.
    /// <para>返回保守的目标缓冲区大小，使单次 <see cref="Compress"/> 能把整段源数据编完。</para>
    /// </summary>
    /// <param name="sourceLength">Number of source bytes to encode; must not be negative.
    /// <para>待编码的源字节数，不得为负。</para></param>
    /// <returns>The bound <c>sourceLength + (sourceLength &gt;&gt; 3) + 64</c>, clamped to the largest positive value of
    /// <see cref="int"/>. <para>上界 <c>sourceLength + (sourceLength &gt;&gt; 3) + 64</c>，溢出时截到 <see cref="int"/> 的最大正值。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceLength"/> is negative.
    /// <para><paramref name="sourceLength"/> 为负数。</para></exception>
    /// <remarks>
    /// <para>
    /// The bound is the worst case of the fixed Huffman path, which spends at most 9 bits per literal byte, plus 64
    /// bytes of slack for the per-block block header and end-of-block symbol and for the 32-bit bit register that is
    /// flushed in whole four-byte steps. The encoder never picks a dynamic tree that costs more than the fixed tree it
    /// compares against, and it falls back to stored blocks whenever those are cheaper, so a buffer of this size always
    /// leaves the budget checks enough room. EROFS planners hand in an upper bound of this magnitude, and the encoder
    /// reports <c>consumed &lt; sourceLength</c> only when the output frame itself does not fit the destination.
    /// </para>
    /// <para>
    /// 该上界来自固定 Huffman 路径的最坏情况：每个字面量最多 9 bit，再预留 64 字节给每块块头与块结束符号、
    /// 以及按整 4 字节落盘的 32 位比特寄存器。编码器不会选出比它所比较的固定树更贵的动态树，且存储块更便宜时总会回退到存储块，
    /// 因此该大小的缓冲区总能让预算检查留出余量。EROFS 规划器传入的正是这个量级的上界；只有输出帧本身装不下目标缓冲区时，
    /// 编码器才会返回小于源长度的 <c>consumed</c>。</para>
    /// </remarks>
    public static int MaximumOutputSize(int sourceLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceLength);

        var bound = (long)sourceLength + (sourceLength >> 3) + 64;

        return bound > int.MaxValue ? int.MaxValue : (int)bound;
    }

    /// <summary>
    /// Compresses a source span into a raw DEFLATE stream.
    /// <para>把源数据压缩成裸 DEFLATE 流。</para>
    /// </summary>
    /// <param name="source">Bytes to compress; they are only read. <para>待压缩字节，只读。</para></param>
    /// <param name="destination">Buffer that receives the stream. <para>接收压缩流的缓冲区。</para></param>
    /// <param name="level">Compression level from 1 (fastest) through 9 (maximum compression).
    /// <para>压缩级别，1 最快，9 压缩率最高。</para></param>
    /// <param name="dictionarySize">Sliding window size in bytes: zero selects 32768, otherwise a power of two no
    /// larger than 32768. <para>滑动窗口字节数：0 表示 32768，否则必须是不超过 32768 的 2 的幂。</para></param>
    /// <param name="consumed">Number of leading source bytes the call encoded; smaller than the source length when the
    /// destination budget ran out. <para>本次编码的源字节数；目标预算不足时小于源长度。</para></param>
    /// <returns>The number of bytes written to <paramref name="destination"/>.
    /// <para>写入 <paramref name="destination"/> 的字节数。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than
    /// <see cref="MinimumDestinationSize"/> bytes. <para><paramref name="destination"/> 短于
    /// <see cref="MinimumDestinationSize"/> 字节。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 1 through 9, or
    /// <paramref name="dictionarySize"/> is negative, larger than 32768, or not a power of two.
    /// <para><paramref name="level"/> 不在 1 到 9 之间，或 <paramref name="dictionarySize"/> 为负、超过 32768 或不是 2 的幂。</para></exception>
    /// <remarks>
    /// <para>
    /// An empty source returns zero bytes and leaves <paramref name="consumed"/> at zero. A destination shorter than
    /// <see cref="MinimumDestinationSize"/> bytes is rejected.
    /// </para>
    /// <para>
    /// 空源返回 0 字节且 <paramref name="consumed"/> 为 0。短于 <see cref="MinimumDestinationSize"/> 字节的目标缓冲区会被拒绝。
    /// </para>
    /// </remarks>
    public static int Compress(
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int level,
        int dictionarySize,
        out int consumed)
    {
        if (destination.Length < MinimumDestinationSize)
        {
            throw new ArgumentException("Destination buffer must hold at least two bytes.", nameof(destination));
        }

        if (source.IsEmpty)
        {
            consumed = 0;
            return 0;
        }

        var encoder = new KiteDeflateEncoder(level, dictionarySize);

        return encoder.Compress(source, destination, out consumed);
    }
}