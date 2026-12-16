using System.Buffers;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Zstd;
using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// A compressor that also owns a whole-buffer encoder (<c>alg-&gt;c-&gt;compress != NULL</c>), which is what licenses
/// the unaligned compressed extent layout of a 48-bit image. Only Zstandard carries one; MicroLZMA has none, so a
/// 48-bit MicroLZMA build stays aligned.
/// <para>同时拥有整缓冲编码器的压缩器（<c>alg-&gt;c-&gt;compress != NULL</c>），正是它允许 48 位镜像使用非对齐压缩
/// extent 布局。只有 Zstandard 携带它；MicroLZMA 没有，因此 48 位 MicroLZMA 构建保持对齐。</para>
/// </summary>
internal interface IErofsWholeBufferPclusterCompressor
{
    /// <summary>Encodes the whole span into one frame (<c>compress</c>).
    /// <para>把整个跨度编码为一帧（<c>compress</c>）。</para></summary>
    /// <param name="source">Input bytes offered to the encoder. <para>提供给编码器的输入字节。</para></param>
    /// <param name="destination">Destination the frame must fit. <para>帧必须装入的目标。</para></param>
    /// <returns>Encoded bytes, <see cref="ErofsPlannerStatus.NoSpace"/> when the frame does not fit, or another
    /// negative status. <para>编码字节数；帧放不下时为 <see cref="ErofsPlannerStatus.NoSpace"/>，或另一个负状态。</para></returns>
    int Compress(ReadOnlySpan<byte> source, Span<byte> destination);
}

/// <summary>
/// The MicroLZMA compressor. It has no whole-buffer encoder, so it never licenses unaligned extents, and its
/// <c>compress_destsize</c> encodes the longest source prefix whose frame fits the destination: liblzma ends the
/// MicroLZMA stream at the byte boundary the output budget reaches, which is why the carried-over input length
/// decides the pcluster split.
/// <para>MicroLZMA 压缩器。它没有整缓冲编码器，因此从不允许非对齐 extent；其 <c>compress_destsize</c> 编码帧能放进
/// 目标的最长源前缀：liblzma 在输出预算到达的字节边界结束 MicroLZMA 流，因此其携带的输入长度决定 pcluster 切分。</para>
/// </summary>
/// <remarks>
/// <para>The managed encoder the repository reuses encodes a whole span and reports failure when the frame does
/// not fit, so the fill-the-destination contract is reconstructed here: the largest fitting prefix is searched
/// for, and the frame of that prefix is the stream that carried-over length produces.</para>
/// <para>仓库复用的托管编码器只能编码整段并在帧放不下时报错，因此「填满目标」的契约在此重建：搜索放得下的最长
/// 前缀，该前缀的帧就是该携带长度所对应的流。</para>
/// </remarks>
internal sealed class ErofsMicroLzmaPclusterCompressor : ErofsPclusterCompressor
{
    /// <summary>Smallest dictionary liblzma accepts for the EROFS frame (<c>4096</c>).
    /// <para>liblzma 为该 EROFS 帧接受的最小字典（<c>4096</c>）。</para></summary>
    internal const int MinimumDictionarySize = 1 << 12;

    /// <summary>Largest dictionary the record can carry (<c>Z_EROFS_LZMA_MAX_DICT_SIZE</c>, 8 MiB).
    /// <para>记录可携带的最大字典（<c>Z_EROFS_LZMA_MAX_DICT_SIZE</c>，8 MiB）。</para></summary>
    internal const int MaximumDictionarySize = 8 << 20;

    private readonly int _level;
    private readonly int _dictionarySize;

    /// <summary>Creates the MicroLZMA compressor for one build.
    /// <para>为单次构建创建 MicroLZMA 压缩器。</para></summary>
    /// <param name="level">MicroLZMA level; a negative value selects preset 6 (<c>LZMA_PRESET_DEFAULT</c>).
    /// <para>MicroLZMA 等级；负值选择预设 6（<c>LZMA_PRESET_DEFAULT</c>）。</para></param>
    /// <param name="dictionarySize">Resolved dictionary size from <c>setdictsize</c>.
    /// <para>由 <c>setdictsize</c> 解析出的字典字节数。</para></param>
    internal ErofsMicroLzmaPclusterCompressor(int level, int dictionarySize)
    {
        _level = level;
        _dictionarySize = Math.Clamp(dictionarySize, MinimumDictionarySize, MaximumDictionarySize);
    }

    /// <inheritdoc/>
    internal override byte AlgorithmId => (byte)ErofsAlgorithm.Lzma;

    /// <inheritdoc/>
    internal override bool SupportsUnalignedExtents => false;

    /// <inheritdoc/>
    internal override int DictionarySize => _dictionarySize;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        if (sourceSize <= 0 || destination.Length <= 0)
        {
            return ErofsPlannerStatus.Fault;
        }

