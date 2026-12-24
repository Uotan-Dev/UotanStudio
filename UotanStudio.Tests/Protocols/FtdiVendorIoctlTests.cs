using UotanStudio.Comm.Protocols.Ftdi;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Locks the interface-path parsing that groups the channels of one FTDI bridge onto a single chip.
/// <para>锁定把一颗 FTDI 桥接芯片的各通道归到同一芯片的接口路径解析。</para>
/// </summary>
public sealed class FtdiVendorIoctlTests
{
    private const string ChannelAPath =
        @"\\?\usb#vid_0403&pid_6010&mi_00#6&1a2b3c4d&0&2#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}";

    private const string ChannelBPath =
        @"\\?\usb#vid_0403&pid_6010&mi_01#6&1a2b3c4d&0&2#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}";

    [Theory]
    [InlineData(ChannelAPath, ChannelBPath, true)]
    [InlineData(ChannelAPath, @"\\?\usb#vid_0403&pid_6010&mi_01#6&9999&0&2#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}", false)]
    [InlineData(
        @"\\?\usb#vid_0403&pid_6010&mi_00#a&27e111f9&0&0000#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
        @"\\?\usb#vid_0403&pid_6010&mi_01#a&27e111f9&0&0001#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
        true)]
    [InlineData(
        @"\\?\usb#vid_0403&pid_6010&mi_00#a&27e111f9&0&0000#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
        @"\\?\usb#vid_0403&pid_6010&mi_01#a&27e111f9&1&0001#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
        false)]
    public void ParseInstanceId_GroupsChannelsOfOneChipOnly(string first, string second, bool expected)
    {
        var firstKey = FtdiVendorIoctl.ParseInstanceId(first);
        var secondKey = FtdiVendorIoctl.ParseInstanceId(second);

        Assert.NotNull(firstKey);
        Assert.Equal(expected, string.Equals(firstKey, secondKey, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParseInstanceId_RealChannelPath_DropsOnlyFinalInterfaceIndex()
    {
        var key = FtdiVendorIoctl.ParseInstanceId(
            @"\\?\usb#vid_0403&pid_6010&mi_01#a&27e111f9&0&0001#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}");

        Assert.Equal("a&27e111f9&0", key);
    }

    [Fact]
    public void TryResolveEndpoint_ReadsIdsAndChannel()
    {
        var endpoint = FtdiVendorIoctl.TryResolveEndpoint(ChannelBPath);

        Assert.NotNull(endpoint);
        Assert.Equal(0x0403, endpoint.VendorId);
        Assert.Equal(0x6010, endpoint.ProductId);
        Assert.Equal(1, endpoint.ChannelIndex);
    }

    [Fact]
    public void TryResolveEndpoint_RejectsNonBridgePath()
        => Assert.Null(FtdiVendorIoctl.TryResolveEndpoint(
            @"\\?\usb#vid_1234&pid_5678&mi_00#6&1&0&2#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}"));
}