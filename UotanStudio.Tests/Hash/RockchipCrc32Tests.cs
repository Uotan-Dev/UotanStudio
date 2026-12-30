using UotanStudio.Hash.RockchipCrc32;
using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Hash;

[Collection(HashSimdDispatchCollection.Name)]
public sealed class RockchipCrc32Tests
{
    private static readonly uint[] _seeds = [0u, 1u, 0x80000000u, 0xFFFFFFFFu, 0x12345678u];

    [Fact]
    public void Compute_EmptyInput_ReturnsSeedUnchanged()
    {
        foreach (var seed in _seeds)
        {
            Assert.Equal(seed, RockchipCrc32.Compute(ReadOnlySpan<byte>.Empty, seed));
        }
    }

    [Fact]
    public void Compute_KnownVectors_MatchesExpectedChecksum()
    {
        Assert.Equal(0x889A9615u, RockchipCrc32.Compute("123456789"u8));
        Assert.Equal(0x55AD85B7u, RockchipCrc32.Compute("123456789"u8, 0x12345678u));
        Assert.Equal(0x81D3EE46u, RockchipCrc32.Compute([0, 1, 2, 3, 4, 5, 6, 7]));
        Assert.Equal(0xB1F880B4u, RockchipCrc32.Compute([0xFF]));
        Assert.Equal(0u, RockchipCrc32.Compute(ReadOnlySpan<byte>.Empty));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(4096)]
    [InlineData(8192)]
    [InlineData(8193)]
    public void Compute_LengthSweep_MatchesIndependentBitwiseReference(int length)
    {
        var data = CreateData(length);

        foreach (var seed in _seeds)
        {
            Assert.Equal(ReferenceCompute(data, seed), RockchipCrc32.Compute(data, seed));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(4096)]
    [InlineData(8192)]
    [InlineData(8193)]
    public void Compute_ProcessSoftwareFallback_MatchesDefaultAndReference(int length)
    {
        var data = CreateData(length);
        var previous = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            var baseline = _seeds.Select(seed => RockchipCrc32.Compute(data, seed)).ToArray();
            SimdOps.ProcessSoftwareFallback = true;
            var fallback = _seeds.Select(seed => RockchipCrc32.Compute(data, seed)).ToArray();

            Assert.Equal(baseline, fallback);
            Assert.Equal(_seeds.Select(seed => ReferenceCompute(data, seed)).ToArray(), fallback);
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previous;
        }
    }

    [Fact]
    public void Compute_ChunkedContinuation_MatchesSinglePassReference()
    {
        const int dataLength = 13074;
        int[] chunkSizes = [0, 1, 7, 8, 255, 256, 257, 4096, 8193, 1];
        var data = CreateData(dataLength);

        foreach (var seed in _seeds)
        {
            var expected = ReferenceCompute(data, seed);
            var rolling = seed;
            var offset = 0;
            foreach (var size in chunkSizes)
            {
                rolling = RockchipCrc32.Compute(data.AsSpan(offset, size), rolling);
                offset += size;
            }

            Assert.Equal(dataLength, offset);
            Assert.Equal(expected, rolling);
            Assert.Equal(expected, RockchipCrc32.Compute(data, seed));
        }
    }

    private static byte[] CreateData(int length)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 73) + 19);
        }

        return data;
    }

    private static uint ReferenceCompute(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        foreach (var value in data)
        {
            crc ^= (uint)value << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000u) != 0 ? (crc << 1) ^ 0x04C10DB7u : crc << 1;
            }
        }

        return crc;
    }
}