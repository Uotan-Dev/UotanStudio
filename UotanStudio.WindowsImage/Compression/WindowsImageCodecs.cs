using DiscUtils.Compression;

namespace UotanStudio.WindowsImage.Compression;

/// <summary>Identifies managed Windows image block codecs. <para>标识托管 Windows 映像块编解码器。</para></summary>
public enum WindowsImageCodec
{
    /// <summary>XPRESS LZ77. <para>XPRESS LZ77。</para></summary>
    Xpress,
    /// <summary>XPRESS Huffman. <para>XPRESS Huffman。</para></summary>
    XpressHuffman,
    /// <summary>LZX. <para>LZX。</para></summary>
    Lzx,
    /// <summary>LZMS, implemented in a later pure-managed codec module. <para>LZMS，由后续纯托管编解码模块实现。</para></summary>
    Lzms,
}

/// <summary>Provides bounded decompression for codecs used by Windows images. <para>为 Windows 映像使用的编解码器提供有界解压。</para></summary>
public static class WindowsImageCodecs
{
    /// <summary>Decompresses one XPRESS block into an exact-size destination. <para>将一个 XPRESS 块解压到精确大小的目标。</para></summary>
    public static int DecompressXpress(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!XpressLz77.TryDecompress(compressed, destination, out var written) || written != destination.Length) { throw new InvalidDataException("The XPRESS block is malformed or has an unexpected output size."); }
        return written;
    }

    /// <summary>Decompresses one XPRESS Huffman block into an exact-size destination. <para>将一个 XPRESS Huffman 块解压到精确大小的目标。</para></summary>
    public static int DecompressXpressHuffman(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!XpressHuffman.TryDecompress(compressed, destination, out _, out var written) || written != destination.Length) { throw new InvalidDataException("The XPRESS Huffman block is malformed or has an unexpected output size."); }
        return written;
    }

    /// <summary>Decompresses one LZX stream using the managed DiscUtils implementation. <para>使用托管 DiscUtils 实现解压一个 LZX 流。</para></summary>
    /// <param name="compressed">The compressed block stream. <para>压缩块流。</para></param>
    /// <param name="uncompressedLength">The exact expected output length. <para>预期的精确输出长度。</para></param>
    /// <returns>The decompressed bytes. <para>解压后的字节。</para></returns>
    public static byte[] DecompressLzx(Stream compressed, int uncompressedLength)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        ArgumentOutOfRangeException.ThrowIfNegative(uncompressedLength);
        using var decoder = new LzxStream(compressed, 15, uncompressedLength);
        var output = GC.AllocateUninitializedArray<byte>(uncompressedLength);
        decoder.ReadExactly(output);
        return output;
    }

    /// <summary>Reports whether the requested codec has a managed implementation. <para>报告请求的编解码器是否有托管实现。</para></summary>
    public static bool IsManaged(WindowsImageCodec codec) => codec is WindowsImageCodec.Xpress or WindowsImageCodec.XpressHuffman or WindowsImageCodec.Lzx or WindowsImageCodec.Lzms;

    internal static bool TryDecompressXpressBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written) =>
        XpressLz77.TryDecompress(compressed, destination, out written);

    internal static bool TryDecompressXpressHuffmanBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written)
    {
        if (!XpressHuffman.TryDecompress(compressed, destination, XpressHuffmanMode.Windows, out var consumed, out written))
        {
            return false;
        }
        return consumed <= compressed.Length && written > 0 && written <= destination.Length;
    }

    internal static int DecompressLzxBlock(ReadOnlySpan<byte> compressed, Span<byte> destination)
    {
        if (!Lzx.TryDecompress(compressed, destination, 15, out _, out var written))
        {
            return 0;
        }
        return written;
    }
}
