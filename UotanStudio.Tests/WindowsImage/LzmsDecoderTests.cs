using UotanStudio.Compress.Processor.Lzms;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class LzmsDecoderTests
{
    [Fact]
    public void Decompress_OverlappingLzMatch_ExpandsPattern()
    {
        var compressed = Convert.FromHexString("4F85D0FF000000886261");
        var expected = Enumerable.Range(0, 17).Select(index => (byte)(index % 2 == 0 ? 'a' : 'b')).ToArray();

        var actual = new LzmsDecoder().Decompress(compressed, expected.Length);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Decompress_StoredBlock_CopiesInput()
    {
        byte[] compressed = [0x00, 0xA1, 0xFF, 0x42];

        var actual = new LzmsDecoder().Decompress(compressed, compressed.Length);

        Assert.Equal(compressed, actual);
    }

    [Fact]
    public void BufferCodec_StoredRoundTrip_PreservesInput()
    {
        var input = Enumerable.Range(0, 100_000).Select(index => (byte)(index * 17)).ToArray();

        var compressed = LzmsBufferCodec.CompressStored(input);
        var actual = LzmsBufferCodec.Decompress(compressed);

        Assert.Equal(input, actual);
    }

    [Fact]
    public void Decompress_TruncatedCompressedBlock_ThrowsInvalidDataException()
    {
        var decoder = new LzmsDecoder();

        Assert.Throws<InvalidDataException>(() => decoder.Decompress([0x01, 0x02, 0x03], 8));
    }
}