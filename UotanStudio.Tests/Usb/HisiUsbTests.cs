using UotanStudio.Comm.Contracts;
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
        Assert.DoesNotContain(tree.InterfaceProfiles, item => item.Token == "hisi-update");
        Assert.DoesNotContain(tree.InterfaceProfiles, item =>
            item.HardwareIds.Contains(@"USB\VID_12D1&PID_107E", StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ClassifyInterface_UsbUpdateTriple_AnswersHisiUpdate()
    {
        Assert.Equal("hisi-update", UsbProtocolClassifier.ClassifyInterface(0xff, 0x13, 0x23));
        Assert.Equal("adb", UsbProtocolClassifier.ClassifyInterface(0xff, 0x42, 0x01));
        Assert.Equal("hdc", UsbProtocolClassifier.ClassifyInterface(0xff, 0x50, 0x01));
    }

    [Fact]
    public void TryParseDescriptor_UsbUpdateInterfaceFilter_SelectsFf1323BulkPair()
    {
        var descriptor = BuildUsbUpdateDescriptor();
        var filter = new UsbDeviceFilter
        {
            VendorId = 0x12D1,
            ProductId = 0x107E,
            InterfaceClass = 0xff,
            InterfaceSubClass = 0x13,
            InterfaceProtocol = 0x23
        };

        var parsed = Assert.IsType<LinuxUsbFinder.LinuxUsbDescriptorInfo>(
            LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter));
        var unfiltered = Assert.IsType<LinuxUsbFinder.LinuxUsbDescriptorInfo>(
            LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, new UsbDeviceFilter
            {
                VendorId = 0x12D1,
                ProductId = 0x107E
            }));

        Assert.Equal((byte)2, parsed.InterfaceId);
        Assert.Equal((byte)0xff, parsed.InterfaceClass);
        Assert.Equal((byte)0x13, parsed.InterfaceSubClass);
        Assert.Equal((byte)0x23, parsed.InterfaceProtocol);
        Assert.Equal((byte)0x82, parsed.EndpointIn);
        Assert.Equal((byte)0x02, parsed.EndpointOut);
        Assert.Equal(3, parsed.Interfaces.Count);
        Assert.Equal((byte)0x42, unfiltered.InterfaceSubClass);
        Assert.Equal((byte)0x01, unfiltered.InterfaceProtocol);
    }

    private static byte[] BuildUsbUpdateDescriptor()
    {
        var bytes = new List<byte>
        {
            18, 1, 0x00, 0x02, 0, 0, 0, 0x40,
            0xD1, 0x12, 0x7E, 0x10, 0, 0, 0, 0, 0, 1
        };
        AppendInterface(bytes, 0, 0xff, 0x13, 0x21, (0x81, 2), (0x01, 2));
        AppendInterface(bytes, 1, 0xff, 0x42, 0x01, (0x83, 2), (0x03, 2));
        AppendInterface(bytes, 2, 0xff, 0x13, 0x23, (0x82, 2), (0x02, 2));
        return [.. bytes];
    }

    private static void AppendInterface(List<byte> bytes, byte number, byte cls, byte sub, byte proto,
        (byte Address, byte Attributes) inEndpoint, (byte Address, byte Attributes) outEndpoint)
    {
        bytes.AddRange([9, 4, number, 0, 2, cls, sub, proto, 0]);
        AppendEndpoint(bytes, inEndpoint);
        AppendEndpoint(bytes, outEndpoint);
    }

    private static void AppendEndpoint(List<byte> bytes, (byte Address, byte Attributes) endpoint)
        => bytes.AddRange([7, 5, endpoint.Address, endpoint.Attributes, 0x00, 0x02, 0]);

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