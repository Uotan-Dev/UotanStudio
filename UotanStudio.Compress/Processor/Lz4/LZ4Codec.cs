using System.Buffers;
using System.Runtime.InteropServices;
using UotanStudio.Compress.Processor.Lz4.Internal;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Fully managed implementation of the LZ4 block format. The fast searcher and the high-compression searcher
/// (levels 2 through 12) select matches deterministically for a given input and parameter set.
/// </summary>
public static class LZ4Codec
{
    /// <summary>LZ4_MAX_INPUT_SIZE</summary>
    public const int MaxInputSize = 0x7E000000;

    /// <summary>Default acceleration of <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, int)"/> (LZ4_ACCELERATION_DEFAULT).</summary>
    public const int DefaultAcceleration = LZ4Fast.ACCELERATION_DEFAULT;

    /// <summary>Maximum effective acceleration ; larger values are capped (LZ4_ACCELERATION_MAX).</summary>
    public const int MaxAcceleration = LZ4Fast.ACCELERATION_MAX;

    /// <summary>Lowest compression level selecting a high compression strategy (LZ4HC_CLEVEL_MIN).</summary>
    public const int HCMinLevel = LZ4HC.CLEVEL_MIN;

    /// <summary>Default high compression level (LZ4HC_CLEVEL_DEFAULT).</summary>
    public const int HCDefaultLevel = LZ4HC.CLEVEL_DEFAULT;

    /// <summary>First level using the optimal parser (LZ4HC_CLEVEL_OPT_MIN).</summary>
    public const int HCOptMinLevel = LZ4HC.CLEVEL_OPT_MIN;

    /// <summary>Maximum high compression level (LZ4HC_CLEVEL_MAX).</summary>
    public const int HCMaxLevel = LZ4HC.CLEVEL_MAX;

    /// <summary>
    /// Maximum compressed size in worst case scenario (LZ4_compressBound()),
    /// or 0 if <paramref name="inputSize"/> is negative or larger than <see cref="MaxInputSize"/>.
    /// </summary>
    public static int CompressBound(int inputSize) =>
        (uint)inputSize > (uint)MaxInputSize ? 0 : inputSize + (inputSize / 255) + 16;

    /// <summary>
    /// Compresses <paramref name="source"/> into <paramref name="destination"/> (LZ4_compress_fast()).
    /// Compression is guaranteed to succeed if destination.Length &gt;= <see cref="CompressBound"/>(source.Length).
    /// </summary>
    /// <param name="acceleration">1 (default) for best ratio ; each step increases speed (about +3%) and reduces ratio.
    /// Values &lt; 1 select the default, values &gt; <see cref="MaxAcceleration"/> are capped.</param>
    /// <returns>Number of bytes written into destination, or 0 if it doesn't fit.</returns>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination, int acceleration = DefaultAcceleration)
    {
        return LZ4Fast.Compress(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, acceleration);
    }

    /// <summary>
    /// Compresses <paramref name="source"/> with the high compression algorithms.
    /// </summary>
    /// <param name="level">2 to 12 : 2 = lz4mid, 3-9 = hash chain, 10-12 = optimal parser.
    /// Values &lt; 1 select <see cref="HCDefaultLevel"/>, 1 behaves as 2, values &gt; 12 are capped.</param>
    /// <param name="favorDecompressionSpeed">Levels 10-12 only : trades some ratio for faster decompression.</param>
    /// <returns>Number of bytes written into destination, or 0 if it doesn't fit.</returns>
    public static int CompressHC(ReadOnlySpan<byte> source, Span<byte> destination, int level = HCDefaultLevel,
        bool favorDecompressionSpeed = false)
    {
        return LZ4HC.Compress(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, level, favorDecompressionSpeed);
    }