        var offered = Math.Min(sourceSize, source.Length);
        // The reused encoder entry point takes an array, so the offered span is copied once per pcluster; the
        // match finder dominates the cost, not this copy.
        // 复用的编码器入口接受数组，因此每个 pcluster 复制一次提供的跨度；开销由匹配查找器主导，而非这次复制。
        var input = ArrayPool<byte>.Shared.Rent(offered);
        source[..offered].CopyTo(input);
        var scratch = ArrayPool<byte>.Shared.Rent(destination.Length);
        try
        {
            var accepted = Math.Min(offered, destination.Length);
            var best = Encode(input, 0, accepted, scratch, destination.Length);
            if (best <= 0)
            {
                // Halve until a prefix fits. A one-byte span always fits a destination of at least one block,
                // so reaching zero means the destination is unusable.
                // 折半直到某个前缀放得下。一个块的预算总能装下一字节跨度，降到零说明目标不可用。
                while (best <= 0 && accepted > 1)
                {
                    accepted = Math.Max(1, accepted / 2);
                    best = Encode(input, 0, accepted, scratch, destination.Length);
                }

                if (best <= 0)
                {
                    return ErofsPlannerStatus.NoSpace;
                }
            }

            // Grow the accepted prefix while its frame still fits, then bisect the last gap so the answer is the
            // longest fitting prefix, which is the length the fill-the-destination contract carries over.
            // 只要帧仍放得下就扩大接受的前缀，随后二分最后一段空隙，使答案是最长可容纳前缀，即填满目标的契约所携带的
            // 长度。
            var low = accepted;
            while (low < offered)
            {
                var next = Math.Min(offered, Math.Max(low + 1, low * 2));
                var written = Encode(input, 0, next, scratch, destination.Length);
                if (written > 0)
                {
                    low = next;
                    best = written;
                    continue;
                }

                var fits = low;
                var fails = next;
                while (fails - fits > 1)
                {
                    var middle = fits + ((fails - fits) / 2);
                    var probe = Encode(input, 0, middle, scratch, destination.Length);
                    if (probe > 0)
                    {
                        fits = middle;
                        best = probe;
                    }
                    else
                    {
                        fails = middle;
                    }
                }

                low = fits;
                break;
            }

            if (best <= 0)
            {
                return ErofsPlannerStatus.NoSpace;
            }

            scratch.AsSpan(0, best).CopyTo(destination);
            sourceSize = low;
            return best;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(input);
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    /// <summary>Encodes one candidate prefix and reports its frame length when it fits.
    /// <para>编码一个候选前缀，并在放得下时报告其帧长度。</para></summary>
    /// <returns>The frame length, or <c>0</c> when the frame does not fit.
    /// <para>帧长度；帧放不下时为 <c>0</c>。</para></returns>
    private int Encode(byte[] source, int offset, int length, byte[] destination, int destinationLength)
    {
        try
        {
            return ErofsCompression.AlgorithmCompress(ErofsAlgorithm.Lzma, source, offset, length, destination, 0,
                destinationLength, _level, _dictionarySize, 0);
        }
        catch (Exception exception) when (exception is FileSystemCorruptedException or InvalidOperationException)
        {
            return 0;
        }
    }
}

/// <summary>
/// The Zstandard compressor. It carries both encoders, so a 48-bit image may store unaligned compressed extents,
/// and its <c>compress_destsize</c> is a binary search around <c>ZSTD_compress2</c>: every probe compresses a
/// complete frame, and the search keeps the largest prefix whose frame fits the destination.
/// <para>Zstandard 压缩器。它同时携带两种编码器，因此 48 位镜像可以存放非对齐压缩 extent；其
/// <c>compress_destsize</c> 是围绕 <c>ZSTD_compress2</c> 的二分搜索：每次探测都压缩一个完整帧，
/// 搜索保留帧能装入目标的最长前缀。</para>
/// </summary>
internal sealed class ErofsZstdPclusterCompressor : ErofsPclusterCompressor, IErofsWholeBufferPclusterCompressor,
    IDisposable
{
    /// <summary>Smallest Zstandard dictionary the EROFS record can name (<c>1 &lt;&lt; ZSTD_WINDOWLOG_ABSOLUTEMIN</c>).
    /// <para>EROFS 记录能够指名的最小 Zstandard 字典（<c>1 &lt;&lt; ZSTD_WINDOWLOG_ABSOLUTEMIN</c>）。</para></summary>
    internal const int MinimumDictionarySize = 1 << 10;

    /// <summary>Largest dictionary the record can carry (<c>Z_EROFS_ZSTD_MAX_DICT_SIZE</c>, 1 MiB).
    /// <para>记录可携带的最大字典（<c>Z_EROFS_ZSTD_MAX_DICT_SIZE</c>，1 MiB）。</para></summary>
    internal const int MaximumDictionarySize = 1 << 20;

    /// <summary>Offset the compression configuration record subtracts from the window log
    /// (<c>ZSTD_WINDOWLOG_ABSOLUTEMIN</c>). <para>压缩配置记录从窗口对数中减去的偏移量
    /// （<c>ZSTD_WINDOWLOG_ABSOLUTEMIN</c>）。</para></summary>
    internal const int WindowLogMinimum = 10;

    /// <summary>Extra destination room one probe compresses into, which is what lets the search see a frame
    /// that overflows by a few bytes (<c>dstsize + 32</c> in <c>libzstd_compress_destsize()</c>).
    /// <para>单次探测压缩时多出的目标余量，使搜索能看到仅超出几字节的帧（<c>libzstd_compress_destsize()</c> 中的
    /// <c>dstsize + 32</c>）。</para></summary>
    private const int ProbeHeadroom = 32;

    private readonly ZstdEncoder _encoder;
    private readonly int _dictionarySize;

    /// <summary>Creates the Zstandard compressor for one build.
    /// <para>为单次构建创建 Zstandard 压缩器。</para></summary>
    /// <param name="level">Zstandard level; a negative value selects the fast strategy.
    /// <para>Zstandard 等级；负值选择快速策略。</para></param>
    /// <param name="dictionarySize">Resolved dictionary size, which is also the recorded window.
    /// <para>已解析的字典字节数，同时也是记录的窗口。</para></param>
    internal ErofsZstdPclusterCompressor(int level, int dictionarySize)
    {
        _dictionarySize = Math.Clamp(dictionarySize, MinimumDictionarySize, MaximumDictionarySize);
        _encoder = new ZstdEncoder(level, default, checksum: false, windowLog: WindowLog);
    }

    /// <inheritdoc/>
    internal override byte AlgorithmId => (byte)ErofsAlgorithm.Zstd;

    /// <inheritdoc/>
    internal override bool SupportsUnalignedExtents => true;

    /// <inheritdoc/>
    internal override int DictionarySize => _dictionarySize;

    /// <summary>Window log this build records, <c>ilog2(dict_size)</c>.
    /// <para>本次构建记录的窗口对数，即 <c>ilog2(dict_size)</c>。</para></summary>
    internal int WindowLog => System.Numerics.BitOperations.Log2((uint)_dictionarySize);

    /// <inheritdoc/>
    public int Compress(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        try
        {
            return _encoder.Compress(source, destination);
        }
        catch (CompressionException)
        {
            // ZSTD_error_dstSize_tooSmall maps to the -ENOSPC branch, which the caller retries as "no real gain".
            // ZSTD_error_dstSize_tooSmall 对应 -ENOSPC 分支，调用方按「没有真实收益」处理。
            return ErofsPlannerStatus.NoSpace;
        }
    }

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        if (sourceSize <= 0 || destination.Length <= 0)
        {
            return ErofsPlannerStatus.Fault;
        }

        var offered = Math.Min(sourceSize, source.Length);
        var probeBuffer = ArrayPool<byte>.Shared.Rent(destination.Length + ProbeHeadroom);
        try
        {
            var probe = probeBuffer.AsSpan(0, destination.Length + ProbeHeadroom);
            long largest = 0;
            var largestWritten = 0;
            long missing = offered + 1L;
            long estimate = Math.Clamp((long)destination.Length * 4, 1, offered);
            while (true)
            {
                estimate = Math.Max(estimate, largest + 1);
                estimate = Math.Min(estimate, missing - 1);
                var length = (int)estimate;
                var written = EncoderProbe(source[..length], probe);
                if (written > 0)
                {
                    if (written <= destination.Length)
                    {
                        probe[..written].CopyTo(destination);
                        largest = length;
                        largestWritten = written;
                        if (missing <= largest + 1 || written + 1 >= destination.Length)
                        {
                            break;
                        }

                        estimate = Math.Max((long)destination.Length * length / written, largest + 1);
                    }
                    else
                    {
                        missing = length;
                        if (missing <= largest + 1)
                        {
                            break;
                        }

                        estimate = (largest + missing) / 2;
                    }
                }
                else
                {
                    missing = length;
                    if (missing <= largest + 1)
                    {
                        break;
                    }

                    estimate = (largest + missing) / 2;
                }
            }

            if (largest <= 0)
            {
                return ErofsPlannerStatus.NoSpace;
            }

            sourceSize = (int)largest;
            return largestWritten;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(probeBuffer);
        }
    }

    /// <summary>Compresses one complete candidate frame into the probe buffer.
    /// <para>把完整候选帧压缩进探测缓冲。</para></summary>
    /// <returns>The frame length, or a negative status when it does not fit the probe buffer.
    /// <para>帧长度；放不进探测缓冲时为负状态。</para></returns>
    private int EncoderProbe(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        try
        {
            return _encoder.Compress(source, destination);
        }
        catch (CompressionException)
        {
            return ErofsPlannerStatus.NoSpace;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _encoder.Dispose();
}