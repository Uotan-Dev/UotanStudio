using System.Buffers;
using LZ4.Managed;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Frameless LZ4 block primitives over spans, backed by the managed LZ4 block codec, for filesystem formats that store raw
/// blocks instead of a complete LZ4 frame.
/// <para>基于受管 LZ4 块编解码器、以 span 交换数据的无帧 LZ4 块原语，供存储原始块而非完整 LZ4 帧的文件系统格式使用。</para>
/// </summary>
/// <remarks>
/// <para>Failure travels through the return value rather than a <c>bool Try…(out int)</c> shape, because the consumers
/// use two different predicates: the F2FS cluster writer rejects <c>written &lt;= 0</c> so that a block which produced
/// nothing never reaches disk, while the F2FS and SquashFS readers reject only a negative count and treat a short but
/// valid decode as recoverable data whose length they still have to read. Folding both cases into a single
/// <see langword="false"/> would throw that length away, so the negative-return contract is preserved deliberately.</para>
/// <para>The encoder is the single LZ4 implementation this repository ships; every caller shares these spans, and no
/// second codec exists whose bytes a format could have been written with.</para>
/// <para>Lengths and capacities are assumed already bounded by the format reader that calls in — this class adds no
/// ceiling of its own, it only forwards spans, so oversized or negative lengths are the caller's check.</para>
/// </remarks>
public static class Lz4BlockCodec
{
    /// <summary>
    /// Worst-case size of the LZ4 block produced from a source of the given length, token and literal-run overhead included.
    /// <para>指定长度源数据所产生的 LZ4 块的最大字节数，含 token 与字面量段的额外开销。</para>
    /// </summary>
    /// <param name="sourceLength">Length in bytes of the block to compress; it must already be a non-negative value
    /// bounded by the calling format, nothing here re-validates it.
    /// <para>待压缩块的字节长度；调用方须保证其为非负且受自身格式上限约束的值，此处不做二次校验。</para></param>
    /// <returns>The upper bound on the bytes <see cref="Encode"/> can write, matching the block codec's own bound so a
    /// destination sized from it always holds a full block.
    /// <para><see cref="Encode"/> 可能写出的字节数上界，与块编解码器的返回值一致，因此按其长度分配的目标缓冲区必然容得下整块输出。</para></returns>
    public static int MaximumOutputSize(int sourceLength) => LZ4Codec.CompressBound(sourceLength);

    /// <summary>
    /// Compresses one frameless LZ4 block.
    /// <para>压缩单个无帧 LZ4 块。</para>
    /// </summary>
    /// <param name="source">Block payload to compress; overlapping <paramref name="source"/> and
    /// <paramref name="destination"/> is not supported and must be staged by the caller.
    /// <para>待压缩的块载荷；不支持 <paramref name="source"/> 与 <paramref name="destination"/> 重叠，需由调用方分阶段缓冲。</para></param>
    /// <param name="destination">Destination span, normally sized by <see cref="MaximumOutputSize"/>; no byte is
    /// written beyond its length.
    /// <para>目标 span，通常按 <see cref="MaximumOutputSize"/> 分配；不会写入超出其长度的位置。</para></param>
    /// <param name="level">Compression level on the block encoder's scale, where <c>0</c> is the fast
    /// searcher and <c>3</c>, <c>6</c>, <c>9</c> and <c>12</c> are the high-complexity ones. Translating a format's own
    /// level scale into that scale is the caller's job and stays in the caller: this signature exposes no third-party type.
    /// Integers outside the five named anchors are handed to the encoder unchanged.
    /// <para>采用块编解码器的压缩级别尺度：<c>0</c> 为快速搜索，<c>3</c>、<c>6</c>、<c>9</c>、<c>12</c>
    /// 走高复杂度搜索。把各格式自身的级别尺度翻译成该尺度是调用方的职责，也留在调用方：本签名不暴露任何第三方类型。
    /// 五个具名锚点之外的整数原样交给编码器。</para></param>
    /// <returns>Number of bytes written into <paramref name="destination"/>, or zero when the source is empty.
    /// <para>写入 <paramref name="destination"/> 的字节数；源为空时返回零。</para></returns>
    public static int Encode(ReadOnlySpan<byte> source, Span<byte> destination, int level)
    {
        if (source.IsEmpty)
        {
            return 0;
        }

        return level < (int)Lz4BlockLevel.High
            ? LZ4Codec.Compress(source, destination, acceleration: 1)
            : LZ4Codec.CompressHC(source, destination, level);
    }

