using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins that the driver arbiter's serial-capable protocol set comes from the protocols' own bring-up policies,
/// never from a vendor table inside the arbiter.
/// <para>钉住驱动仲裁器的串口能力协议集合来自各协议自身的拉起策略，而不是仲裁器内部的厂商表。</para>
/// </summary>
public sealed class DeviceBringUpPolicyRegistryTests
{
    private const string UnresolvableDevicePath =
        @"\\?\acpi#pnp0c0f#2#00000002#{22222222-3333-4444-5555-666666666666}";

    [Fact]
    public void Default_RegistersExactlyTheProtocolsThatOwnABringUpPolicy()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;

        Assert.Equal(["edl", "mtk", "sunxi", "unisoc"],
            registry.All.Select(policy => policy.ProtocolToken).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Default_SunxiIsRegisteredForItsVendorFallbackAndNotForSerialTransport()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;
        var sunxi = registry.Find("sunxi");

        Assert.NotNull(sunxi);
        Assert.False(sunxi.SupportsSerialTransport);
        Assert.False(registry.SupportsSerialTransport("sunxi"));
        Assert.Equal(
            ["edl", "mtk", "unisoc"],
            registry.All.Where(policy => policy.SupportsSerialTransport)
                .Select(policy => policy.ProtocolToken).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("adb")]
    [InlineData("fastboot")]
    [InlineData("rkdl")]
    [InlineData("sunxi")]
    [InlineData("tegra")]
    [InlineData("hdc")]
    [InlineData("diag")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("does-not-exist")]
    public void SupportsSerialTransport_ProtocolWithoutAPolicy_AnswersFalse(string? token)
    {
        Assert.False(DeviceBringUpPolicyRegistry.Default.SupportsSerialTransport(token));
    }

    [Theory]
    [InlineData("MTK")]
    [InlineData(" mtk ")]
    [InlineData("Unisoc")]
    [InlineData("EDL")]
    public void SupportsSerialTransport_TokenCasingAndPadding_StillResolves(string token)
    {
        Assert.True(DeviceBringUpPolicyRegistry.Default.SupportsSerialTransport(token));
    }

    [Fact]
    public void Find_UnknownToken_ReturnsNull()
    {
        Assert.Null(DeviceBringUpPolicyRegistry.Default.Find("adb"));
    }

    [Fact]
    public void Constructor_DuplicateToken_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DeviceBringUpPolicyRegistry(
        [
            new StubPolicy("mtk", supportsSerialTransport: true),
            new StubPolicy("mtk", supportsSerialTransport: false),
        ]));
    }

    [Fact]
    public void Constructor_BlankToken_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DeviceBringUpPolicyRegistry([new StubPolicy("   ", true)]));
    }

    [Fact]
    public void Arbitrate_SinglePipeProtocolDeclaredSerialCapableByItsPolicy_ProbesInsteadOfReturningUsb()
    {
        var arbiter = new DownloadDriverArbiter(new StubRegistry(new StubPolicy("adb", supportsSerialTransport: true)));

        var evidence = arbiter.Arbitrate("adb", CreateEndpoint(), CancellationToken.None);

        Assert.Equal(DownloadDriverRoute.FailClosed, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
        Assert.NotNull(evidence.FailureReason);
    }

    [Fact]
    public void Arbitrate_SerialCapableProtocolWhosePolicyDeniesSerial_ReturnsNativeUsbWithoutProbing()
    {
        var arbiter = new DownloadDriverArbiter(new StubRegistry(new StubPolicy("mtk", supportsSerialTransport: false)));

        var evidence = arbiter.Arbitrate("mtk", CreateEndpoint(), CancellationToken.None);

        Assert.Equal(DownloadDriverRoute.Usb, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
        Assert.Null(evidence.InstanceIdentity);
        Assert.Empty(evidence.CandidatePorts);
    }

    [Fact]
    public void Arbitrate_EmptyRegistry_TreatsEveryProtocolAsUsbOnly()
    {
        var arbiter = new DownloadDriverArbiter(new StubRegistry());

        var evidence = arbiter.Arbitrate("unisoc", CreateEndpoint(), CancellationToken.None);

        Assert.Equal(DownloadDriverRoute.Usb, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
    }

    private static UsbEndpointDetails CreateEndpoint()
        => new(UsbApiKind.Native, UnresolvableDevicePath, 0x0E8D, 0x2000, null, null, null);

    private sealed class StubPolicy(string token, bool supportsSerialTransport) : IDeviceBringUpPolicy
    {
        public string ProtocolToken => token;

        public bool SupportsSerialTransport => supportsSerialTransport;

        public DeviceSessionKind SessionKind => DeviceSessionKind.Mtk;
    }

    private sealed class StubRegistry(params IDeviceBringUpPolicy[] policies) : IDeviceBringUpPolicyRegistry
    {
        public IReadOnlyList<IDeviceBringUpPolicy> All => policies;

        public IDeviceBringUpPolicy? Find(string? protocolToken)
            => policies.FirstOrDefault(policy =>
                string.Equals(policy.ProtocolToken, protocolToken, StringComparison.OrdinalIgnoreCase));

        public bool SupportsSerialTransport(string? protocolToken)
            => Find(protocolToken) is { SupportsSerialTransport: true };
    }
}