using DiscUtils.Compression;
using DiscLzx = DiscUtils.Compression.Lzx;

namespace UotanStudio.Compress.Processor.Lzx;

/// <summary>
/// Windows LZX stream and block decompression over the managed the managed filesystem implementation.
/// <para>基于托管托管文件系统实现实现的 Windows LZX 流与块解压。</para>
/// </summary>
public static class LzxCodec
{
    /// <summary>Window size in bits requested for LZX decoding. <para>LZX 解码请求的窗口位数。</para></summary>
    public const int WindowBits = 15;

    /// <summary>
    /// Decompresses a complete LZX stream into an exact-size byte array.
    /// <para>把完整 LZX 流解压为精确大小的字节数组。</para>
    /// </summary>
    /// <param name="compressed">Readable LZX stream. <para>可读的 LZX 流。</para></param>
    /// <param name="uncompressedLength">Exact number of decoded bytes to read. <para>要读取的精确解码字节数。</para></param>
    /// <returns>The decoded bytes. <para>解码后的字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="compressed"/> is <see langword="null"/>.
    /// <para><paramref name="compressed"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="uncompressedLength"/> is negative.
    /// <para><paramref name="uncompressedLength"/> 为负数。</para></exception>
    public static byte[] Decompress(Stream compressed, int uncompressedLength)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        ArgumentOutOfRangeException.ThrowIfNegative(uncompressedLength);
        using var decoder = new LzxStream(compressed, WindowBits, uncompressedLength);
        var output = GC.AllocateUninitializedArray<byte>(uncompressedLength);
        decoder.ReadExactly(output);
        return output;
    }

    /// <summary>
    /// Decompresses one LZX block into a destination span and reports the decoded byte count, returning zero when
    /// the block is malformed.
    /// <para>把一个 LZX 块解压到目标区间并报告解码字节数；块非法时返回零。</para>
    /// </summary>
    /// <param name="compressed">Raw LZX block bytes. <para>原始 LZX 块字节。</para></param>
    /// <param name="destination">Destination span bounded by the caller's expected maximum.
    /// <para>由调用方预期上限限定大小的目标区间。</para></param>
    /// <returns>The decoded byte count, or zero when the block is malformed.
    /// <para>解码字节数；块非法时为零。</para></returns>
    public static int DecompressBlock(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!DiscLzx.TryDecompress(compressed, destination, WindowBits, out _, out var written))
        {
            return 0;
        }

        return written;
    }
}