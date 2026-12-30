using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Protocols.Hisi;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using UotanStudio.Services.Devices;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

[Collection("Composite device cards")]
public sealed class HisiManagerTests
{
    [Fact]
    public void Scan_ExactUsbAndSerialPorts_ShowsKirinBadgesWithoutOpeningDevices()
    {
        var bus = new Bus(Usb("first"), Usb("second"), Usb("other", 0x107E))
        {
            Ports = [new("COM7", 0x12D1, 0x3609, "hisi"), new("COM8", 0x12D1, 0x107E, "hisi"),
                new("COM9", 0x12D1, 0x3609, "other"), new("COMx", 0x12D1, 0x3609, "hisi")]
        };
        using var monitor = bus.CreateMonitor();

        var devices = monitor.Scan();

        Assert.Equal(["first", "second", "COM7"], devices.Select(device => device.Key));
        Assert.All(devices, device =>
        {
            Assert.Equal(DeviceProtocolKind.Hisi, device.Protocol);
            var card = new DeviceInfo([device]);
            Assert.True(card.ListShowsModeBadge);
            Assert.True(card.ShowsModeBadge);
            Assert.Equal("Kirin VCOM", card.ListMode);
            Assert.Equal("Kirin VCOM", card.Mode);
        });
        Assert.Equal(DeviceTransportKind.Serial, devices[2].Transport);
        Assert.Equal("COM7", new DeviceInfo([devices[2]]).LinkPort);
        Assert.Empty(bus.Opened);
    }

    [Fact]
    public async Task RunHisiAsync_IdenticalBoards_OpensOnlySelectedEndpointAndReleasesAfterFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus(Usb("first"), Usb("second"));
        using var monitor = bus.CreateMonitor();
        var selected = monitor.Scan().Single(device => device.Key == "second");

        await Assert.ThrowsAsync<InvalidDataException>(() => monitor.RunHisiAsync<int>(selected,
            (_, _) => throw new InvalidDataException("operation failed"), token));
        var result = await monitor.RunHisiAsync(selected, (_, ct) => Task.FromResult(ct), token);

