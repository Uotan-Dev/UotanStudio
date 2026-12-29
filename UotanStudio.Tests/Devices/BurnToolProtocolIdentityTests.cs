using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class BurnToolProtocolIdentityTests
{
    [Theory]
    [InlineData(0xFE, 0x01, 0x01, "dfu")]
    [InlineData(0xFE, 0x01, 0x02, "dfu")]
    public void ClassifyInterface_DfuClassTriple_AnswersDfu(byte interfaceClass, byte interfaceSubClass,
        byte interfaceProtocol, string expected)
    {
        Assert.Equal(expected, UsbProtocolClassifier.ClassifyInterface(interfaceClass, interfaceSubClass,
            interfaceProtocol));
    }

    [Theory]
    [InlineData("dfu", true)]
    [InlineData("hisi-seboot", true)]
    [InlineData("DFU", true)]
    [InlineData("unknown", false)]
    public void TryParse_BurnToolTokens_ValidatesCanonicalNames(string value, bool expected)
    {
        Assert.Equal(expected, ProtocolId.TryParse(value, out _));
    }

    [Fact]
    public void FromSessionKind_BurnToolKinds_MapToCanonicalTokens()
    {
        Assert.Equal("hisi-seboot", ProtocolId.FromSessionKind(DeviceSessionKind.HisiSeboot).Value);
        Assert.Equal("dfu", ProtocolId.FromSessionKind(DeviceSessionKind.Dfu).Value);
    }
}