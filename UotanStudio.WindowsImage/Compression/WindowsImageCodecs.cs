using UotanStudio.Compress.Processor.Lzx;
using UotanStudio.Compress.Processor.Xpress;

namespace UotanStudio.WindowsImage.Compression;

/// <summary>Identifies managed Windows image block codecs. <para>标识托管 Windows 映像块编解码器。</para></summary>
public enum WindowsImageCodec
{
    /// <summary>XPRESS LZ77 compression. <para>XPRESS LZ77 压缩。</para></summary>
    Xpress,
    /// <summary>XPRESS Huffman compression. <para>XPRESS Huffman 压缩。</para></summary>
    XpressHuffman,
    /// <summary>LZX compression. <para>LZX 压缩。</para></summary>
    Lzx,
    /// <summary>LZMS, handled by the managed codec module. <para>LZMS，由托管编解码模块处理。</para></summary>
    Lzms,
}

/// <summary>Provides bounded decompression for codecs used by Windows images. <para>为 Windows 映像使用的编解码器提供有界解压。</para></summary>
public static class WindowsImageCodecs
{
    /// <summary>Decompresses one XPRESS block into an exact-size destination. <para>将一个 XPRESS 块解压到精确大小的目标。</para></summary>
    public static int DecompressXpress(ReadOnlySpan<byte> compressed, Span<byte> destination) => XpressCodec.Decompress(compressed, destination);

    /// <summary>Decompresses one XPRESS Huffman block into an exact-size destination. <para>将一个 XPRESS Huffman 块解压到精确大小的目标。</para></summary>
    public static int DecompressXpressHuffman(ReadOnlySpan<byte> compressed, Span<byte> destination) => XpressCodec.DecompressHuffman(compressed, destination);

    /// <summary>Decompresses one LZX stream using the managed 托管文件系统实现 implementation. <para>使用托管托管文件系统实现实现解压一个 LZX 流。</para></summary>
    /// <param name="compressed">The compressed block stream. <para>压缩块流。</para></param>
    /// <param name="uncompressedLength">The exact expected output length. <para>预期的精确输出长度。</para></param>
    /// <returns>The decompressed bytes. <para>解压后的字节。</para></returns>
    public static byte[] DecompressLzx(Stream compressed, int uncompressedLength) => LzxCodec.Decompress(compressed, uncompressedLength);

    /// <summary>Reports whether the requested codec has a managed implementation. <para>报告请求的编解码器是否有托管实现。</para></summary>
    public static bool IsManaged(WindowsImageCodec codec) => codec is WindowsImageCodec.Xpress or WindowsImageCodec.XpressHuffman or WindowsImageCodec.Lzx or WindowsImageCodec.Lzms;

    internal static bool TryDecompressXpressBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written) =>
        XpressCodec.TryDecompressBlock(compressed, destination, out written);

    internal static bool TryDecompressXpressHuffmanBlock(ReadOnlySpan<byte> compressed, Span<byte> destination, out int written) =>
        XpressCodec.TryDecompressHuffmanBlock(compressed, destination, out written);

    internal static int DecompressLzxBlock(ReadOnlySpan<byte> compressed, Span<byte> destination) =>
        LzxCodec.DecompressBlock(compressed, destination);
}