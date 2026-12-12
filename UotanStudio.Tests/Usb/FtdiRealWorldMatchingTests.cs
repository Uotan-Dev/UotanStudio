using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Regression cases observed on a real FT2232HL attached through the vendor VCP driver: D2XX reports one
/// descriptor per channel with a channel-suffixed serial, while USB topology reports the bare serial.
/// <para>真实接入厂商 VCP 驱动的 FT2232HL 上观察到的回归场景：D2XX 为每个通道上报一条带通道后缀序列号的描述，
/// 而 USB 拓扑上报的是裸序列号。</para>
/// </summary>
public sealed class FtdiRealWorldMatchingTests
{
    private static readonly FtdiDeviceDescriptor ChannelA = Create("FT2232HLA");
    private static readonly FtdiDeviceDescriptor ChannelB = Create("FT2232HLB");

    [Theory]
    [InlineData("ft2232hl")]
    [InlineData("FT2232HL")]
    public void Match_BareUsbSerial_ResolvesChannelDescriptor(string usbSerial)
    {
        var result = FtdiDeviceMatcher.Match([ChannelA, ChannelB], 0x0403, 0x6010, usbSerial, null);

        Assert.NotNull(result);
        Assert.Equal(FtdiAccessPath.D2xx, result.AccessPath);
    }

    [Fact]
    public void Match_ChannelSuffixedSerial_StillResolvesExactly()
    {
        var result = FtdiDeviceMatcher.Match([ChannelA, ChannelB], 0x0403, 0x6010, "FT2232HLB", null);

        Assert.Same(ChannelB, result);
    }

    [Fact]
    public void Match_UnrelatedSerial_StillRefuses()
    {
        var result = FtdiDeviceMatcher.Match([ChannelA, ChannelB], 0x0403, 0x6010, "OTHERCHIP", null);

        Assert.Null(result);
    }

    private static FtdiDeviceDescriptor Create(string serial) => new()
    {
        Family = FtdiChipFamily.Ft2232H,
        VendorId = 0x0403,
        ProductId = 0x6010,
        SerialNumber = serial,
        Description = "FT2232H",
        AccessPath = FtdiAccessPath.D2xx,
        D2xxIndex = serial.EndsWith('A') ? 0 : 1
    };
}