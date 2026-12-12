using System.Collections.Frozen;
using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Brotli;
using UotanStudio.Compress.Processor.Bzip2;
using UotanStudio.Compress.Processor.Deflate;
using UotanStudio.Compress.Processor.Gzip;
using UotanStudio.Compress.Processor.Lz4;
using UotanStudio.Compress.Processor.Lzma;
using UotanStudio.Compress.Processor.Lzop;
using UotanStudio.Compress.Processor.Xz;
using UotanStudio.Compress.Processor.Zlib;
using UotanStudio.Compress.Processor.Zopfli;
using UotanStudio.Compress.Processor.Zstd;

namespace UotanStudio.Compress.Processor;

/// <summary>
/// Internal registry mapping each <see cref="CompressionFormat"/> to its compression method instance.
/// <para>内部注册表，把每个 <see cref="CompressionFormat"/> 映射到对应的压缩方法实例。</para>
/// </summary>
internal static class Registry
{
    private static readonly FrozenDictionary<CompressionFormat, ICompressionMethod> Methods =
        new Dictionary<CompressionFormat, ICompressionMethod>
        {
            [CompressionFormat.Gzip] = GzipCompressor.Instance,
            [CompressionFormat.Zlib] = ZlibCompressor.Instance,
            [CompressionFormat.Deflate] = DeflateCompressor.Instance,
            [CompressionFormat.Brotli] = BrotliCompressor.Instance,
            [CompressionFormat.Lz4] = Lz4Compressor.Instance,
            [CompressionFormat.Lz4Legacy] = Lz4Compressor.Instance,
            [CompressionFormat.Lzma] = LzmaCompressor.Instance,
            [CompressionFormat.Xz] = XzCompressor.Instance,
            [CompressionFormat.Bzip2] = Bzip2Compressor.Instance,
            [CompressionFormat.Zstd] = ZstdCompressor.Instance,
            [CompressionFormat.Lzop] = LzopCompressor.Instance,
            [CompressionFormat.Zopfli] = ZopfliCompressor.Instance,
        }.ToFrozenDictionary();

    internal static ICompressionMethod? Get(CompressionFormat format)
        => Methods.GetValueOrDefault(format);
}