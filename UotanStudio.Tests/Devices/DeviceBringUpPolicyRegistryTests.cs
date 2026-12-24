using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Protocols.WindowsPhone;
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

        Assert.Equal(["amlogic", "edl", "mtk", "sunxi", "unisoc", "windowsphone"],
            registry.All.Select(policy => policy.ProtocolToken).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Default_PoliciesComeFromTheSingleSessionFactorySet()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;
        var factoryPolicies = DefaultDeviceSessionFactories.All
            .Select(factory => factory switch
            {
                UotanStudio.Comm.Devices.Services.Sessions.EdlDeviceSessionFactory edl => edl.BringUpPolicy,
                UotanStudio.Comm.Devices.Services.Sessions.MtkDeviceSessionFactory mtk => mtk.BringUpPolicy,
                UotanStudio.Comm.Devices.Services.Sessions.SunxiDeviceSessionFactory sunxi => sunxi.BringUpPolicy,
                UotanStudio.Comm.Devices.Services.Sessions.UnisocDeviceSessionFactory unisoc => unisoc.BringUpPolicy,
                UotanStudio.Comm.Devices.Services.Sessions.AmlogicDeviceSessionFactory amlogic => amlogic.BringUpPolicy,
                WindowsPhoneDeviceSessionFactory windowsPhone => windowsPhone.BringUpPolicy,
                _ => null,
            })
            .Where(policy => policy is not null)
            .ToArray();

        Assert.Equal(factoryPolicies.Length, registry.All.Count);
        foreach (var policy in factoryPolicies)
        {
            Assert.Same(policy, registry.Find(policy!.ProtocolToken));
        }
    }

    [Fact]
    public void Default_EachRegisteredPolicySessionKindHasAMatchingDefaultFactory()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;

        foreach (var policy in registry.All)
        {
            Assert.Contains(DefaultDeviceSessionFactories.All,
                factory => factory.Kind == policy.SessionKind);
        }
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

    [Fact]
    public void Default_AmlogicIsRegisteredForItsVendorRequestPipeOnly()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;
        var amlogic = registry.Find(ProtocolId.Amlogic);

        Assert.NotNull(amlogic);
        Assert.False(amlogic.SupportsSerialTransport);
        Assert.False(registry.SupportsSerialTransport(ProtocolId.Amlogic));
        Assert.Equal(DeviceSessionKind.Amlogic, amlogic.SessionKind);
    }

    [Fact]
    public void Default_WindowsPhoneIsRegisteredForItsNewCombiUsbInterfaceOnly()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;
        var windowsPhone = registry.Find(ProtocolId.WindowsPhone);

        Assert.NotNull(windowsPhone);
        Assert.False(windowsPhone.SupportsSerialTransport);
        Assert.False(registry.SupportsSerialTransport(ProtocolId.WindowsPhone));
        Assert.Equal(DeviceSessionKind.WindowsPhone, windowsPhone.SessionKind);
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

    [Theory]
    [InlineData("mtk")]
    [InlineData("edl")]
    [InlineData("unisoc")]
    public void Find_ProtocolIdProjection_MatchesStringLookup(string token)
    {
        var expected = DeviceBringUpPolicyRegistry.Default.Find(token);
        var protocol = ProtocolId.Parse(token);

        var actual = DeviceBringUpPolicyRegistry.Default.Find(protocol);

        Assert.Same(expected, actual);
        Assert.Equal(expected!.SessionKind, actual!.SessionKind);
    }

    [Theory]
    [InlineData("MTK")]
    [InlineData(" mtk ")]
    [InlineData("EDL")]
    [InlineData("unisoc")]
    public void Find_ProtocolIdCasingAndPadding_StillResolves(string token)
    {
        var protocol = ProtocolId.Parse(token);

        Assert.NotNull(DeviceBringUpPolicyRegistry.Default.Find(protocol));
    }

    [Fact]
    public void Find_NullProtocolId_FailsClosed()
    {
        Assert.Null(DeviceBringUpPolicyRegistry.Default.Find((ProtocolId?)null));
        Assert.False(DeviceBringUpPolicyRegistry.Default.SupportsSerialTransport((ProtocolId?)null));
    }

    [Fact]
    public void SupportsSerialTransport_ProtocolIdProjection_MatchesStringLookup()
    {
        var registry = DeviceBringUpPolicyRegistry.Default;

        foreach (var policy in registry.All)
        {
            var protocol = ProtocolId.Parse(policy.ProtocolToken);
            Assert.Equal(registry.SupportsSerialTransport(policy.ProtocolToken),
                registry.SupportsSerialTransport(protocol));
        }

        Assert.True(registry.SupportsSerialTransport(ProtocolId.Mtk));
        Assert.False(registry.SupportsSerialTransport(ProtocolId.Sunxi));
    }

    [Fact]
    public void TypedLookup_RegistryThroughPublicInterface_StillResolves()
    {
        IDeviceBringUpPolicyRegistry registry = DeviceBringUpPolicyRegistry.Default;

        Assert.Same(registry.Find("mtk"), registry.Find(ProtocolId.Mtk));
        Assert.True(registry.SupportsSerialTransport(ProtocolId.Edl));
        Assert.Null(registry.Find((ProtocolId?)null));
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

        public IDeviceBringUpPolicy? Find(ProtocolId? protocol)
            => protocol is { } id ? Find(id.Value) : null;

        public bool SupportsSerialTransport(string? protocolToken)
            => Find(protocolToken) is { SupportsSerialTransport: true };

        public bool SupportsSerialTransport(ProtocolId? protocol)
            => Find(protocol) is { SupportsSerialTransport: true };
    }
}