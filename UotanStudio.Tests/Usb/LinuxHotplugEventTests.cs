using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Core;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class LinuxHotplugEventTests
{
    [Theory]
    [InlineData("bus/usb/009/003", "/dev/bus/usb/009/003")]
    [InlineData("/bus/usb/009/003", "/dev/bus/usb/009/003")]
    [InlineData("/dev/bus/usb/009/003", "/dev/bus/usb/009/003")]
    public void TryParseUsbHint_DevNameForms_ResolveToTheUsbfsNode(string devName, string expected)
    {
        var payload = "add@/devices/platform/usb/usb9/9-1\0" +
            "ACTION=add\0DEVTYPE=usb_device\0SUBSYSTEM=usb\0" +
            "DEVNAME=" + devName + "\0" +
            "DEVPATH=/devices/platform/usb/usb9/9-1\0" +
            "PRODUCT=3/20ff/0\0";
        var buffer = Encoding.UTF8.GetBytes(payload);

        var parsed = UdevHotplugMonitor.TryParseUsbHint(buffer, buffer.Length, out var hint);

        Assert.True(parsed);
        Assert.Equal(expected, hint.DevicePath);
        Assert.Equal(UsbDeviceChangeKind.Added, hint.Kind);
        Assert.Equal((ushort)0x0003, hint.VendorId);
        Assert.Equal((ushort)0x20FF, hint.ProductId);
        Assert.Equal("/devices/platform/usb/usb9/9-1", hint.PhysicalPortPath);
    }

    [Fact]
    public void Apply_UnhandledHint_EnumeratesANewDeviceInsteadOfReusingTheCachedInventory()
    {
        var provider = new FakeProvider();
        var enumerator = new UsbIncrementalEnumerator([provider], filter: null);
        Assert.Empty(enumerator.Enumerate());
        provider.Devices =
        [
            new UsbDeviceInfo
            {
                ApiName = "test",
                DevicePath = "/dev/bus/usb/009/004",
                VendorId = 0x0E8D,
                ProductId = 0x20FF,
                SerialNumber = "serial-mtk"
            }
        ];

        var changes = enumerator.Apply(
        [
            new UsbDeviceProbeHint
            {
                Kind = UsbDeviceChangeKind.Added,
                DevicePath = "/dev/bus/usb/009/004",
                PhysicalPortPath = "/devices/platform/usb/usb9/9-1",
                VendorId = 0x0E8D,
                ProductId = 0x20FF
            }
        ]);

        var change = Assert.Single(changes);
        Assert.Equal(UsbDeviceChangeKind.Added, change.Kind);
        Assert.Equal("/dev/bus/usb/009/004", change.Device.DevicePath);
    }

    private sealed class FakeProvider : IUsbApiProvider
    {
        public IReadOnlyList<UsbDeviceInfo> Devices { get; set; } = [];

        public string ApiName => "test";

        public UsbApiKind ApiKind => UsbApiKind.Native;

        public bool IsSupportedOnCurrentPlatform => true;

        public IReadOnlyList<UsbDeviceInfo> EnumerateDeviceInfos(UsbDeviceFilter? filter = null) => Devices;

        public IReadOnlyList<IUsbDeviceSession> EnumerateDeviceSessions(UsbDeviceFilter? filter = null) => [];

        public UsbApiCapabilities GetCapabilities() => new() { ApiName = "test", ApiKind = UsbApiKind.Native };
    }
}