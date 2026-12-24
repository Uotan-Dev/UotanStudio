using UotanStudio.Comm.Contracts;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class ProtocolIdTests
{
    [Fact]
    public void Parse_KnownToken_NormalizesToCanonicalValue()
    {
        var protocol = ProtocolId.Parse("  FASTBOOT ");

        Assert.Equal(ProtocolId.Fastboot, protocol);
        Assert.Equal("fastboot", protocol.Value);
        Assert.Equal("fastboot", protocol.ToString());
    }

    [Fact]
    public void TryParse_UnknownToken_FailsClosed()
    {
        Assert.False(ProtocolId.TryParse("vendor-private", out var protocol));
        Assert.Equal(default, protocol);
    }

    [Theory]
    [InlineData(DeviceSessionKind.Adb, "adb")]
    [InlineData(DeviceSessionKind.Bootrom, "rkdl")]
    [InlineData(DeviceSessionKind.Diagnostic, "diag")]
    [InlineData(DeviceSessionKind.Tegra, "tegra")]
    [InlineData(DeviceSessionKind.WindowsPhone, "windowsphone")]
    public void FromSessionKind_UsesCanonicalWireIdentity(DeviceSessionKind kind, string expected)
    {
        Assert.Equal(expected, ProtocolId.FromSessionKind(kind).Value);
    }

    [Fact]
    public void WindowsPhone_IsAKnownProtocolIdentity()
    {
        Assert.Equal("windowsphone", ProtocolId.WindowsPhone.Value);
        Assert.True(ProtocolId.TryParse("WindowsPhone", out var parsed));
        Assert.Equal(ProtocolId.WindowsPhone, parsed);
    }
}