    /// <summary>
    /// Compresses one frameless LZ4 block with the single-pass searcher at a caller-chosen acceleration, and
    /// reports a block that does not fit as zero instead of truncating it.
    /// <para>以调用方指定的加速倍率用单遍搜索压缩单个无帧 LZ4 块；放不下的块报零而不是被截断。</para>
    /// </summary>
    /// <param name="source">Block payload to compress; overlapping <paramref name="source"/> and
    /// <paramref name="destination"/> is not supported and must be staged by the caller.
    /// <para>待压缩的块载荷；不支持 <paramref name="source"/> 与 <paramref name="destination"/> 重叠，需由调用方分阶段缓冲。</para></param>
    /// <param name="destination">Destination span; no byte is written beyond its length.
    /// <para>目标 span；不会写入超出其长度的位置。</para></param>
    /// <param name="acceleration">Searcher stride, where <c>1</c> is the densest block and each step up trades
    /// ratio for speed. Values below one select the codec default.
    /// <para>搜索步长，<c>1</c> 产出最密的块，每提高一档以压缩率换速度。小于 1 的值使用编解码器默认值。</para></param>
    /// <returns>Number of bytes written into <paramref name="destination"/>, zero when the source is empty or when
    /// the encoded block does not fit the destination. <para>写入 <paramref name="destination"/> 的字节数；源为空或编码块放不进
    /// 目标时为零。</para></returns>
    /// <remarks>
    /// The zero return is the same predicate the high-compression overload reports, so a caller that treats a
    /// non-positive count as "did not fit" keeps working across both searchers. A caller that instead wants
    /// destination-filling behaviour — a decodable prefix plus the span it consumed — uses
    /// <see cref="EncodeFastDestSize"/>.
    /// <para>返回零与高压缩重载的判定一致，因此把非正值视为「放不下」的调用方在两种搜索之间都能继续工作。若需要
    /// 填满目标的行为——输出可解码前缀并报告消耗的跨度——请改用 <see cref="EncodeFastDestSize"/>。</para>
    /// </remarks>
    public static int EncodeFast(ReadOnlySpan<byte> source, Span<byte> destination, int acceleration)
    {
        if (source.IsEmpty)
        {
            return 0;
        }

        return LZ4Codec.Compress(source, destination, acceleration);
    }

    /// <summary>
    /// Compresses one frameless LZ4 block with the high-complexity searcher and reports a block that does not fit
    /// as zero instead of truncating it.
    /// <para>以高复杂度搜索压缩单个无帧 LZ4 块；放不下的块报零而不是被截断。</para>
    /// </summary>
    /// <param name="source">Block payload to compress; overlapping spans are not supported.
    /// <para>待压缩的块载荷；不支持重叠的 span。</para></param>
    /// <param name="destination">Destination span; no byte is written beyond its length.
    /// <para>目标 span；不会写入超出其长度的位置。</para></param>
    /// <param name="level">Compression level on the high-complexity scale, where <c>3</c>, <c>6</c> and <c>9</c> are
    /// the hash-chain anchors and <c>10</c> to <c>12</c> select the optimal parser. Levels below two select the
    /// codec default and values above twelve are capped, matching the block encoder's own contract.
    /// <para>高复杂度尺度的压缩级别：<c>3</c>、<c>6</c>、<c>9</c> 为哈希链锚点，<c>10</c> 到 <c>12</c> 选择最优解析器。
    /// 小于 2 的值使用编解码器默认值，大于 12 的值被截断，与块编码器自身的契约一致。</para></param>
    /// <returns>Number of bytes written into <paramref name="destination"/>, zero when the source is empty or when
    /// the encoded block does not fit the destination. <para>写入 <paramref name="destination"/> 的字节数；源为空或编码块放不进
    /// 目标时为零。</para></returns>
    public static int EncodeHigh(ReadOnlySpan<byte> source, Span<byte> destination, int level)
    {
        if (source.IsEmpty)
        {
            return 0;
        }

        return LZ4Codec.CompressHC(source, destination, level);
    }

