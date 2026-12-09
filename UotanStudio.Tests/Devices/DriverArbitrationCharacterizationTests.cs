using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using Xunit;


namespace UotanStudio.Tests.Devices;

/// <summary>
/// Characterizes the read-only decision surface of <c>DownloadDriverArbiter</c> before the MTK/UNISOC special
/// cases fold into the unified device-discovery lifecycle: which protocol tags reach a platform probe at all,
/// which inputs fail closed, and which inputs the evidence record echoes back.
/// <para>在 MTK/紫光特判折入统一设备发现生命周期之前，特征化 <c>DownloadDriverArbiter</c> 的只读决策面：
/// 哪些协议标记会进入平台探测、哪些输入一律 fail-closed，以及证据记录会回填哪些输入。</para>
/// </summary>
public sealed class DriverArbitrationCharacterizationTests
{
    private const ushort MediaTekVendorId = 0x0E8D;

    private const ushort MediaTekPreloaderProductId = 0x2000;

    private const string UnresolvableDevicePath =
        @"\\?\acpi#pnp0c0f#2#00000000#{11111111-2222-3333-4444-555555555555}";

    [Theory]
    [InlineData("adb")]
    [InlineData("fastboot")]
    [InlineData("sunxi")]
    [InlineData("rkdl")]
    public void Arbitrate_ProtocolWithoutASerialPath_ReturnsNativeUsbEvenWhenDescriptorsClassifyAsMtk(string protocol)
    {
        var endpoint = CreateEndpoint(UnresolvableDevicePath, MediaTekVendorId, MediaTekPreloaderProductId);

        var evidence = DownloadDriverArbiter.Instance.Arbitrate(protocol, endpoint, CancellationToken.None);

        Assert.Equal(DownloadDriverRoute.Usb, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
        Assert.Null(evidence.InstanceIdentity);
        Assert.Null(evidence.PortName);
        Assert.Empty(evidence.CandidatePorts);
        Assert.Equal(protocol, evidence.Protocol);
        Assert.Equal("mtk", evidence.ClassifiedProtocol);
    }

    [Theory]
    [InlineData("edl")]
    [InlineData("mtk")]
    [InlineData("unisoc")]
    public void Arbitrate_SerialCapableProtocolOnAnUnresolvablePath_FailsClosedInsteadOfFallingBack(string protocol)
    {
        var endpoint = CreateEndpoint(UnresolvableDevicePath, MediaTekVendorId, MediaTekPreloaderProductId);

        var evidence = DownloadDriverArbiter.Instance.Arbitrate(protocol, endpoint, CancellationToken.None);

        Assert.Equal(DownloadDriverRoute.FailClosed, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
        Assert.Null(evidence.PortName);
        Assert.Empty(evidence.CandidatePorts);
        Assert.NotNull(evidence.FailureReason);
    }

    [Fact]
    public void Arbitrate_NoProtocolTagButMtkDescriptors_GatesOnTheClassifiedProtocol()
    {
        var endpoint = CreateEndpoint(UnresolvableDevicePath, MediaTekVendorId, MediaTekPreloaderProductId);

        var evidence = DownloadDriverArbiter.Instance.Arbitrate(null, endpoint, CancellationToken.None);

        Assert.Null(evidence.Protocol);
        Assert.Equal("mtk", evidence.ClassifiedProtocol);
        Assert.Equal(DownloadDriverRoute.FailClosed, evidence.Decision);
        Assert.Equal(DownloadDriverEvidenceLevel.None, evidence.EvidenceLevel);
    }

    [Fact]
    public void Arbitrate_Evidence_EchoesTheNormalizedTagAndTheDescriptorIdentity()
    {
        var endpoint = CreateEndpoint(UnresolvableDevicePath, MediaTekVendorId, MediaTekPreloaderProductId);

        var evidence = DownloadDriverArbiter.Instance.Arbitrate(" MTK ", endpoint, CancellationToken.None);

        Assert.Equal("mtk", evidence.Protocol);
        Assert.Equal("mtk", evidence.ClassifiedProtocol);
        Assert.Equal(MediaTekVendorId, evidence.VendorId);
        Assert.Equal(MediaTekPreloaderProductId, evidence.ProductId);
    }

    [Fact]
    public void Arbitrate_CancelledToken_ThrowsBeforeAnyDecisionIsMade()
    {
        var endpoint = CreateEndpoint(UnresolvableDevicePath, MediaTekVendorId, MediaTekPreloaderProductId);
        var cancellationToken = new CancellationToken(canceled: true);

        Assert.Throws<OperationCanceledException>(() =>
        {
            DownloadDriverArbiter.Instance.Arbitrate("adb", endpoint, cancellationToken);
        });
    }

    [Fact]
    public void Arbitrate_NullEndpoint_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            DownloadDriverArbiter.Instance.Arbitrate("adb", null!, CancellationToken.None);
        });
    }

    private static UsbEndpointDetails CreateEndpoint(string path, ushort vendorId, ushort productId)
    {
        return new UsbEndpointDetails(UsbApiKind.Native, path, vendorId, productId, null, null, null);
    }
}