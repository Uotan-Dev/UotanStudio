using UotanStudio.Hash.CpbCrc16;
using UotanStudio.Hash.Crc16Arc;
using UotanStudio.Hash.Crc16CcittReversed;
using UotanStudio.Hash.RockchipCrc32;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins the interleaved four-lane CRC paths to their slice-by-8 scalar references across the parallel threshold,
/// random lengths, seeds and chunked continuation.
/// <para>在并行阈值、随机长度、种子与分块续算上，把四路交错的 CRC 路径钉到 slice-by-8 标量参考。</para>
/// </summary>
public sealed class CrcParallelEquivalenceTests
{
    private static readonly int[] Lengths =
    [
        0, 1, 7, 8, 15, 16, 31, 32, 33, 255, 256, 4095, 4096, 8191, 8192, 8193, 16383, 16384,
        65535, 65536, 131071, 131072, 300000,
    ];

    private static readonly uint[] Seeds32 = [0u, 1u, 0x1234_5678u, 0xFFFF_FFFFu];
    private static readonly ushort[] Seeds16 = [0, 1, 0x1234, 0xFFFF];

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void CpbCrc16_ParallelMatchesScalar(int length)
    {
        var data = Pattern(length, 17, 29);
        foreach (var seed in Seeds32)
        {
            Assert.Equal(CpbCrc16.ComputeScalar(data, seed), CpbCrc16.Compute(data, seed));
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void RockchipCrc32_ParallelMatchesScalar(int length)
    {
        var data = Pattern(length, 31, 7);
        foreach (var seed in Seeds32)
        {
            Assert.Equal(RockchipCrc32.ComputeScalar(data, seed), RockchipCrc32.Compute(data, seed));
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void Crc16Arc_ParallelMatchesScalar(int length)
    {
        var data = Pattern(length, 37, 11);
        foreach (var seed in Seeds16)
        {
            Assert.Equal(Crc16Arc.ComputeScalar(data, seed), Crc16Arc.Compute(data, seed));
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void Crc16CcittReversed_ParallelMatchesScalar(int length)
    {
        var data = Pattern(length, 41, 3);
        Assert.Equal(Crc16CcittReversed.ComputeScalar(data), Crc16CcittReversed.Compute(data));
    }

    [Theory]
    [InlineData(8192, 1000)]
    [InlineData(65536, 4096)]
    [InlineData(300000, 65536)]
    public void ChunkedContinuation_AcrossParallelPath_MatchesOneShot(int length, int chunkSize)
    {
        var data = Pattern(length, 43, 19);
        var cpbOneShot = CpbCrc16.Compute(data, 0);
        var cpbChunked = 0u;
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            cpbChunked = CpbCrc16.Compute(data.AsSpan(offset, Math.Min(chunkSize, data.Length - offset)), cpbChunked);
        }

        Assert.Equal(cpbOneShot, cpbChunked);

        var rockchipOneShot = RockchipCrc32.Compute(data);
        var rockchipChunked = 0u;
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            rockchipChunked = RockchipCrc32.Compute(data.AsSpan(offset, Math.Min(chunkSize, data.Length - offset)), rockchipChunked);
        }

        Assert.Equal(rockchipOneShot, rockchipChunked);

        var arcOneShot = Crc16Arc.Compute(data, 0);
        var arcChunked = (ushort)0;
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            arcChunked = Crc16Arc.Compute(data.AsSpan(offset, Math.Min(chunkSize, data.Length - offset)), arcChunked);
        }

        Assert.Equal(arcOneShot, arcChunked);

        var ccittOneShot = Crc16CcittReversed.Compute(data);
        var ccittState = (ushort)0xFFFF;
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            ccittState = Crc16CcittReversed.Append(
                ccittState, data.AsSpan(offset, Math.Min(chunkSize, data.Length - offset)));
        }

        Assert.Equal(ccittOneShot, (ushort)(ccittState ^ 0xFFFF));
    }

    public static TheoryData<int> LengthCases()
    {
        var cases = new TheoryData<int>();
        foreach (var length in Lengths)
        {
            cases.Add(length);
        }

        return cases;
    }

    private static byte[] Pattern(int length, int multiplier, int seed)
    {
        var data = new byte[length];
        for (var index = 0; index < length; index++)
        {
            data[index] = (byte)((index * multiplier + seed + (index >> 5)) & 0xFF);
        }

        return data;
    }
}