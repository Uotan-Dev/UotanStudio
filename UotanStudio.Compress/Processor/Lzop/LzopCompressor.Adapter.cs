using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Processor.Lzop;

public sealed partial class LzopCompressor
{
    byte[] IByteArrayCompressor.Compress(byte[] data, CompressionOptions? options) => Compress(data);
    byte[] IByteArrayDecompressor.Decompress(byte[] data) => Decompress(data);
    void IStreamCompressor.Compress(Stream input, Stream output, CompressionOptions? options) => Compress(input, output, options?.MaxDegreeOfParallelism);
    void IStreamDecompressor.Decompress(Stream input, Stream output) => Decompress(input, output, long.MaxValue);
}