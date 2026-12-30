using System.IO.Ports;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Hisi;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend;
using UotanStudio.Comm.Transports.Usb.Core;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class HisiRouteTests
{
    [Fact]
    public void Registry_VcomPort_SelectsOnlyKirinLinePolicy()
    {
        var protocol = UsbProtocolClassifier.ClassifyBootromId(0x12D1, 0x3609);
        Assert.Equal(ProtocolId.Hisi, protocol);
        Assert.Equal(ProtocolId.FromSessionKind(DeviceSessionKind.Hisi), ProtocolId.Parse("HISI"));
        var policy = Assert.IsType<HisiBringUpPolicy>(DeviceBringUpPolicyRegistry.Default.Find(protocol));
        Assert.Equal(DeviceSessionKind.Hisi, policy.SessionKind);
        Assert.True(policy.SupportsSerialTransport);
        Assert.Equal(115200, policy.BaudRate);
        var windows = new HisiBringUpPolicy(() => false);
        Assert.True(windows.DtrEnable);
        Assert.Equal(Handshake.RequestToSend, windows.FlowControl);
        var linux = new HisiBringUpPolicy(() => true);
        Assert.False(linux.DtrEnable);
        Assert.Equal(Handshake.None, linux.FlowControl);
        var usb = new UsbEndpointDetails(UsbApiKind.Native, "device", 0x12D1, 0x3609, null, null, null);
        policy.ValidateArrival(usb, 115200);
        Assert.Throws<NotSupportedException>(() => policy.ValidateArrival(usb with { ProductId = 0x107E }, 115200));
        Assert.Throws<NotSupportedException>(() => policy.ValidateArrival(usb, 9600));
    }

    [Fact]
    public void Policy_LinuxInjected_SkipsModemLineRequestsWhileWindowsKeepsThem()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new Link();
        using var session = new UsbDeviceSession("test", UsbApiKind.Native, device);

        var linux = new HisiBringUpPolicy(() => true);
        linux.PrepareUsb(session, 4, token);
        Assert.Empty(device.Controls);

        var windows = new HisiBringUpPolicy(() => false);
        windows.PrepareUsb(session, 4, token);
        Assert.Equal(2, device.Controls.Count);
        Assert.Equal((0x21, 0x20, 0, 4, 7), device.Controls[0]);
        Assert.Equal((0x21, 0x22, 3, 4, 0), device.Controls[1]);
        Assert.Equal(new byte[] { 0x00, 0xC2, 0x01, 0, 0, 0, 8 }, device.Coding);
    }

    [Fact]
    public async Task TryOpenAsync_PolicyDeclaredBaud_UsedWhenSpeedUnset()
    {
        var token = TestContext.Current.CancellationToken;
        var policy = new HisiUpdateBringUpPolicy();
        SerialTransport? opened = null;

        using var lease = await DownloadSerialPortLease.TryOpenAsync("COM7", token, 0, policy,
            connect: port => opened = port);

        Assert.NotNull(lease);
        Assert.Same(lease, opened);
        Assert.Equal(9600, lease!.BaudRate);
    }

    [Fact]
    public void ObservePorts_ReusedName_ReportsRemovalBeforeNewArrival()
    {
        var seen = new List<string>();
        using var watcher = new BootPortWatcher(name => seen.Add("+" + name), null, name => seen.Add("-" + name));
        watcher.ObservePorts(["COM7", "COM9"], name => name == "COM7");
        watcher.ObservePorts(["com7", "COM9"], _ => true);
        watcher.ObservePorts(["COM9"], _ => true);
        watcher.ObservePorts(["COM7", "COM9"], _ => true);
        Assert.Equal(["+COM7", "-COM7", "+COM7"], seen);
    }

    [Fact]
    public async Task OpenAsync_ConfirmedImage_ConfiguresObservedInterfaceOnlyAfterValidation()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new Link();
        await using var controller = new DeviceController([device], device,
            [new HisiDeviceSessionFactory(new HisiBringUpPolicy(() => false))]);
        var snapshot = await controller.RefreshAsync(token);
        var id = Assert.Single(snapshot.Endpoints).Id;
        await using (var lease = await controller.OpenAsync(snapshot, id, DeviceSessionKind.Hisi, token))
        {
            var session = Assert.IsType<HisiSession>(lease.Session);
            Assert.Equal(DeviceSessionKind.Hisi, lease.SessionView!.Kind);
            Assert.Empty(device.Controls);
            Assert.Equal(0, device.Writes);
            await Assert.ThrowsAsync<DeviceEndpointBusyException>(() => controller.OpenAsync(snapshot, id, DeviceSessionKind.Hisi, token));
            byte[] data = [1, 2, 3];
            using var image = new MemoryStream(data);
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.DownloadImageAsync(HisiImageTarget.HiKey960Xloader,
                image, data.Length, Sha256.ComputeHash(data), false, cancellationToken: token));
            Assert.Empty(device.Controls);
            await session.DownloadImageAsync(HisiImageTarget.HiKey960Xloader, image, data.Length, Sha256.ComputeHash(data), true, cancellationToken: token);
            Assert.Equal(2, device.Controls.Count);
            Assert.Equal((0x21, 0x20, 0, 4, 7), device.Controls[0]);
            Assert.Equal((0x21, 0x22, 3, 4, 0), device.Controls[1]);
            Assert.Equal(new byte[] { 0x00, 0xC2, 0x01, 0, 0, 0, 8 }, device.Coding);
            Assert.Equal(3, device.Writes);
        }

        Assert.Equal(1, device.Disposals);
    }

    [Fact]
    public async Task OpenAsync_AmbiguousInterface_ReleasesReservationWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new Link();
        var iface = Assert.Single(device.Interfaces);
        device.Interfaces = [iface, new UsbInterfaceInfo { InterfaceNumber = 5, Endpoints = iface.Endpoints }];
        await using var controller = new DeviceController([device], device,
            [new HisiDeviceSessionFactory(new HisiBringUpPolicy(() => false))]);
        var snapshot = await controller.RefreshAsync(token);
        var id = Assert.Single(snapshot.Endpoints).Id;
        await Assert.ThrowsAsync<NotSupportedException>(() => controller.OpenAsync(snapshot, id, DeviceSessionKind.Hisi, token));
        Assert.Equal(1, device.Disposals);
        device.Interfaces = [iface];
        await using var lease = await controller.OpenAsync(snapshot, id, DeviceSessionKind.Hisi, token);
        Assert.IsType<HisiSession>(lease.Session);
        Assert.Empty(device.Controls);
        Assert.Equal(0, device.Writes);
    }

    [Fact]
    public async Task DownloadImageAsync_ShortLineCoding_StopsBeforeAnyBulkWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new Link { ShortControl = true };
        await using var controller = new DeviceController([device], device,
            [new HisiDeviceSessionFactory(new HisiBringUpPolicy(() => false))]);
        var snapshot = await controller.RefreshAsync(token);
        await using var lease = await controller.OpenAsync(snapshot, Assert.Single(snapshot.Endpoints).Id, DeviceSessionKind.Hisi, token);
        var session = Assert.IsType<HisiSession>(lease.Session);
        byte[] data = [1];
        using var image = new MemoryStream(data);
        await Assert.ThrowsAsync<IOException>(() => session.DownloadImageAsync(HisiImageTarget.HiKey960Xloader, image,
            data.Length, Sha256.ComputeHash(data), true, cancellationToken: token));
        Assert.Single(device.Controls);
        Assert.Equal(0, device.Writes);
    }

    private sealed class Link : UsbDevice, IDeviceDiscoverySource, IDeviceTransportOpener
    {
        public Link()
        {
            VendorId = 0x12D1;
            ProductId = 0x3609;
            DevicePath = "mock-vcom";
            Interfaces = [new UsbInterfaceInfo
            {
                InterfaceNumber = 4,
                Endpoints = [new UsbEndpointInfo { EndpointAddress = 0x82, Attributes = 2 },
                    new UsbEndpointInfo { EndpointAddress = 0x01, Attributes = 2 }]
            }];
        }

        public string Name => "vcom-test";
        public bool ShortControl { get; init; }
        public int Writes { get; private set; }
        public int Disposals { get; private set; }
        public byte[]? Coding { get; private set; }
        public List<(int, int, int, int, int)> Controls { get; } = [];
        public override byte EndpointIn => 0x82;
        public override byte EndpointOut => 1;
        protected override string BackendName => Name;
        protected override bool IsOpen => true;

        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DeviceEndpoint>>([new DeviceEndpoint
            {
                Source = Name, Transport = "Native", Address = DevicePath, Protocol = "hisi",
                Usb = new(UsbApiKind.Native, DevicePath, VendorId, ProductId, null, null, null)
            }]);

        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
            => Task.FromResult<IAsyncDisposable>(new OwnedDeviceTransport<IUsbDeviceSession>(new UsbDeviceSession(Name, UsbApiKind.Native, this)));

        public override int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
        {
            Controls.Add((setupPacket.RequestType, setupPacket.Request, setupPacket.Value, setupPacket.Index, length));
            if (length > 0)
            {
                Coding = buffer!.AsSpan(offset, length).ToArray();
            }

            return ShortControl ? length - 1 : length;
        }

        protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
        {
            Marshal.WriteByte(buffer, 0xAA);
            return UsbChunkResult.Success(1);
        }

        protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
        {
            Writes++;
            return UsbChunkResult.Success(length);
        }

        public override void Dispose() => Disposals++;
        public override int CreateHandle() => throw new NotSupportedException();
        public override int GetSerialNumber() => throw new NotSupportedException();
        public override void Reset() => throw new NotSupportedException();
        public override byte[] Read(int length) => throw new NotSupportedException();
        public override long Write(byte[] data, int length) => throw new NotSupportedException();
    }
}