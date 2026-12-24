using UotanStudio.Comm.Contracts;
using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class ServerTargetVisibilityTests
{
    private static DeviceEndpoint Endpoint(string protocol, string address, string? state, string targetTransport = "USB")
        => new()
        {
            Source = protocol + "-server@127.0.0.1:1",
            Transport = protocol + "-server",
            Address = address,
            Serial = address,
            DisplayName = address,
            Protocol = protocol,
            Route = "server",
            State = state,
            TargetTransport = targetTransport
        };

    [Theory]
    [InlineData("offline")]
    [InlineData("Offline")]
    [InlineData(" offline ")]
    public void AdbDevice_OfflineServerTarget_IsFiltered(string state)
    {
        var row = DeviceMonitorService.AdbDevice(Endpoint("adb", "emulator-5554", state), [], null);

        Assert.Null(row);
    }

    [Fact]
    public void AdbDevice_ConnectedAndUnauthorizedTargets_ProduceRows()
    {
        var connected = DeviceMonitorService.AdbDevice(Endpoint("adb", "emu-1", "device"), [], null);
        var unauthorized = DeviceMonitorService.AdbDevice(Endpoint("adb", "emu-2", "unauthorized"), [], null);

        Assert.NotNull(connected);
        Assert.Equal("device", connected.State);
        Assert.Equal("adb:emu-1", connected.Key);
        Assert.Equal(DeviceTransportKind.Usb, connected.Transport);
        Assert.NotNull(unauthorized);
        Assert.Equal("unauthorized", unauthorized.State);
    }

    [Fact]
    public void AdbDevice_MissingState_IsFilteredAsOffline()
    {
        Assert.Null(DeviceMonitorService.AdbDevice(Endpoint("adb", "emu-3", null), [], null));
    }

    [Theory]
    [InlineData("Offline")]
    [InlineData("offline")]
    [InlineData("Ready")]
    [InlineData("")]
    public void HdcDevice_OfflineOrUnknownState_IsFiltered(string state)
    {
        Assert.Null(DeviceMonitorService.HdcDevice(Endpoint("hdc", "key-1", state), []));
    }

    [Fact]
    public void HdcDevice_ConnectedAndUnauthorizedTargets_ProduceRows()
    {
        var connected = DeviceMonitorService.HdcDevice(Endpoint("hdc", "key-1", "Connected"), []);
        var unauthorized = DeviceMonitorService.HdcDevice(Endpoint("hdc", "key-2", "Unauthorized"), []);

        Assert.NotNull(connected);
        Assert.Equal("device", connected.State);
        Assert.Equal("hdc:key-1", connected.Key);
        Assert.Equal(DeviceTransportKind.Usb, connected.Transport);
        Assert.NotNull(unauthorized);
        Assert.Equal("unauthorized", unauthorized.State);
    }

    [Fact]
    public void HdcDevice_UnsupportedTransport_IsFiltered()
    {
        Assert.Null(DeviceMonitorService.HdcDevice(Endpoint("hdc", "COM3", "Connected", "UART"), []));
    }
}