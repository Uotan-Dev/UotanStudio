using UotanStudio.Comm.Protocols.Mtk.Profile;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkBromDaHardwareMapTests
{
    [Theory]
    [InlineData(0x0766, 0x6765)]
    [InlineData(0x0717, 0x6761)]
    [InlineData(0x0507, 0x6758)]
    [InlineData(0x8172, 0x8173)]
    [InlineData(0x6582, 0x6582)]
    [InlineData(0x0000, 0x0000)]
    public void ResolveDaHardwareCode_KnownAndUnlistedCodes_ReturnsMappedOrIdentity(ushort bromCode, ushort expected)
    {
        var actual = MtkBromDaHardwareMap.ResolveDaHardwareCode(bromCode);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0x0279)]
    [InlineData(0x0766)]
    [InlineData(0x1066)]
    [InlineData(0x8176)]
    public void ResolveDaHardwareCode_MappedCodes_NeverResolveToZero(ushort bromCode)
    {
        var actual = MtkBromDaHardwareMap.ResolveDaHardwareCode(bromCode);

        Assert.NotEqual((ushort)0, actual);
    }
}