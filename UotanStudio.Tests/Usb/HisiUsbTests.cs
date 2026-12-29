using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Drivers;
using UotanStudio.ViewModels.Shell;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class HisiUsbTests
{
    private const string HardwareId = @"USB\VID_12D1&PID_3609";

    [Fact]
    public void InterfaceProfiles_NoDeviceAttached_OffersOnlyExactKirinVcomId()
    {
        using var tree = new UsbTreeViewModel(monitorDeviceChanges: false,
            topologySource: () => throw new InvalidOperationException("Unexpected topology read."));

        var profile = Assert.Single(tree.InterfaceProfiles, item => item.Token == "hisi");

        Assert.Equal("Kirin VCOM", profile.DisplayName);
        Assert.Equal(HardwareId, Assert.Single(profile.HardwareIds));
        Assert.DoesNotContain(tree.InterfaceProfiles, item => item.Token != "hisi" &&
            item.HardwareIds.Contains(HardwareId, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Retain_VcomAndUnrelatedDevices_OnlyOffersKirinTakeoverForVcom()
    {
        var vcom = Node(@"USB\VID_12D1&PID_3609\A");
        var roots = UsbTopologyTree.Build([vcom, Node(@"USB\VID_12D1&PID_3608\B"),
            Node(@"USB\VID_12D1&PID_360A\C"), Node(@"USB\VID_12D2&PID_3609\D")]);

        var retained = UsbTopologyTree.Retain(roots, UsbTreeViewModel.IsFilteredIn);

        Assert.Same(vcom, Assert.Single(retained).Node);
        Assert.Equal("hisi", vcom.Protocol);
        var row = new UsbTreeNodeViewModel(vcom, new UsbTopologyCapabilities { Backend = UsbTopologyBackendKind.WindowsPnp }, [], 0);
        Assert.Equal("Kirin VCOM", row.ProtocolText);
        Assert.Equal("UotanStudio WinUSB (Kirin VCOM)", UsbTreeViewModel.DescribeTakeoverDevice(vcom));
    }

    [Theory]
    [InlineData(0x42, 1, "adb")]
    [InlineData(0x50, 1, "hdc")]
    [InlineData(0x42, 3, "fastboot")]
    public void Create_OtherHuaweiInterfaces_PreservesBridgeProtocol(byte subclass, byte protocol, string expected)
    {
        var node = Node(@"USB\VID_12D1&PID_107E&MI_01\A", subclass, protocol);

        Assert.Equal(expected, node.Protocol);
        Assert.True(UsbTreeViewModel.IsFilteredIn(node));
    }

    [Fact]
    public void BuildInf_KirinProfile_BindsOnlyVcomOnEveryArchitecture()
    {
        var profile = Assert.Single(UsbInterfaceCatalog.All, item => item.Token == "hisi");

        var inf = WinUsbSelfSignedDriverPackage.BuildInf(profile.HardwareIds, profile.DisplayName,
            "test.inf", "test.cat", Guid.Empty);

        Assert.Contains("UotanStudioDeviceName = \"Kirin VCOM\"", inf);
        Assert.Contains("Needs   = WINUSB.NT.Services", inf);
        var lines = inf.Split(Environment.NewLine);
        foreach (var architecture in new[] { "NTx86", "NTamd64", "NTarm64" })
        {
            var models = lines.SkipWhile(line => line != $"[UotanStudioWinUsb.{architecture}]")
                .Skip(1).TakeWhile(line => line.Length > 0);
            Assert.Equal($"%UotanStudioDeviceName% = UotanStudioWinUsb_Install, \"{HardwareId}\"",
                Assert.Single(models));
        }
    }

    [Fact]
    public void RuleContent_HuaweiAccess_RestrictsRuleToVcomProduct()
    {
        var rule = Assert.Single(LinuxUdevDeviceAccess.RuleContent.Split('\n'),
            line => line.Contains("ATTR{idVendor}==\"12d1\"", StringComparison.OrdinalIgnoreCase));

        Assert.Contains("ATTR{idProduct}==\"3609\"", rule);
    }

    private static UsbTopologyNode Node(string instanceId, byte? subclass = null, byte? protocol = null)
        => UsbTopologyNodes.Create(new UsbTopologyNode
        {
            InstanceId = instanceId,
            Kind = UsbTopologyNodeKind.Unknown,
            InterfaceClass = subclass.HasValue ? (byte)0xff : null,
            InterfaceSubClass = subclass,
            InterfaceProtocol = protocol
        });
}