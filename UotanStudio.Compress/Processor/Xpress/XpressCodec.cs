using DiscUtils.Compression;

namespace UotanStudio.Compress.Processor.Xpress;

/// <summary>
/// Windows XPRESS block decoders (plain LZ77 and the Huffman variant) over the managed the managed filesystem implementation.
/// <para>基于托管托管文件系统实现实现的 Windows XPRESS 块解码器（普通 LZ77 与 Huffman 变体）。</para>
/// </summary>
public static class XpressCodec
{
    /// <summary>
    /// Decompresses one XPRESS LZ77 block into a destination whose length must equal the decoded size.
    /// <para>把一个 XPRESS LZ77 块解压到长度必须等于解码大小的目标区间。</para>
    /// </summary>
    /// <param name="compressed">Raw XPRESS block bytes. <para>原始 XPRESS 块字节。</para></param>
    /// <param name="destination">Destination span sized to the expected decoded length.
    /// <para>按预期解码长度分配的目标区间。</para></param>
    /// <returns>The number of decoded bytes written into <paramref name="destination"/>.
    /// <para>写入 <paramref name="destination"/> 的解码字节数。</para></returns>
    /// <exception cref="InvalidDataException">The block is malformed or produces a different length than
    /// <paramref name="destination"/>. <para>块非法或产出长度与 <paramref name="destination"/> 不符。</para></exception>
    public static int Decompress(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!XpressLz77.TryDecompress(compressed, destination, out var written) || written != destination.Length)
        {
            throw new InvalidDataException("The XPRESS block is malformed or has an unexpected output size.");
        }

        return written;
    }

    /// <summary>
    /// Decompresses one XPRESS Huffman block into a destination whose length must equal the decoded size.
    /// <para>把一个 XPRESS Huffman 块解压到长度必须等于解码大小的目标区间。</para>
    /// </summary>
    /// <param name="compressed">Raw XPRESS Huffman block bytes. <para>原始 XPRESS Huffman 块字节。</para></param>
    /// <param name="destination">Destination span sized to the expected decoded length.
    /// <para>按预期解码长度分配的目标区间。</para></param>
    /// <returns>The number of decoded bytes written into <paramref name="destination"/>.
    /// <para>写入 <paramref name="destination"/> 的解码字节数。</para></returns>
    /// <exception cref="InvalidDataException">The block is malformed or produces a different length than
    /// <paramref name="destination"/>. <para>块非法或产出长度与 <paramref name="destination"/> 不符。</para></exception>
    public static int DecompressHuffman(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!XpressHuffman.TryDecompress(compressed, destination, out _, out var written) || written != destination.Length)
        {
            throw new InvalidDataException("The XPRESS block is malformed or has an unexpected output size.");
        }

        return written;
    }

    /// <summary>
    /// Attempts to decompress one XPRESS LZ77 block without enforcing an exact output length.
    /// <para>尝试解压一个 XPRESS LZ77 块，不强制精确输出长度。</para>
    /// </summary>
    /// <param name="compressed">Raw XPRESS block bytes. <para>原始 XPRESS 块字节。</para></param>
    /// <param name="destination">Destination span bounded by the caller's expected maximum.
    /// <para>由调用方预期上限限定大小的目标区间。</para></param>
    /// <param name="written">Number of decoded bytes actually produced. <para>实际产出的解码字节数。</para></param>
    /// <returns><see langword="true"/> when the block was decoded; otherwise <see langword="false"/>.
    /// <para>块解码成功时为 <see langword="true"/>；否则为 <see langword="false"/>。</para></returns>
    public static bool TryDecompressBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written) =>
        XpressLz77.TryDecompress(compressed, destination, out written);

    /// <summary>
    /// Attempts to decompress one Windows-mode XPRESS Huffman block without enforcing an exact output length.
    /// <para>尝试解压一个 Windows 模式的 XPRESS Huffman 块，不强制精确输出长度。</para>
    /// </summary>
    /// <param name="compressed">Raw XPRESS Huffman block bytes. <para>原始 XPRESS Huffman 块字节。</para></param>
    /// <param name="destination">Destination span bounded by the caller's expected maximum.
    /// <para>由调用方预期上限限定大小的目标区间。</para></param>
    /// <param name="written">Number of decoded bytes actually produced. <para>实际产出的解码字节数。</para></param>
    /// <returns><see langword="true"/> when the block was decoded and consumed no bytes beyond the input; otherwise
    /// <see langword="false"/>. <para>块解码成功且未消费超出输入范围的字节时为 <see langword="true"/>；否则为
    /// <see langword="false"/>。</para></returns>
    public static bool TryDecompressHuffmanBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written)
    {
        if (!XpressHuffman.TryDecompress(compressed, destination, XpressHuffmanMode.Windows, out var consumed, out written))
        {
            return false;
        }

        return consumed <= compressed.Length && written > 0 && written <= destination.Length;
    }
}