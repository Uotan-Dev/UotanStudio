using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class DeviceListReconciliationTests
{
    [Fact]
    public void ReconcileDevices_GroupIdChangedByAlias_ReplacesRowInPlaceWithoutDuplicates()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var adb = Group("adb:b894d791", "b894d791", DeviceProtocolKind.Adb, "adb:b894d791");
        var hdc = Group("usb-hdc", "59C0225509000556", DeviceProtocolKind.Hdc, "usb-hdc");
        viewModel.ReconcileDevices([adb, hdc]);
        var originalAdb = viewModel.Devices[0];
        var originalHdc = viewModel.Devices[1];
        Assert.Equal(2, viewModel.Devices.Count);

        var aliasedHdc = Group("adb:b894d791", "59C0225509000556", DeviceProtocolKind.Hdc, "usb-hdc",
            networkAlias: "adb:b894d791");
        viewModel.ReconcileDevices([aliasedHdc]);

        Assert.Single(viewModel.Devices);
        Assert.Equal("59C0225509000556", viewModel.Devices[0].Serial);
        Assert.Equal(DeviceProtocolKind.Hdc, viewModel.Devices[0].Protocol);
        Assert.NotSame(originalAdb, viewModel.Devices[0]);
        Assert.NotSame(originalHdc, viewModel.Devices[0]);
    }

    [Fact]
    public void ReconcileDevices_DeviceLeaves_RemovesOnlyItsRow()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var adb = Group("adb:b894d791", "b894d791", DeviceProtocolKind.Adb, "adb:b894d791");
        var hdc = Group("usb-hdc", "59C0225509000556", DeviceProtocolKind.Hdc, "usb-hdc");
        viewModel.ReconcileDevices([adb, hdc]);
        var adbRow = viewModel.Devices[0];

        viewModel.ReconcileDevices([hdc]);

        Assert.Single(viewModel.Devices);
        Assert.Equal("59C0225509000556", viewModel.Devices[0].Serial);
        Assert.DoesNotContain(adbRow, viewModel.Devices);
    }

    [Fact]
    public void ReconcileDevices_ConnectionsChanged_ReusesKeyAndSelectedEndpoint()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var adb = Group("usb:one", "serial-one", DeviceProtocolKind.Adb, "usb:one");
        viewModel.ReconcileDevices([adb]);
        var row = viewModel.Devices[0];

        var updated = Group("usb:one", "serial-one", DeviceProtocolKind.Adb, "usb:one",
            state: "unauthorized");
        viewModel.ReconcileDevices([updated]);

        Assert.Single(viewModel.Devices);
        Assert.Equal("unauthorized", viewModel.Devices[0].State);
        Assert.NotSame(row, viewModel.Devices[0]);
        Assert.Equal("usb:one", viewModel.Devices[0].SelectedConnection.Key);
    }

    [Fact]
    public void ReconcileDevices_GroupKeysSwap_MatchesByStableEndpointIdentity()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var adb = Group("key-a", "serial-a", DeviceProtocolKind.Adb, "endpoint-a");
        var hdc = Group("key-b", "serial-b", DeviceProtocolKind.Hdc, "endpoint-b");
        viewModel.ReconcileDevices([adb, hdc]);

        var swappedAdb = Group("key-b", "serial-a", DeviceProtocolKind.Adb, "endpoint-a");
        var swappedHdc = Group("key-a", "serial-b", DeviceProtocolKind.Hdc, "endpoint-b");
        viewModel.ReconcileDevices([swappedAdb, swappedHdc]);

        Assert.Equal(2, viewModel.Devices.Count);
        Assert.Equal("serial-a", viewModel.Devices[0].Serial);
        Assert.Equal("serial-b", viewModel.Devices[1].Serial);
    }

    [Fact]
    public void ListTitle_PrefersModel_ThenSerialAndDisplayNamePrefersModel()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        viewModel.ReconcileDevices([Group("usb:amlogic", "123456", DeviceProtocolKind.Amlogic, "usb:amlogic")]);
        var device = viewModel.Devices[0];
        device.Model = "ReportedModel";

        device.UsbDeviceName = "GX-CHIP";

        Assert.Equal("ReportedModel", device.ListTitle);
        Assert.StartsWith("ReportedModel (", device.DisplayName, StringComparison.Ordinal);

        device.Model = string.Empty;
        Assert.Equal("123456", device.ListTitle);
        Assert.StartsWith("GX-CHIP (", device.DisplayName, StringComparison.Ordinal);

        device.UsbDeviceName = string.Empty;
        Assert.Equal("123456", device.ListTitle);
        Assert.StartsWith("123456 (", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveUsbDeviceName_MatchingSerialAndVidPid_ReturnsTopologyDescription()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        viewModel.ReconcileDevices([AmlogicGroup("usb:amlogic", "123456")]);
        var device = viewModel.Devices[0];
        var nodes = new[]
        {
            Node("hub", UsbTopologyNodeKind.Hub, 0x1B8E, 0xC003, null, "Generic Hub"),
            Node("other", UsbTopologyNodeKind.Device, 0x1B8E, 0xC003, "654321", "Other Chip"),
            Node("target", UsbTopologyNodeKind.Device, 0x1B8E, 0xC003, "123456", "GX-CHIP")
        };

        var resolved = DeviceViewModel.ResolveUsbDeviceName(device, nodes);

        Assert.Equal("GX-CHIP", resolved);
    }

    [Fact]
    public void ResolveUsbDeviceName_AmbiguousVidPidWithoutSerial_ReturnsEmpty()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        viewModel.ReconcileDevices([AmlogicGroup("usb:amlogic", "123456")]);
        var device = viewModel.Devices[0];
        var nodes = new[]
        {
            Node("one", UsbTopologyNodeKind.Device, 0x1B8E, 0xC003, null, "GX-CHIP"),
            Node("two", UsbTopologyNodeKind.Device, 0x1B8E, 0xC003, null, "Other Chip")
        };

        var resolved = DeviceViewModel.ResolveUsbDeviceName(device, nodes);

        Assert.Equal(string.Empty, resolved);
    }

    [Fact]
    public void ApplyUsbDeviceNames_UniqueVidPidCandidate_SetsUsbDeviceName()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        viewModel.ReconcileDevices([AmlogicGroup("usb:amlogic", "123456")]);
        var nodes = new[]
        {
            Node("target", UsbTopologyNodeKind.Device, 0x1B8E, 0xC003, null, "GX-CHIP")
        };
        var topology = new UsbTopologyResult(
            new UsbTopologyCapabilities { Backend = UsbTopologyBackendKind.WindowsPnp },
            UsbTopologyTree.Build(nodes),
            nodes,
            TimeSpan.Zero);

        viewModel.ApplyUsbDeviceNames(topology);

        Assert.Equal("GX-CHIP", viewModel.Devices[0].UsbDeviceName);
        Assert.Equal("123456", viewModel.Devices[0].ListTitle);
    }

    private static IReadOnlyList<DetectedDevice> AmlogicGroup(string key, string serial)
        => [new DetectedDevice
        {
            Key = key,
            Serial = serial,
            Protocol = DeviceProtocolKind.Amlogic,
            Transport = DeviceTransportKind.Usb,
            State = "worldcup",
            PhysicalId = key,
            VendorId = 0x1B8E,
            ProductId = 0xC003
        }];

    private static UsbTopologyNode Node(string instanceId, UsbTopologyNodeKind kind, ushort vendorId,
        ushort productId, string? serialNumber, string? description)
        => new()
        {
            InstanceId = instanceId,
            Kind = kind,
            VendorId = vendorId,
            ProductId = productId,
            SerialNumber = serialNumber,
            Description = description
        };

    private static IReadOnlyList<DetectedDevice> Group(string groupKey, string serial, DeviceProtocolKind protocol,
        string key, string? networkAlias = null, string state = "device")
        => [new DetectedDevice
        {
            Key = key,
            Serial = serial,
            Protocol = protocol,
            Transport = DeviceTransportKind.Usb,
            State = state,
            NetworkAlias = networkAlias,
            PhysicalId = networkAlias is null ? groupKey : null
        }];
}