    /// <summary>
    /// Compresses as much of <paramref name="source"/> as fits into <paramref name="destination"/> : the longest
    /// prefix of the input that can be stored, then all-literal output for the remainder of the budget.
    /// <para>压缩 <paramref name="source"/> 中能放进 <paramref name="destination"/> 的最长前缀，
    /// 剩余预算以全字面量输出填满。</para>
    /// </summary>
    /// <param name="consumed">Number of input bytes encoded : the length of the compressed prefix.
    /// <para>实际被压缩的输入前缀长度。</para></param>
    /// <param name="acceleration">1 (default) for best ratio ; each step increases speed (about +3%) and reduces ratio.
    /// <para>1 为默认值（最佳压缩率），每增加一档速度约 +3% 而压缩率下降。</para></param>
    /// <returns>Number of bytes written into destination (never more than its length), or 0 when it cannot store anything.
    /// A destination of at least <see cref="CompressBound"/>(source.Length) bytes compresses the whole input,
    /// exactly as <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, int)"/>.
    /// <para>写入 destination 的字节数（不超过其长度），容量不足以存储任何内容时为 0。
    /// 容量达到 <see cref="CompressBound"/>(source.Length) 时压缩整个输入，与
    /// <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, int)"/> 完全一致。</para></returns>
    public static int CompressDestSize(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed,
        int acceleration = DefaultAcceleration)
    {
        return LZ4Fast.CompressDestSize(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, acceleration, out consumed);
    }

    /// <summary>
    /// Compresses as much of <paramref name="source"/> as fits into <paramref name="destination"/> with the high
    /// compression algorithms.
    /// <para>用高压缩算法压缩 <paramref name="source"/> 中能放进 <paramref name="destination"/> 的最长前缀。</para>
    /// </summary>
    /// <param name="consumed">Number of input bytes encoded : the length of the compressed prefix.
    /// <para>实际被压缩的输入前缀长度。</para></param>
    /// <param name="level">2 to 12, as <see cref="CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/>.
    /// <para>2 到 12，含义同 <see cref="CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/>。</para></param>
    /// <param name="favorDecompressionSpeed">Levels 10-12 only : trades some ratio for faster decompression.
    /// <para>仅 10-12 级生效：以少量压缩率换取更快的解压。</para></param>
    /// <returns>Number of bytes written into destination (never more than its length), or 0 when it cannot store anything.
    /// A destination of at least <see cref="CompressBound"/>(source.Length) bytes compresses the whole input,
    /// exactly as <see cref="CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/>.
    /// <para>写入 destination 的字节数（不超过其长度），容量不足以存储任何内容时为 0。
    /// 容量达到 <see cref="CompressBound"/>(source.Length) 时压缩整个输入，与
    /// <see cref="CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/> 完全一致。</para></returns>
    public static int CompressHCDestSize(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed,
        int level = HCDefaultLevel, bool favorDecompressionSpeed = false)
    {
        return LZ4HC.CompressDestSize(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, level, favorDecompressionSpeed, out consumed);
    }

    /// <summary>
    /// Decompresses a full LZ4 block.
    /// Safe against malformed input : never reads or writes outside of the provided spans.
    /// </summary>
    /// <returns>Number of bytes decompressed into destination (necessarily &lt;= destination.Length),
    /// or a negative value if the block is malformed (-1), doesn't fit into destination (-2),
    /// or references data outside of it (-3).</returns>
    public static int Decompress(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        return LZ4Decoder.DecompressSafe(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length);
    }

