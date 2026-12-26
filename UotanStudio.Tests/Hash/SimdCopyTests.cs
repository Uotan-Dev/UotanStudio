using UotanStudio.Compress.Processor.Lz4;
using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Hash;

public sealed class SimdCopyTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(1031)]
    public void CopyNonOverlapping_BoundaryLength_CopiesEveryByte(int length)
    {
        var source = Enumerable.Range(0, length).Select(index => (byte)(index * 37 + 11)).ToArray();
        var destination = Enumerable.Repeat((byte)0xA5, length).ToArray();

        SimdOps.CopyNonOverlapping(destination, source);

        Assert.Equal(source, destination);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    [InlineData(32)]
    [InlineData(129)]
    public void CopyNonOverlapping_SoftwareFallback_MatchesHardwareResult(int length)
    {
        var source = Enumerable.Range(0, length).Select(index => (byte)(index * 19 + 7)).ToArray();
        var hardware = new byte[length];
        var software = new byte[length];

        SimdOps.ProcessSoftwareFallback = false;
        SimdOps.CopyNonOverlapping(hardware, source);
        SimdOps.ProcessSoftwareFallback = true;
        try
        {
            SimdOps.CopyNonOverlapping(software, source);
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = false;
        }

        Assert.Equal(hardware, software);
        Assert.Equal(source, software);
    }

    [Fact]
    public async Task Lz4BlockStreamingDecoder_OverlappingMatch_ReconstructsRepeatedHistory()
    {
        var block = new byte[] { 0x48, (byte)'a', (byte)'b', (byte)'c', (byte)'d', 0x04, 0x00 };
        using var input = new MemoryStream(block);
        using var output = new MemoryStream();

        await Lz4BlockStreamingDecoder.DecodeAsync(input, block.Length, output, 16, CancellationToken.None);

        Assert.Equal(Enumerable.Repeat(new byte[] { (byte)'a', (byte)'b', (byte)'c', (byte)'d' }, 4).SelectMany(static value => value), output.ToArray());
    }
}