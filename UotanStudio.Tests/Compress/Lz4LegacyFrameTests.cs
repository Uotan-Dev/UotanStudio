using LZ4.Managed;
using UotanStudio.Compress.Processor.Lz4;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the LZ4 legacy frame contract: the <c>0x184C2102</c> framing, 8 MiB blocks, little-endian block lengths and the
/// zero-length end marker.
/// <para>固定 LZ4 传统帧契约：<c>0x184C2102</c> 封装、8 MiB 块、小端块长度与零长度结束标记。</para>
/// </summary>
public sealed class Lz4LegacyFrameTests
{
    private const int BlockSize = LZ4LegacyFrame.BlockSize;

    [Fact]
    public void Compress_OneKilobyteOfA_MatchesOfficialLz4Vector()
    {
        var source = Enumerable.Repeat((byte)'A', 1024).ToArray();
        var expected = Convert.FromHexString("02214C180E0000001F410100FFFFFFEA504141414141");

        Assert.Equal(expected, LZ4LegacyFrame.Compress(source, 1));
        Assert.Equal(source, LZ4LegacyFrame.Decompress(expected));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(BlockSize - 1)]
    [InlineData(BlockSize)]
    [InlineData(BlockSize + 17)]
    public void RoundTrip_CoversBlockBoundary(int length)
    {
        var source = new byte[length];
        for (var i = 0; i < length; i++)
        {
            source[i] = (byte)((i * 31) ^ (i >> 4));
        }

        var frame = LZ4LegacyFrame.Compress(source, 1);

        Assert.Equal(source, LZ4LegacyFrame.Decompress(frame));
        Assert.Equal(0x02, frame[0]);
        Assert.Equal(0x21, frame[1]);
        Assert.Equal(0x4C, frame[2]);
        Assert.Equal(0x18, frame[3]);
    }

    [Fact]
    public void Decompress_ZeroLengthBlock_EndsTheFrame()
    {
        var source = Enumerable.Repeat((byte)'Z', 4096).ToArray();
        var frame = LZ4LegacyFrame.Compress(source, 1);
        var withEndMarker = new byte[frame.Length + LZ4LegacyFrame.BlockHeaderSize];
        frame.CopyTo(withEndMarker, 0);

        Assert.Equal(source, LZ4LegacyFrame.Decompress(withEndMarker));
    }

    [Fact]
    public void Compress_SingleBlock_HeaderIsTheCompressedLength()
    {
        var source = Enumerable.Repeat((byte)'Q', 10_000).ToArray();
        var frame = LZ4LegacyFrame.Compress(source, 12);
        var length = frame[4] | (frame[5] << 8) | (frame[6] << 16) | (frame[7] << 24);

        Assert.Equal(frame.Length - 8, length);
        Assert.InRange(length, 1, LZ4LegacyFrame.MaxCompressedBlockSize);
    }

    [Fact]
    public void Compress_LevelTwo_UsesTheHighCompressionSearcher()
    {
        var source = Enumerable.Repeat((byte)'H', 64 * 1024).ToArray();
        var frame = LZ4LegacyFrame.Compress(source, 2);
        var length = frame[4] | (frame[5] << 8) | (frame[6] << 16) | (frame[7] << 24);
        var block = new byte[LZ4LegacyFrame.MaxCompressedBlockSize];
        var expectedLength = LZ4Codec.CompressHC(source, block, 2);

        Assert.Equal(expectedLength, length);
        Assert.True(block.AsSpan(0, expectedLength).SequenceEqual(frame.AsSpan(8, length)));
    }

    [Fact]
    public void Compress_Stream_MatchesArray()
    {
        var source = new byte[BlockSize + 17];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = (byte)((i * 17) ^ (i >> 3));
        }

        using var output = new MemoryStream();
        using (var input = new MemoryStream(source, writable: false))
        {
            LZ4LegacyFrame.Compress(input, output, 1);
        }

        Assert.Equal(LZ4LegacyFrame.Compress(source, 1), output.ToArray());
    }
}