    /// <summary>
    /// Compresses the longest prefix of <paramref name="source"/> whose frameless LZ4 block fits
    /// <paramref name="destination"/>, and reports the consumed prefix.
    /// <para>压缩 <paramref name="source"/> 中块能放进 <paramref name="destination"/> 的最长前缀，
    /// 并报告消耗的前缀长度。</para>
    /// </summary>
    /// <param name="source">Block payload to compress; treated as one independent block.
    /// <para>待压缩的块载荷，按一个独立块处理。</para></param>
    /// <param name="destination">Frame limit the emitted block must fit; its length is the target capacity.
    /// <para>发出的块必须装入的帧上限；其长度即目标容量。</para></param>
    /// <param name="consumed">Longest input prefix the emitted block decodes to, or zero when nothing fits.
    /// <para>发出的块所解码出的最长输入前缀；没有任何内容装得下时为零。</para></param>
    /// <param name="acceleration">Searcher stride, where <c>1</c> is the densest block; values below one select the
    /// codec default. <para>搜索步长，<c>1</c> 产出最密的块；小于 1 的值使用编解码器默认值。</para></param>
    /// <returns>Encoded byte count, or zero when the source or destination is empty or no input byte fits.
    /// <para>编码字节数；源或目标为空、或连一个输入字节都放不下时为零。</para></returns>
    /// <remarks>
    /// The package block encoder reports whole blocks only, so the prefix is located by exponential probing and a
    /// binary search: every probe encodes into a scratch buffer sized to <see cref="MaximumOutputSize"/>, because a
    /// destination capped at the frame limit would change which sequences the encoder accepts. The accepted prefix is
    /// encoded once more into <paramref name="destination"/>.
    /// <para>包块编码器只报告整块结果，因此前缀通过指数探测与二分搜索定位：每次探测都编码进按
    /// <see cref="MaximumOutputSize"/> 分配的暂存缓冲，因为把目标限制到帧上限会改变编码器接受的序列。被接受的前缀随后
    /// 再编码一次写入 <paramref name="destination"/>。</para>
    /// </remarks>
    public static int EncodeFastDestSize(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed, int acceleration)
    {
        consumed = 0;
        if (source.IsEmpty || destination.IsEmpty)
        {
            return 0;
        }

        return CompressDestSize(source, destination, out consumed, acceleration, level: 0,
            highCompression: false, favorDecompressionSpeed: false);
    }

    /// <summary>
    /// Compresses the longest prefix of <paramref name="source"/> whose high-compression frameless block fits
    /// <paramref name="destination"/>, and reports the consumed prefix.
    /// <para>压缩 <paramref name="source"/> 中高压缩块能放进 <paramref name="destination"/> 的最长前缀，
    /// 并报告消耗的前缀长度。</para>
    /// </summary>
    /// <param name="source">Block payload to compress; treated as one independent block.
    /// <para>待压缩的块载荷，按一个独立块处理。</para></param>
    /// <param name="destination">Frame limit the emitted block must fit; its length is the target capacity.
    /// <para>发出的块必须装入的帧上限；其长度即目标容量。</para></param>
    /// <param name="consumed">Longest input prefix the emitted block decodes to, or zero when nothing fits.
    /// <para>发出的块所解码出的最长输入前缀；没有任何内容装得下时为零。</para></param>
    /// <param name="level">High-compression level on the block encoder's scale.
    /// <para>采用块编解码器尺度的压缩级别。</para></param>
    /// <param name="favorDecompressionSpeed">High-compression levels 10-12 only : trades some ratio for faster
    /// decompression. <para>仅 10-12 级生效：以少量压缩率换取更快的解压。</para></param>
    /// <returns>Encoded byte count, or zero when the source or destination is empty or no input byte fits.
    /// <para>编码字节数；源或目标为空、或连一个输入字节都放不下时为零。</para></returns>
    /// <remarks>
    /// The prefix search follows <see cref="EncodeFastDestSize(ReadOnlySpan{byte}, Span{byte}, out int, int)"/> and
    /// runs the high-compression encoder for every probe.
    /// <para>前缀搜索方式与 <see cref="EncodeFastDestSize(ReadOnlySpan{byte}, Span{byte}, out int, int)"/> 相同，
    /// 每次探测都运行高压缩编码器。</para>
    /// </remarks>
    public static int EncodeHighDestSize(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed, int level,
        bool favorDecompressionSpeed = false)
    {
        consumed = 0;
        if (source.IsEmpty || destination.IsEmpty)
        {
            return 0;
        }

        return CompressDestSize(source, destination, out consumed, LZ4Codec.DefaultAcceleration, level,
            highCompression: true, favorDecompressionSpeed);
    }

