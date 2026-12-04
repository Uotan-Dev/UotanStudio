using System.Reflection;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins that a native USB open which fails on an Allwinner endpoint still reaches the vendor's legacy bulk driver,
/// and that it does so through the protocol's own bring-up policy rather than through a vendor branch in the shared
/// transport opener.
/// <para>钉住一件事：全志端点上的原生 USB 打开失败后仍能到达厂商旧式批量驱动，并且是通过协议自身的拉起策略而不是共享传输开启器
/// 里的厂商分支到达的。</para>
/// </summary>
public sealed class BringUpFallbackDispatchTests
{
    private const string DevicePath =
        @"\\?\usb#vid_1f3a&pid_efe8#0123456789#{0e57c50f-0ccc-4ad2-a895-93c5ed119860}";

    [Fact]
    public void SunxiPolicy_OwnsTheVendorFallbackForItsProtocol()
    {
        var policy = DeviceBringUpPolicyRegistry.Default.Find("sunxi");

        Assert.IsType<SunxiBringUpPolicy>(policy);
        Assert.Equal(DeviceSessionKind.Sunxi, policy!.SessionKind);
        Assert.False(policy.SupportsSerialTransport);
    }

    [Theory]
    [InlineData("edl")]
    [InlineData("mtk")]
    [InlineData("unisoc")]
    public void SerialCapablePolicies_KeepTheirOriginalContract(string token)
    {
        var policy = DeviceBringUpPolicyRegistry.Default.Find(token);

        Assert.NotNull(policy);
        Assert.True(policy!.SupportsSerialTransport);
    }

    [Theory]
    [InlineData("edl")]
    [InlineData("mtk")]
    [InlineData("unisoc")]
    public void RegisteredPolicyWithoutAVendorFallback_AnswersNullWithoutTouchingTheDevice(string token)
    {
        var policy = DeviceBringUpPolicyRegistry.Default.Find(token);

        Assert.NotNull(policy);
        Assert.Null(policy!.TryOpenFallbackTransport(CreateRequest("0x0E8D", 0x2000), CancellationToken.None));
    }

    [Fact]
    public void SunxiPolicy_WithoutTheVendorInterface_AnswersNullInsteadOfThrowing()
    {
        var policy = new SunxiBringUpPolicy();

        Assert.Null(policy.TryOpenFallbackTransport(
            CreateRequest("vid_1f3a&pid_efe8", 0x1F3A, 0xEFE8), CancellationToken.None));
    }

    [Fact]
    public void SunxiPolicy_LegacyDriverAbsent_AnswersNullSoTheCallerKeepsItsOpenFailure()
    {
        var policy = new SunxiBringUpPolicy();
        var nonWindowsPath = @"\\?\usb#vid_1f3a&pid_efe8#0123456789#{0e57c50f-0ccc-4ad2-a895-93c5ed119860}";

        Assert.Null(policy.TryOpenFallbackTransport(
            CreateRequest(nonWindowsPath, 0x1F3A, 0xEFE8), CancellationToken.None));
    }

    [Fact]
    public void SunxiPolicy_AlreadyCancelledOpen_FailsBeforeAnyDriverInteraction()
    {
        var policy = new SunxiBringUpPolicy();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => policy.TryOpenFallbackTransport(
            CreateRequest("vid_1f3a&pid_efe8", 0x1F3A, 0xEFE8), cancelled.Token));
    }

    [Fact]
    public void TransportOpener_CarriesNoVendorBranchAndDispatchesToThePolicy()
    {
        var opener = typeof(CommDeviceTransportOpener);
        var methods = opener.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        Assert.Contains(methods, method => method.Name == "OpenFallbackTransport");
        Assert.Contains(methods, method => method.Name == "OpenNativeSessionWithRetry");
        Assert.DoesNotContain(methods, method => method.Name.Contains("Sunxi", StringComparison.Ordinal));
        Assert.DoesNotContain(methods, method => method.Name.Contains("AwUsb", StringComparison.Ordinal));
    }

    private static BootPortFallbackRequest CreateRequest(string address, ushort vendorId, ushort productId)
        => new(
            new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = address,
                Protocol = "sunxi",
                Route = "direct-usb",
            },
            new UsbEndpointDetails(UsbApiKind.Native, DevicePath, vendorId, productId, null, null, null));

    private static BootPortFallbackRequest CreateRequest(string address, ushort productId)
        => CreateRequest(address, 0x0E8D, productId);
}