    /// <summary>
    /// Compresses <paramref name="source"/>, appending the block to <paramref name="destination"/> :
    /// the writer is asked for <see cref="CompressBound"/>(source.Length) bytes.
    /// </summary>
    /// <returns>Number of bytes appended to destination.</returns>
    /// <exception cref="ArgumentOutOfRangeException">source is larger than <see cref="MaxInputSize"/>.</exception>
    public static int Compress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, int acceleration = DefaultAcceleration)
    {
        Span<byte> span = GetCompressSpan(source, destination);
        int size = Compress(source, span, acceleration);
        destination.Advance(size);
        return size;
    }

    /// <summary>
    /// Compresses <paramref name="source"/> with the high compression algorithms, appending the block
    /// to <paramref name="destination"/> : the writer is asked for <see cref="CompressBound"/>(source.Length) bytes.
    /// See <see cref="CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/> for the parameters.
    /// </summary>
    /// <returns>Number of bytes appended to destination.</returns>
    /// <exception cref="ArgumentOutOfRangeException">source is larger than <see cref="MaxInputSize"/>.</exception>
    public static int CompressHC(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, int level = HCDefaultLevel,
        bool favorDecompressionSpeed = false)
    {
        Span<byte> span = GetCompressSpan(source, destination);
        int size = CompressHC(source, span, level, favorDecompressionSpeed);
        destination.Advance(size);
        return size;
    }

    /// <summary>
    /// Decompresses a full LZ4 block, appending its content to <paramref name="destination"/> :
    /// the writer is asked for <paramref name="maxDecompressedSize"/> bytes, and advanced only on success.
    /// </summary>
    /// <returns>Number of bytes appended to destination, or a negative value as
    /// <see cref="Decompress(ReadOnlySpan{byte}, Span{byte})"/> (nothing appended).</returns>
    public static int Decompress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, int maxDecompressedSize)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDecompressedSize);
        int size = Decompress(source, BufferWriterHelper.GetSpan(destination, maxDecompressedSize).Slice(0, maxDecompressedSize));
        if (size > 0)
        {
            destination.Advance(size);
        }

        return size;
    }

    private static Span<byte> GetCompressSpan(ReadOnlySpan<byte> source, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Length, MaxInputSize, nameof(source));
        return BufferWriterHelper.GetSpan(destination, CompressBound(source.Length));
    }

    /// <summary>
    /// Compresses <paramref name="source"/> with <paramref name="dictionary"/> as history : as LZ4_loadDictSlow() of the
    /// dictionary, then LZ4_compress_fast_continue(). Decompress with
    /// <see cref="Decompress(ReadOnlySpan{byte}, Span{byte}, ReadOnlySpan{byte})"/> and the dictionary content.
    /// </summary>
    /// <returns>Number of bytes written into destination, or 0 if it doesn't fit.</returns>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination, LZ4Dictionary dictionary, int acceleration = DefaultAcceleration)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return LZ4Fast.CompressUsingDict(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, acceleration, dictionary.Fast, dictionary.Span);
    }

    /// <summary>
    /// Decompresses a full LZ4 block compressed with <paramref name="dictionary"/> as history (LZ4_decompress_safe_usingDict()) :
    /// the dictionary content (its last 64 KB are reachable), wherever it is in memory.
    /// </summary>
    /// <returns>As <see cref="Decompress(ReadOnlySpan{byte}, Span{byte})"/>.</returns>
    public static int Decompress(ReadOnlySpan<byte> source, Span<byte> destination, ReadOnlySpan<byte> dictionary)
    {
        return LZ4Decoder.DecompressSafeUsingDict(ref MemoryMarshal.GetReference(source), ref MemoryMarshal.GetReference(destination),
            source.Length, destination.Length, dictionary);
    }

    /// <summary>Convenience helper : compresses into a new array of the exact compressed size.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> source, int acceleration = DefaultAcceleration)
    {
        byte[] buffer = GC.AllocateUninitializedArray<byte>(CompressBound(source.Length));
        int size = Compress(source, buffer, acceleration);
        return buffer.AsSpan(0, size).ToArray();
    }

    /// <summary>Convenience helper : decompresses a block of known decompressed size into a new array.</summary>
    /// <exception cref="InvalidDataException">The block is malformed, or its size is not <paramref name="decompressedSize"/>.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> source, int decompressedSize)
    {
        byte[] result = GC.AllocateUninitializedArray<byte>(decompressedSize);
        int size = Decompress(source, result);
        if (size != decompressedSize)
        {
            throw new InvalidDataException(size < 0 ? $"Malformed LZ4 block (error {size})" : "Unexpected decompressed size");
        }

        return result;
    }
}