    private static int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed,
        int acceleration, int level, bool highCompression, bool favorDecompressionSpeed)
    {
        consumed = 0;
        var bound = LZ4Codec.CompressBound(source.Length);
        if (destination.Length >= bound)
        {
            var direct = CompressBlock(source, destination, acceleration, level, highCompression, favorDecompressionSpeed);
            if (direct > 0)
            {
                consumed = source.Length;
            }

            return direct;
        }

        var scratch = ArrayPool<byte>.Shared.Rent(bound);
        try
        {
            var scratchSpan = scratch.AsSpan(0, bound);
            var whole = CompressBlock(source, scratchSpan, acceleration, level, highCompression, favorDecompressionSpeed);
            if (whole > 0 && whole <= destination.Length)
            {
                scratchSpan[..whole].CopyTo(destination);
                consumed = source.Length;
                return whole;
            }

            var accepted = 0;
            var lastLength = source.Length - 1;
            for (var probe = 1; probe <= lastLength;
                 probe = (int)Math.Min((long)probe * 2, lastLength))
            {
                if (Probe(source, probe, scratchSpan, destination.Length, acceleration, level, highCompression,
                        favorDecompressionSpeed) <= 0)
                {
                    break;
                }

                accepted = probe;
                if (probe == lastLength)
                {
                    break;
                }
            }

            if (accepted == 0)
            {
                return 0;
            }

            var low = accepted;
            var high = (int)Math.Min((long)accepted * 2, lastLength);
            while (low < high)
            {
                var middle = low + ((high - low + 1) / 2);
                if (Probe(source, middle, scratchSpan, destination.Length, acceleration, level, highCompression,
                        favorDecompressionSpeed) > 0)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            var written = CompressBlock(source[..low], destination, acceleration, level, highCompression,
                favorDecompressionSpeed);
            if (written <= 0 || written > destination.Length)
            {
                return 0;
            }

            consumed = low;
            return written;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static int Probe(ReadOnlySpan<byte> source, int prefixLength, Span<byte> scratch, int frameLimit,
        int acceleration, int level, bool highCompression, bool favorDecompressionSpeed)
    {
        var written = CompressBlock(source[..prefixLength], scratch, acceleration, level, highCompression,
            favorDecompressionSpeed);
        return written > 0 && written <= frameLimit ? written : 0;
    }

    private static int CompressBlock(ReadOnlySpan<byte> source, Span<byte> destination, int acceleration, int level,
        bool highCompression, bool favorDecompressionSpeed)
        => highCompression
            ? LZ4Codec.CompressHC(source, destination, level, favorDecompressionSpeed)
            : LZ4Codec.Compress(source, destination, acceleration);

    /// <summary>
    /// Decompresses one frameless LZ4 block.
    /// <para>解压单个无帧 LZ4 块。</para>
    /// </summary>
    /// <param name="source">Stored block bytes, treated as untrusted; they are consumed through the span and never
    /// copied into an internal buffer.
    /// <para>存储的块字节，按不可信输入处理；仅经 span 消费，不会复制到内部缓冲区。</para></param>
    /// <param name="destination">Decode capacity; its length is the hard ceiling the block has to fit into.
    /// <para>解码容量；其长度即块输出必须容纳的硬上限。</para></param>
    /// <returns>Number of bytes produced, which is smaller than <paramref name="destination"/> whenever the stored
    /// block decodes to fewer bytes than the offered capacity. A negative value means the bitstream is corrupt or demands
    /// more room than <paramref name="destination"/> provides. Both cases surface through the return value instead of an
    /// exception, so each caller picks its own predicate and still receives the produced count when the decode succeeded
    /// but came up short.
    /// <para>产生的字节数；当存储块的实际解压结果少于给定容量时会小于 <paramref name="destination"/> 的长度。负值表示位流损坏
    /// 或其所需空间超出 <paramref name="destination"/>。两种情形都通过返回值而非异常呈现，
    /// 因此调用方可自行选择判定条件，并在解压成功但长度不足时仍拿到实际字节数。</para></returns>
    public static int Decode(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (source.IsEmpty)
        {
            return 0;
        }

        return LZ4Codec.Decompress(source, destination);
    }

    /// <summary>
    /// Decompresses as much of one frameless LZ4 block as fits into the destination and reports how many bytes that was.
    /// <para>尽可能多地解压单个无帧 LZ4 块到目标缓冲区，并报告实际产出的字节数。</para>
    /// </summary>
    /// <param name="source">Stored block bytes, treated as untrusted. <para>存储的块字节，按不可信输入处理。</para></param>
    /// <param name="destination">Decode capacity; the sequence stops once it is full, so the produced bytes are the
    /// prefix of the block's plaintext rather than an error.
    /// <para>解码容量；填满即停止，因此产出的是块明文的开头一段而非错误。</para></param>
    /// <returns>Number of bytes written, which may equal <paramref name="destination"/>'s length when the block continues
    /// past it. A negative value means the bitstream ran out of input or is corrupt.
    /// <para>写入的字节数；块继续超出目标长度时等于 <paramref name="destination"/> 的长度。负值表示位流输入耗尽或已损坏。</para></returns>
    /// <remarks>
    /// <para>Formats whose stored block may be a prefix of the plaintext they describe — the LZ4DIFF source of an OTA
    /// delta patch — need this instead of <see cref="Decode"/>: a full decode would report an error for a block that is
    /// simply longer than the destination, while the prefix it does produce is exactly the payload those formats store.
    /// This is a bounded, safe LZ4 block decoder: it never reads past <paramref name="source"/> nor writes past
    /// <paramref name="destination"/>, and stops at the first sequence that would fill the destination.</para>
    /// <para>存储块可能只是其明文前缀的格式——OTA 增量补丁的 LZ4DIFF 源——需要本方法而非 <see cref="Decode"/>：
    /// 完整解码会把「块本身长于目标」报成错误，而它实际产出的前缀正是这类格式所存储的载荷。
    /// 本方法是有界且安全的 LZ4 块解码器：绝不越过 <paramref name="source"/> 读取，也不越过
    /// <paramref name="destination"/> 写入，并在第一个会填满目标的序列处停止。</para>
    /// </remarks>
    public static int PartialDecode(ReadOnlySpan<byte> source, Span<byte> destination)
        => PartialDecodeCore(source, destination);

    private static int PartialDecodeCore(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        const int runMask = 15;
        const int matchLengthMask = 15;
        const int minimumMatch = 4;

        if (source.IsEmpty)
        {
            return 0;
        }

        if (destination.IsEmpty)
        {
            return -2;
        }

        var inputPosition = 0;
        var outputPosition = 0;
        var inputLength = source.Length;
        var outputLength = destination.Length;

        while (true)
        {
            if (inputPosition >= inputLength)
            {
                return -1;
            }

            var token = source[inputPosition++];
            long literalLength = token >> 4;
            if (literalLength == runMask)
            {
                int extension;
                do
                {
                    if (inputPosition >= inputLength)
                    {
                        return -1;
                    }

                    extension = source[inputPosition++];
                    literalLength += extension;
                    if (literalLength > inputLength)
                    {
                        return -1;
                    }
                }
                while (extension == 255);
            }

            if (literalLength > inputLength - inputPosition)
            {
                return -1;
            }

            var literalCount = (int)literalLength;
            if (literalCount > outputLength - outputPosition)
            {
                literalCount = outputLength - outputPosition;
                source.Slice(inputPosition, literalCount).CopyTo(destination.Slice(outputPosition, literalCount));
                return outputLength;
            }

            source.Slice(inputPosition, literalCount).CopyTo(destination.Slice(outputPosition, literalCount));
            inputPosition += literalCount;
            outputPosition += literalCount;

            if (inputPosition >= inputLength)
            {
                return outputPosition;
            }

            if (inputLength - inputPosition < 2)
            {
                return -1;
            }

            var offset = source[inputPosition] | (source[inputPosition + 1] << 8);
            inputPosition += 2;
            if (offset <= 0 || offset > outputPosition)
            {
                return -1;
            }

            long matchLength = token & matchLengthMask;
            if (matchLength == matchLengthMask)
            {
                int extension;
                do
                {
                    if (inputPosition >= inputLength)
                    {
                        return -1;
                    }

                    extension = source[inputPosition++];
                    matchLength += extension;
                }
                while (extension == 255);
            }

            matchLength += minimumMatch;
            var matchCount = (int)Math.Min(matchLength, outputLength - outputPosition);
            var matchStart = outputPosition - offset;
            for (var i = 0; i < matchCount; i++)
            {
                destination[outputPosition + i] = destination[matchStart + i];
            }

            outputPosition += matchCount;
            if (outputPosition == outputLength)
            {
                return outputLength;
            }
        }
    }
}