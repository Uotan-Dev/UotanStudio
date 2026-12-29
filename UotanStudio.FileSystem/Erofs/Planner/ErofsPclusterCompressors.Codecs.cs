using System.Buffers;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Zstd;
using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Planner;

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

internal sealed class ErofsMicroLzmaPclusterCompressor : ErofsPclusterCompressor
{
    internal const int MinimumDictionarySize = 1 << 12;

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

    internal override byte AlgorithmId => (byte)ErofsAlgorithm.Lzma;

    internal override bool SupportsUnalignedExtents => false;

    internal override int DictionarySize => _dictionarySize;

    /// <inheritdoc/>
    internal override int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, ref int sourceSize)
    {
        if (sourceSize <= 0 || destination.Length <= 0)
        {
            return ErofsPlannerStatus.Fault;
        }

        var offered = Math.Min(sourceSize, source.Length);
        var input = ArrayPool<byte>.Shared.Rent(offered);
        source[..offered].CopyTo(input);
        var scratch = ArrayPool<byte>.Shared.Rent(destination.Length);
        try
        {
            var accepted = Math.Min(offered, destination.Length);
            var best = Encode(input, 0, accepted, scratch, destination.Length);
            if (best <= 0)
            {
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

internal sealed class ErofsZstdPclusterCompressor : ErofsPclusterCompressor, IErofsWholeBufferPclusterCompressor,
    IDisposable
{
    internal const int MinimumDictionarySize = 1 << 10;

    internal const int MaximumDictionarySize = 1 << 20;

    internal const int WindowLogMinimum = 10;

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

    internal override byte AlgorithmId => (byte)ErofsAlgorithm.Zstd;

    internal override bool SupportsUnalignedExtents => true;

    internal override int DictionarySize => _dictionarySize;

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