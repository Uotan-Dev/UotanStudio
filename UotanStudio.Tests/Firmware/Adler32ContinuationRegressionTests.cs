using UotanStudio.Hash.Adler32;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins Adler-32 continuation when the packed seed has a zero low lane, a legal state that the one-shot known vectors
/// never produce on their own.
/// <para>钉住打包 seed 低半部为零时的 Adler-32 续算；该状态合法，但一次性计算的已知答案向量不会覆盖它。</para>
/// </summary>
public sealed class Adler32ContinuationRegressionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    [InlineData(257)]
    [InlineData(5552)]
    [InlineData(70000)]
    public void Compute_ZeroLaneAInSeed_MatchesOneShotOnConcatenatedBytes(int suffixLength)
    {
        var prefix = BuildZeroLaneASegment();
        var seed = Adler32.Compute(prefix);
        Assert.Equal(0u, seed & 0xFFFF);

        var suffix = BuildDeterministic(suffixLength);
        var combined = new byte[prefix.Length + suffix.Length];
        prefix.CopyTo(combined, 0);
        suffix.CopyTo(combined, prefix.Length);

        Assert.Equal(Adler32.Compute(combined), Adler32.Compute(suffix, seed));
    }

    [Fact]
    public void Compute_ZeroLaneAInBothSegments_MatchesOneShotOnConcatenatedBytes()
    {
        var segment = BuildZeroLaneASegment();
        var seed = Adler32.Compute(segment);
        Assert.Equal(0u, seed & 0xFFFF);
        Assert.Equal(0u, Adler32.Compute(segment) & 0xFFFF);

        var combined = new byte[segment.Length * 2];
        segment.CopyTo(combined, 0);
        segment.CopyTo(combined, segment.Length);

        Assert.Equal(Adler32.Compute(combined), Adler32.Compute(segment, seed));
    }

    private static byte[] BuildZeroLaneASegment()
    {
        var data = new byte[257];
        data.AsSpan(0, 256).Fill(0xFF);
        data[256] = 0xF0;
        return data;
    }

    private static byte[] BuildDeterministic(int length)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 131 + (index >> 5) * 17 + 29) & 0xFF);
        }

        return data;
    }
}