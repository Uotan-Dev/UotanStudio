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