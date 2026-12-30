using UotanStudio.Hash.Crc16X25;
using Xunit;

namespace UotanStudio.Tests.Hash;

public sealed class Crc16X25Tests
{
    [Theory]
    [InlineData("", 0x0000)]
    [InlineData("313233343536373839", 0x906E)]
    [InlineData("02", 0xD36A)]
    [InlineData("0A", 0x5F22)]
    [InlineData("32", 0xE2E9)]
    [InlineData("26000025A70006000000000000000000000100", 0x998B)]
    public void Compute_KnownVectors_MatchesExpectedChecksum(string hex, int expected)
    {
        var data = Convert.FromHexString(hex);

        Assert.Equal((ushort)expected, Crc16X25.Compute(data));
    }

    [Fact]
    public void Compute_AllByteValuesAndEscapedSequences_MatchesIndependentBitwiseReference()
    {
        var data = Enumerable.Range(0, 256).Select(index => (byte)index)
            .Concat(new byte[] { 0x7E, 0x7E, 0x7D, 0x7D, 0x7E, 0x7D, 0x7D, 0x7E })
            .ToArray();

        Assert.Equal(ReferenceCompute(data), Crc16X25.Compute(data));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(64)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    public void Compute_LengthSweep_MatchesIndependentBitwiseReference(int length)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 73) + 19);
        }

        Assert.Equal(ReferenceCompute(data), Crc16X25.Compute(data));
    }

    private static ushort ReferenceCompute(ReadOnlySpan<byte> data)
    {
        var crc = (ushort)0xFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x0001) != 0 ? (ushort)((crc >> 1) ^ 0x8408) : (ushort)(crc >> 1);
            }
        }

        return (ushort)~crc;
    }
}