        Assert.Equal(token, result);
        Assert.Equal(["second", "second"], bus.Opened.Select(item => item.Key));
        Assert.All(bus.Opened, item =>
        {
            Assert.Equal(1, item.Transport.DisposeCount);
            Assert.Empty(item.Transport.Writes);
        });
    }

    [Fact]
    public async Task RunHisiAsync_StaleSelectionOrCancellation_DoesNotOpenAnotherBoard()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus(Usb("first"), Usb("second"));
        using var monitor = bus.CreateMonitor();
        var selected = monitor.Scan().Single(device => device.Key == "second");
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => monitor.RunHisiAsync(selected,
            (_, _) => Task.FromResult(true), cancelled.Token));
        bus.Endpoints = [Usb("first"), Usb("second", 0x107E)];
        await monitor.Controller.RefreshAsync(token);
        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));

        Assert.Empty(bus.Opened);
    }

    [Fact]
    public async Task RunHisiAsync_RefreshWithSameKey_AcceptsDescriptorCopyButRejectsDifferentInstance()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus(Usb("slot"));
        using var monitor = bus.CreateMonitor();
        var selected = Assert.Single(monitor.Scan());
        bus.Endpoints = [Usb("slot")];
        await monitor.Controller.RefreshAsync(token);
        Assert.True(await monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));

        bus.Endpoints = [Usb("slot", instance: "replacement")];
        await monitor.Controller.RefreshAsync(token);
        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));
        Assert.Equal("slot", Assert.Single(bus.Opened).Key);
    }

    [Fact]
    public async Task RunHisiAsync_RetiredTransportGeneration_RejectsAndReturnsBorrow()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus(Usb("first", serial: "board"), Usb("second", serial: "board"));
        using var monitor = bus.CreateMonitor();
        var selected = monitor.Scan().Single(device => device.Key == "first");
        var controller = monitor.Controller;
        var snapshot = controller.Snapshot;
        var lease = await controller.OpenAsync(snapshot, selected.Endpoint!.Id, DeviceSessionKind.Hisi, token);
        var settled = controller.SettleLease(lease, DeviceSessionKind.Hisi);
        var other = snapshot.Endpoints.Single(endpoint => endpoint.Address == "second");
        await using var replacement = await controller.OpenAsync(snapshot, other.Id, DeviceSessionKind.Hisi, token);

        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));

        Assert.Equal(0, settled.ActiveBorrows);
        Assert.Equal(0, bus.Opened[0].Transport.DisposeCount);
        await controller.ReleaseSettledDeviceAsync(settled.Id, token);
        Assert.Equal(1, bus.Opened[0].Transport.DisposeCount);
    }

    [Fact]
    public async Task HandleHisiPortRemovalAsync_OnlyKnownPort_RefreshesAndReleasesSettledSession()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus { Ports = [new("COM7", 0x12D1, 0x3609, "hisi")] };
        using var monitor = bus.CreateMonitor();
        Assert.Single(monitor.Scan());
        var version = monitor.CurrentScanVersion;
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM7",
            Protocol = "hisi"
        };
        using var transport = new ScriptedCommTransport();
        var controller = monitor.Controller;
        controller.SettleLease(controller.AdoptSession(endpoint, new HisiSession(transport)), DeviceSessionKind.Hisi);

        await monitor.HandleHisiPortRemovalAsync("COM9").WaitAsync(token);
        Assert.Equal(version, monitor.CurrentScanVersion);
        Assert.Single(controller.SettledDevices);

        bus.Ports = [];
        await monitor.HandleHisiPortRemovalAsync("com7").WaitAsync(token);
        Assert.Equal(version + 1, monitor.CurrentScanVersion);
        Assert.Empty(controller.SettledDevices);
        Assert.Empty(monitor.Scan());
    }

    [Fact]
    public async Task RunHisiAsync_SameModelAndPort_RejectsChangedOrAmbiguousInstance()
    {
        var token = TestContext.Current.CancellationToken;
        var original = new FastBootPort("COM8", 0x12D1, 0x3609, "hisi") { DeviceInstanceId = "board-A" };
        var bus = new Bus { Ports = [original] };
        using var monitor = bus.CreateMonitor();
        var selected = Assert.Single(monitor.Scan());
        Assert.Equal("board-A", selected.PhysicalId);
        var replacement = original with { DeviceInstanceId = "board-B" };
        using var transport = new ScriptedCommTransport();
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM8",
            Protocol = "hisi"
        };
        var controller = monitor.Controller;
        var settled = controller.SettleLease(controller.AdoptSession(endpoint, new HisiSession(transport)), DeviceSessionKind.Hisi);

        bus.Ports = [replacement];
        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));
        bus.Ports = [original, replacement with { PortName = "com8" }];
        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));
        Assert.Equal(0, settled.ActiveBorrows);
        Assert.Empty(transport.Writes);
        await controller.ReleaseSettledDeviceAsync(settled.Id, token);
    }

    [Fact]
    public async Task RunHisiAsync_SerialOnly_BorrowsExactSettledPortAndRejectsReassignedName()
    {
        var token = TestContext.Current.CancellationToken;
        var target = new FastBootPort("COM8", 0x12D1, 0x3609, "hisi") { DeviceInstanceId = "board-A" };
        var bus = new Bus { Ports = [new("COM7", 0x12D1, 0x3609, "hisi"), target] };
        using var monitor = bus.CreateMonitor();
        var selected = monitor.Scan().Single(device => device.Key == "COM8");
        bus.Ports = [target with { PortName = "com8", DeviceInstanceId = "BOARD-A" }];
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM8",
            Protocol = "hisi"
        };
        using var transport = new ScriptedCommTransport();
        var session = new HisiSession(transport);
        var controller = monitor.Controller;
        var settled = controller.SettleLease(controller.AdoptSession(endpoint, session), DeviceSessionKind.Hisi);

        var count = await monitor.RunHisiAsync(selected, (current, _) =>
        {
            Assert.Same(session, current);
            return Task.FromResult(settled.ActiveBorrows);
        }, token);

        Assert.Equal(1, count);
        Assert.Equal(0, settled.ActiveBorrows);
        bus.Ports = [new("COM7", 0x12D1, 0x3609, "hisi"), new("COM8", 0x12D1, 0x107E, "hisi")];
        await Assert.ThrowsAsync<IOException>(() => monitor.RunHisiAsync(selected, (_, _) => Task.FromResult(true), token));
        Assert.Empty(transport.Writes);
        await controller.ReleaseSettledDeviceAsync(settled.Id, token);
        Assert.Empty(controller.SettledDevices);
    }

    [Fact]
    public async Task ReleaseSettledDeviceAsync_StaleSettlement_DoesNotReleaseReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus();
        using var monitor = bus.CreateMonitor();
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM7",
            Protocol = "hisi"
        };
        var controller = monitor.Controller;
        var first = controller.SettleLease(controller.AdoptSession(endpoint, new HisiSession(new ScriptedCommTransport())), DeviceSessionKind.Hisi);
        await controller.ReleaseSettledDeviceAsync(first, token);
        using var replacementTransport = new ScriptedCommTransport();
        var replacement = controller.SettleLease(controller.AdoptSession(endpoint, new HisiSession(replacementTransport)), DeviceSessionKind.Hisi);

        await controller.ReleaseSettledDeviceAsync(first, token);

        Assert.Same(replacement, Assert.Single(controller.SettledDevices));
        Assert.Equal(0, replacementTransport.DisposeCount);
        await controller.ReleaseSettledDeviceAsync(replacement, token);
        Assert.Empty(controller.SettledDevices);
    }

    [Fact]
    public void Scan_HisiUpdateComPort_ShowsKirinUpdateBadgesWithoutOpeningDevices()
    {
        var bus = new Bus
        {
            Ports =
            [
                new("COM10", 0x12D1, 0x107E, "hisi-update") { DeviceInstanceId = "adapter-A" },
                new("COM11", 0x12D1, 0x107E, "hisi"),
                new("COM12", 0x12D1, 0x3609, "other")
            ]
        };
        using var monitor = bus.CreateMonitor();

        var devices = monitor.Scan();

        var device = Assert.Single(devices);
        Assert.Equal("COM10", device.Key);
        Assert.Equal("COM10", device.Serial);
        Assert.Equal("adapter-A", device.PhysicalId);
        Assert.Equal(DeviceProtocolKind.HisiUpdate, device.Protocol);
        Assert.Equal(DeviceTransportKind.Serial, device.Transport);
        Assert.Equal("connected", device.State);
        Assert.Equal((ushort)0x12D1, device.VendorId);
        Assert.Equal((ushort)0x107E, device.ProductId);
        var card = new DeviceInfo([device]);
        Assert.True(card.IsKirin);
        Assert.True(card.IsHisiUpdate);
        Assert.False(card.IsHisi);
        Assert.True(card.ListShowsModeBadge);
        Assert.True(card.ShowsModeBadge);
        Assert.Equal("Kirin USB Update", card.ListMode);
        Assert.Equal("Kirin USB Update", card.Mode);
        Assert.Equal("Kirin USB Update", card.KirinMode);
        Assert.Equal("12D1:107E", card.KirinUsbIds);
        Assert.Equal("—", card.KirinInterface);
        var serialLabel = UotanStudio.Services.LanguageService.Instance.GetString("Device_KirinTransportSerial");
        Assert.Equal($"{serialLabel} (COM10)", card.KirinTransport);
        Assert.Equal("COM10", card.LinkPort);
        Assert.Empty(bus.Opened);
    }

    [Fact]
    public void DeviceInfo_KirinUsbUpdateComposite_ExposesModeUsbIdInterfaceAndTransport()
    {
        var usb = KirinUpdateUsbInfo();
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = usb.DeviceKey,
            Protocol = "hisi-update",
            UsbInfo = usb,
            Usb = new UsbEndpointDetails(UsbApiKind.Native, usb.DevicePath, usb.VendorId, usb.ProductId, 0xff, 0x13, 0x23)
        };
        var device = new DetectedDevice
        {
            Key = usb.DeviceKey,
            Serial = "unit",
            PhysicalId = "usb:unit",
            Protocol = DeviceProtocolKind.HisiUpdate,
            Transport = DeviceTransportKind.Usb,
            Endpoint = endpoint,
            VendorId = usb.VendorId,
            ProductId = usb.ProductId
        };

        var card = new DeviceInfo([device]);

        Assert.True(card.IsKirin);
        Assert.True(card.IsHisiUpdate);
        Assert.False(card.IsHisi);
        Assert.Equal("Kirin USB Update", card.KirinMode);
        Assert.Equal("12D1:107E", card.KirinUsbIds);
        Assert.Equal("ff/13/23", card.KirinInterface);
        var usbLabel = UotanStudio.Services.LanguageService.Instance.GetString("Device_KirinTransportUsb");
        Assert.Equal(usbLabel, card.KirinTransport);
        Assert.True(card.ShowsModeBadge);
        Assert.True(card.ListShowsModeBadge);
    }

    [Fact]
    public void DeviceInfo_KirinVcomEndpoint_ShowsVcomModeUsbIdAndNoUpdateInterface()
    {
        var device = new DetectedDevice
        {
            Key = "usb#vid_12d1&pid_3609#unit",
            Serial = "unit",
            PhysicalId = "usb:unit",
            Protocol = DeviceProtocolKind.Hisi,
            Transport = DeviceTransportKind.Usb,
            BoundSerialPort = "COM7",
            VendorId = 0x12D1,
            ProductId = 0x3609
        };

        var card = new DeviceInfo([device]);

        Assert.True(card.IsKirin);
        Assert.True(card.IsHisi);
        Assert.False(card.IsHisiUpdate);
        Assert.Equal("Kirin VCOM", card.KirinMode);
        Assert.Equal("12D1:3609", card.KirinUsbIds);
        Assert.Equal("—", card.KirinInterface);
        var usbLabel = UotanStudio.Services.LanguageService.Instance.GetString("Device_KirinTransportUsb");
        Assert.Equal($"{usbLabel} · COM7", card.KirinTransport);
        Assert.Equal("COM7", card.LinkPort);
    }

    [Fact]
    public void SelectedConnection_KirinVcomAndUsbUpdate_SwitchesKirinCardFields()
    {
        var vcom = new DetectedDevice
        {
            Key = "COM7",
            Serial = "COM7",
            PhysicalId = "board-A",
            Protocol = DeviceProtocolKind.Hisi,
            Transport = DeviceTransportKind.Serial,
            VendorId = 0x12D1,
            ProductId = 0x3609
        };
        var usb = KirinUpdateUsbInfo();
        var update = new DetectedDevice
        {
            Key = usb.DeviceKey,
            Serial = "unit",
            PhysicalId = "board-A",
            Protocol = DeviceProtocolKind.HisiUpdate,
            Transport = DeviceTransportKind.Usb,
            Endpoint = new DeviceEndpoint
            {
                Source = UsbDiscoverySource.SourceName,
                Transport = "Native",
                Address = usb.DeviceKey,
                Protocol = "hisi-update",
                UsbInfo = usb,
                Usb = new UsbEndpointDetails(UsbApiKind.Native, usb.DevicePath, usb.VendorId, usb.ProductId, 0xff, 0x13, 0x23)
            },
            VendorId = usb.VendorId,
            ProductId = usb.ProductId
        };
        var card = new DeviceInfo([vcom, update]);

        Assert.Same(vcom, card.Device);
        Assert.True(card.IsHisi);
        Assert.Equal("Kirin VCOM", card.KirinMode);
        Assert.Equal("12D1:3609", card.KirinUsbIds);

        var changed = new List<string>();
        card.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);
        card.SelectedConnection = update;

        Assert.Same(update, card.Device);
        Assert.True(card.IsKirin);
        Assert.True(card.IsHisiUpdate);
        Assert.False(card.IsHisi);
        Assert.Equal("Kirin USB Update", card.KirinMode);
        Assert.Equal("12D1:107E", card.KirinUsbIds);
        Assert.Equal("ff/13/23", card.KirinInterface);
        Assert.Contains(nameof(DeviceInfo.KirinMode), changed);
        Assert.Contains(nameof(DeviceInfo.KirinUsbIds), changed);
        Assert.Contains(nameof(DeviceInfo.KirinInterface), changed);

        card.SelectedConnection = vcom;

        Assert.True(card.IsHisi);
        Assert.False(card.IsHisiUpdate);
        Assert.Equal("—", card.KirinInterface);
    }

    [Fact]
    public void ProtocolMappings_HisiUpdateToken_MapsEndpointAndLabel()
    {
        Assert.Equal(DeviceProtocolKind.HisiUpdate, DeviceMonitorService.ProtocolKindFromToken("hisi-update"));
        Assert.Equal("hisi-update", DeviceMonitorService.ExpectedEndpointProtocol(DeviceProtocolKind.HisiUpdate));
        Assert.Equal("Kirin USB Update", new DetectedDevice
        {
            Key = "unit",
            Serial = "unit",
            Protocol = DeviceProtocolKind.HisiUpdate,
            Transport = DeviceTransportKind.Usb
        }.ProtocolLabel);
    }

    [Fact]
    public async Task RunHisiUpdateAsync_SerialOnly_BorrowsExactSettledUpdatePort()
    {
        var token = TestContext.Current.CancellationToken;
        var target = new FastBootPort("COM10", 0x12D1, 0x107E, "hisi-update") { DeviceInstanceId = "adapter-A" };
        var bus = new Bus { Ports = [target] };
        using var monitor = bus.CreateMonitor();
        var selected = Assert.Single(monitor.Scan());
        Assert.Equal(DeviceProtocolKind.HisiUpdate, selected.Protocol);
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM10",
            Protocol = "hisi-update"
        };
        using var transport = new ScriptedCommTransport();
        var session = new HisiUpdateSession(transport);
        var controller = monitor.Controller;
        var settled = controller.SettleLease(controller.AdoptSession(endpoint, session), DeviceSessionKind.HisiUpdate);

        var count = await monitor.RunHisiUpdateAsync(selected, (current, _) =>
        {
            Assert.Same(session, current);
            return Task.FromResult(settled.ActiveBorrows);
        }, token);

        Assert.Equal(1, count);
        Assert.Equal(0, settled.ActiveBorrows);
        Assert.Empty(transport.Writes);
        await controller.ReleaseSettledDeviceAsync(settled.Id, token);
        Assert.Empty(controller.SettledDevices);
    }

    [Fact]
    public async Task HandleHisiPortRemovalAsync_HisiUpdatePort_ReleasesSettledUpdateSession()
    {
        var token = TestContext.Current.CancellationToken;
        var bus = new Bus { Ports = [new("COM10", 0x12D1, 0x107E, "hisi-update") { DeviceInstanceId = "adapter-A" }] };
        using var monitor = bus.CreateMonitor();
        Assert.Single(monitor.Scan());
        var version = monitor.CurrentScanVersion;
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM10",
            Protocol = "hisi-update"
        };
        using var transport = new ScriptedCommTransport();
        var controller = monitor.Controller;
        controller.SettleLease(controller.AdoptSession(endpoint, new HisiUpdateSession(transport)), DeviceSessionKind.HisiUpdate);

        await monitor.HandleHisiPortRemovalAsync("com10").WaitAsync(token);

        Assert.Equal(version + 1, monitor.CurrentScanVersion);
        Assert.Empty(controller.SettledDevices);
    }

    private static UsbDeviceInfo KirinUpdateUsbInfo() => new()
    {
        DeviceKey = "usb#vid_12d1&pid_107e&mi_00#unit",
        DevicePath = "usb#vid_12d1&pid_107e&mi_00#unit",
        VendorId = 0x12D1,
        ProductId = 0x107E,
        SerialNumber = "unit",
        InterfaceClass = 0xff,
        InterfaceSubClass = 0x13,
        InterfaceProtocol = 0x23,
        InterfaceMetadataObserved = true,
        Interfaces =
        [
            new UsbInterfaceInfo { InterfaceNumber = 0, Class = 0xff, SubClass = 0x13, Protocol = 0x23 }
        ]
    };


    private static DeviceEndpoint Usb(string key, ushort productId = 0x3609, string? instance = null, string? serial = null) => new()
    {
        Source = UsbDiscoverySource.SourceName,
        Transport = "Native",
        Address = key,
        Protocol = productId == 0x3609 ? "hisi" : null,
        UsbInfo = new UsbDeviceInfo
        {
            DeviceKey = key,
            VendorId = 0x12D1,
            ProductId = productId,
            DeviceInstanceId = instance ?? key,
            SerialNumber = serial ?? key,
        },
    };

    private sealed class Bus(params DeviceEndpoint[] endpoints) : IDeviceDiscoverySource, IDeviceTransportOpener, IDeviceSessionFactory
    {
        public string Name => UsbDiscoverySource.SourceName;
        public DeviceSessionKind Kind => DeviceSessionKind.Hisi;
        public IReadOnlyList<DeviceEndpoint> Endpoints { get; set; } = endpoints;
        public IReadOnlyList<FastBootPort> Ports { get; set; } = [];
        public List<(string Key, ScriptedCommTransport Transport)> Opened { get; } = [];

        public DeviceMonitorService CreateMonitor() => new(new DeviceController([this], this, [this]), () => Ports);

        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
            => Task.FromResult(Endpoints);

        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
        {
            var transport = new ScriptedCommTransport();
            Opened.Add((endpoint.Address, transport));
            return Task.FromResult<IAsyncDisposable>(new OwnedDeviceTransport<ScriptedCommTransport>(transport));
        }

        public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
            => Task.FromResult<object>(new HisiSession(((OwnedDeviceTransport<ScriptedCommTransport>)transport).Value));
    }
}