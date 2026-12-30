using System.IO.Ports;
using UotanStudio.Comm;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Fastboot.Transport;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Tcp;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using UotanStudio.Comm.Transports.Usb.Core;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class HisiUpdateDiscoveryTests
{
    [Fact]
    public void ProtocolId_HisiUpdate_IsRegisteredAcrossContractsAndRegistries()
    {
        Assert.Equal("hisi-update", ProtocolId.HisiUpdate.Value);
        Assert.True(ProtocolId.TryParse("HISI-UPDATE", out var parsed));
        Assert.Equal(ProtocolId.HisiUpdate, parsed);
        Assert.Equal(ProtocolId.HisiUpdate, ProtocolId.FromSessionKind(DeviceSessionKind.HisiUpdate));
        var factory = Assert.Single(DefaultDeviceSessionFactories.All,
            candidate => candidate.Kind == DeviceSessionKind.HisiUpdate);
        Assert.IsType<HisiUpdateDeviceSessionFactory>(factory);
        var policy = Assert.IsType<HisiUpdateBringUpPolicy>(
            DeviceBringUpPolicyRegistry.Default.Find(ProtocolId.HisiUpdate));
        Assert.Equal("hisi-update", policy.ProtocolToken);
        Assert.Equal(DeviceSessionKind.HisiUpdate, policy.SessionKind);
        Assert.True(policy.SupportsSerialTransport);
        Assert.Equal(9600, policy.BaudRate);
        Assert.Equal(Handshake.None, policy.FlowControl);
        Assert.False(policy.DtrEnable);
        Assert.True(DeviceBringUpPolicyRegistry.Default.SupportsSerialTransport(ProtocolId.HisiUpdate));
        Assert.Equal(0, new DeviceBringUpSignal
        {
            ProtocolToken = "hisi-update",
            Kind = DeviceArrivalKind.SerialPort,
            Address = "COM7"
        }.BaudRate);
        var adapter = new DeviceSessionLifecycleAdapter(new object(), new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = "endpoint",
            Protocol = "hisi-update"
        }, null);
        Assert.Equal(DeviceSessionKind.HisiUpdate, adapter.Kind);
    }

    [Fact]
    public void ClassifyInterface_UsbUpdateTriple_AnswersHisiUpdateWithoutPidGuessing()
    {
        Assert.Equal("hisi-update", UsbProtocolClassifier.ClassifyInterface(0xff, 0x13, 0x23));
        Assert.Equal("hisi-update", UsbProtocolClassifier.Classify(0x12D1, 0x107E, 0xff, 0x13, 0x23));
        Assert.Null(UsbProtocolClassifier.Classify(0x12D1, 0x107E, null, null, null));
        Assert.Null(UsbProtocolClassifier.ClassifyBootromId(0x12D1, 0x107E));
        Assert.Equal("adb", UsbProtocolClassifier.Classify(0x12D1, 0x107E, 0xff, 0x42, 0x01));
        Assert.Equal("hdc", UsbProtocolClassifier.Classify(0x12D1, 0x107E, 0xff, 0x50, 0x01));
    }

    [Fact]
    public async Task Classify_NonHuaweiVendorWithUsbUpdateTriple_IsNotClaimed()
    {
        Assert.Null(UsbProtocolClassifier.Classify(0x1234, 0x5678, 0xff, 0x13, 0x23));
        var update = BulkInterface(3, 0xff, 0x13, 0x23, 0x82, 0x02);
        var device = new UsbDeviceInfo
        {
            ApiName = "usb",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = "/dev/bus/usb/001/003",
            SerialNumber = "OTHER003",
            VendorId = 0x1234,
            ProductId = 0x5678,
            InterfaceClass = 0xff,
            InterfaceSubClass = 0x13,
            InterfaceProtocol = 0x23,
            InterfaceMetadataObserved = true,
            Interfaces = [update],
            EnumeratedInterfaces = [update]
        };
        device.DeviceKey = UsbDeviceIdentity.BuildKey(device);
        var source = new UsbDiscoverySource(new Kit([device]), UsbApiKind.Native, _ => false);

        var endpoints = await source.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(endpoints, endpoint => endpoint.Protocol == "hisi-update");
    }

    [Fact]
    public void Classify_CompositeWithAdbAndUsbUpdate_KeepsAdbPrimary()
    {
        var update = BulkInterface(3, 0xff, 0x13, 0x23, 0x82, 0x02);
        var adb = BulkInterface(1, 0xff, 0x42, 0x01, 0x81, 0x01);
        var declared = Composite([update, adb], adb);
        var undeclared = Composite([update, adb], null);
        var updateOnly = Composite([update], update);

        Assert.Equal("adb", UsbProtocolClassifier.Classify(declared));
        Assert.Equal("adb", UsbProtocolClassifier.Classify(undeclared));
        Assert.Equal("hisi-update", UsbProtocolClassifier.Classify(updateOnly));
    }

    [Fact]
    public async Task DiscoverAsync_CompositeDevice_ProjectsAdditionalHisiUpdateEndpoint()
    {
        var container = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        var update = BulkInterface(3, 0xff, 0x13, 0x23, 0x82, 0x02);
        var adb = BulkInterface(1, 0xff, 0x42, 0x01, 0x81, 0x01);
        var device = Composite([update, adb], adb, container);
        var source = new UsbDiscoverySource(new Kit([device]), UsbApiKind.Native, _ => false);

        var endpoints = await source.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, endpoints.Count);
        var primary = Assert.Single(endpoints, endpoint => endpoint.Protocol == "adb");
        var extra = Assert.Single(endpoints, endpoint => endpoint.Protocol == "hisi-update");
        Assert.NotEqual(primary.Address, extra.Address);
        var filter = Assert.IsType<UsbDeviceFilter>(UsbDeviceIdentity.TryParseKeyFilter(extra.Address));
        Assert.Equal((byte?)0xff, filter.InterfaceClass);
        Assert.Equal((byte?)0x13, filter.InterfaceSubClass);
        Assert.Equal((byte?)0x23, filter.InterfaceProtocol);
        Assert.Equal(device.DevicePath, filter.DevicePathEquals);
        Assert.Equal((ushort?)0x12D1, filter.VendorId);
        Assert.Equal((ushort?)0x107E, filter.ProductId);
        var usbInfo = Assert.IsType<UsbDeviceInfo>(extra.UsbInfo);
        Assert.Equal((byte?)0xff, usbInfo.InterfaceClass);
        Assert.Equal((byte?)0x13, usbInfo.InterfaceSubClass);
        Assert.Equal((byte?)0x23, usbInfo.InterfaceProtocol);
        Assert.True(usbInfo.InterfaceMetadataObserved);
        Assert.Equal(device.DevicePath, usbInfo.DevicePath);
        Assert.Equal(device.ContainerId, usbInfo.ContainerId);
        Assert.Equal(device.SerialNumber, usbInfo.SerialNumber);
        Assert.Contains(usbInfo.Interfaces, iface => iface.InterfaceNumber == update.InterfaceNumber &&
            iface.Class == 0xff && iface.SubClass == 0x13 && iface.Protocol == 0x23);
        var primaryInfo = Assert.IsType<UsbDeviceInfo>(primary.UsbInfo);
        Assert.Equal(PhysicalDeviceIdentity.From(primaryInfo)!.Key, PhysicalDeviceIdentity.From(usbInfo)!.Key);
        var details = Assert.IsType<UsbEndpointDetails>(extra.Usb);
        Assert.Equal((byte?)0xff, details.InterfaceClass);
        Assert.Equal((byte?)0x13, details.InterfaceSubClass);
        Assert.Equal((byte?)0x23, details.InterfaceProtocol);
    }

    [Fact]
    public async Task DiscoverAsync_UsbUpdateOnlyDevice_DoesNotDuplicateEndpoint()
    {
        var update = BulkInterface(3, 0xff, 0x13, 0x23, 0x82, 0x02);
        var device = Composite([update], update);
        var source = new UsbDiscoverySource(new Kit([device]), UsbApiKind.Native, _ => false);

        var endpoint = Assert.Single(await source.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.Equal("hisi-update", endpoint.Protocol);
        Assert.Equal(device.DeviceKey, endpoint.Address);
    }

    [Fact]
    public async Task DiscoverAsync_EnumeratedInterfacesOnly_StillProjectsUsbUpdateEndpoint()
    {
        var update = BulkInterface(3, 0xff, 0x13, 0x23, 0x82, 0x02);
        var adb = BulkInterface(1, 0xff, 0x42, 0x01, 0x81, 0x01);
        var device = new UsbDeviceInfo
        {
            ApiName = "usb",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = "/dev/bus/usb/001/009",
            SerialNumber = "SER009",
            VendorId = 0x12D1,
            ProductId = 0x107E,
            InterfaceClass = 0xff,
            InterfaceSubClass = 0x42,
            InterfaceProtocol = 0x01,
            InterfaceMetadataObserved = true,
            Interfaces = [adb],
            EnumeratedInterfaces = [adb, update]
        };
        device.DeviceKey = UsbDeviceIdentity.BuildKey(device);
        var source = new UsbDiscoverySource(new Kit([device]), UsbApiKind.Native, _ => false);

        var endpoints = await source.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, endpoints.Count);
        Assert.Single(endpoints, endpoint => endpoint.Protocol == "hisi-update");
        Assert.Single(endpoints, endpoint => endpoint.Protocol == "adb");
    }

    [Theory]
    [InlineData(@"USB\COMPAT_VID_12d1&Class_ff&SubClass_13&Prot_23")]
    [InlineData(@"USB\VID_12D1&SubClass_13&Prot_23")]
    public void FastBootPortEnumerator_CompatibleIdTriple_RecognizesDbAdapterAsUsbUpdate(string compatibleId)
    {
        var properties = PnpRecord(compatibleId);

        Assert.True(FastBootPortEnumerator.TryClassifyPort(properties, out var classification));

        Assert.Equal("hisi-update", classification.Protocol);
        Assert.Equal((ushort)0x12D1, classification.VendorId);
        Assert.Equal((ushort)0x107E, classification.ProductId);
        Assert.Equal((byte?)0xff, classification.InterfaceClass);
        Assert.Equal((byte?)0x13, classification.InterfaceSubClass);
        Assert.Equal((byte?)0x23, classification.InterfaceProtocol);
    }

    [Fact]
    public void FastBootPortEnumerator_NoInterfaceTriple_DoesNotGuessFromProductId()
    {
        var properties = PnpRecord();

        Assert.False(FastBootPortEnumerator.TryClassifyPort(properties, out _));
    }

    [Fact]
    public void FastBootPortEnumerator_AdbTripleOnDbAdapterPid_StaysAdb()
    {
        var properties = PnpRecord(@"USB\COMPAT_VID_12d1&Class_ff&SubClass_42&Prot_01");

        Assert.True(FastBootPortEnumerator.TryClassifyPort(properties, out var classification));

        Assert.Equal("adb", classification.Protocol);
    }

    [Fact]
    public void FastBootPortEnumerator_KnownBootPortWithoutTriple_StillClassifiesByVidPid()
    {
        var properties = new UsbDevNodeRawRecord
        {
            InstanceId = @"USB\VID_0E8D&PID_2000\10000030",
            HardwareIds = [@"USB\VID_0E8D&PID_2000"]
        };

        Assert.True(FastBootPortEnumerator.TryClassifyPort(properties, out var classification));

        Assert.Equal("mtk", classification.Protocol);
        Assert.Null(classification.InterfaceClass);
    }

    [Fact]
    public void Policy_ValidateArrival_RequiresExactBaudAndHuaweiVendor()
    {
        var policy = new HisiUpdateBringUpPolicy();
        var usb = new UsbEndpointDetails(UsbApiKind.Native, "path", 0x12D1, 0x107E, 0xff, 0x13, 0x23);

        policy.ValidateArrival(null, 9600);
        policy.ValidateArrival(usb, 9600);

        Assert.Throws<NotSupportedException>(() => policy.ValidateArrival(null, 115200));
        Assert.Throws<NotSupportedException>(() => policy.ValidateArrival(usb with { VendorId = 0x1234 }, 9600));
    }

    [Fact]
    public async Task Factory_ValidUsbUpdateInterface_CreatesUsbUpdateSession()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice();
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(
            new UsbDeviceSession("test", UsbApiKind.Native, device));
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = "test-key",
            Protocol = "hisi-update",
            Usb = new UsbEndpointDetails(UsbApiKind.Native, "test-device", 0x12D1, 0x107E, 0xff, 0x13, 0x23)
        };

        var created = await new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, transport, token);

        using var session = Assert.IsType<HisiUpdateSession>(created);
        Assert.Equal(HisiUpdateSessionState.Created, session.State);
    }

    [Fact]
    public async Task Factory_TwoUsbUpdateInterfaces_IsRejectedAsAmbiguous()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice(interfaces:
        [
            BulkInterface(1, 0xff, 0x13, 0x23, 0x81, 0x01),
            BulkInterface(2, 0xff, 0x13, 0x23, 0x82, 0x02)
        ]);
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(
            new UsbDeviceSession("test", UsbApiKind.Native, device));
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = "test-key",
            Protocol = "hisi-update"
        };

        await Assert.ThrowsAsync<IOException>(() =>
            new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, transport, token));
    }

    [Fact]
    public async Task Factory_UsbUpdateInterfaceWithoutBulkPair_IsRejected()
    {
        var token = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice(interfaces:
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 3, Class = 0xff, SubClass = 0x13, Protocol = 0x23,
                Endpoints = [new UsbEndpointInfo { EndpointAddress = 0x81, Attributes = 2 }]
            }
        ]);
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(
            new UsbDeviceSession("test", UsbApiKind.Native, device));
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = "test-key",
            Protocol = "hisi-update"
        };

        await Assert.ThrowsAsync<IOException>(() =>
            new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, transport, token));
    }

    [Fact]
    public async Task Factory_WrongInterfaceOrVendor_IsRejected()
    {
        var token = TestContext.Current.CancellationToken;
        var wrongInterface = new FakeUsbDevice(interfaces: [BulkInterface(1, 0xff, 0x42, 0x01, 0x81, 0x01)]);
        await using var interfaceTransport = new OwnedDeviceTransport<IUsbDeviceSession>(
            new UsbDeviceSession("test", UsbApiKind.Native, wrongInterface));
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Native",
            Address = "test-key",
            Protocol = "hisi-update"
        };

        await Assert.ThrowsAsync<IOException>(() =>
            new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, interfaceTransport, token));

        var wrongVendor = new FakeUsbDevice(vendorId: 0x1234);
        await using var vendorTransport = new OwnedDeviceTransport<IUsbDeviceSession>(
            new UsbDeviceSession("test", UsbApiKind.Native, wrongVendor));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, vendorTransport, token));
    }

    [Fact]
    public async Task Factory_SerialTransport_Requires9600Baud()
    {
        var token = TestContext.Current.CancellationToken;
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = "Serial",
            Address = "COM7",
            Protocol = "hisi-update",
            Route = "direct-usb"
        };
        var acceptedSerial = new SerialTransport("COM7", 9600, Parity.None, 8, StopBits.One, Handshake.None);
        await using (var acceptedTransport = new OwnedDeviceTransport<SerialTransport>(acceptedSerial))
        {
            var created = await new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, acceptedTransport, token);
            using var session = Assert.IsType<HisiUpdateSession>(created);
            Assert.Equal(HisiUpdateSessionState.Created, session.State);
        }

        var rejectedSerial = new SerialTransport("COM7", 115200, Parity.None, 8, StopBits.One, Handshake.None);
        await using var rejectedTransport = new OwnedDeviceTransport<SerialTransport>(rejectedSerial);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            new HisiUpdateDeviceSessionFactory().CreateAsync(endpoint, rejectedTransport, token));
    }

    private static UsbDeviceInfo Composite(IReadOnlyList<UsbInterfaceInfo> interfaces, UsbInterfaceInfo? declared,
        Guid? container = null)
    {
        var device = new UsbDeviceInfo
        {
            ApiName = "usb",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = "/dev/bus/usb/001/002",
            SerialNumber = "SER123",
            ContainerId = container,
            VendorId = 0x12D1,
            ProductId = 0x107E,
            InterfaceClass = declared?.Class,
            InterfaceSubClass = declared?.SubClass,
            InterfaceProtocol = declared?.Protocol,
            InterfaceMetadataObserved = true,
            Interfaces = interfaces,
            EnumeratedInterfaces = interfaces
        };
        device.DeviceKey = UsbDeviceIdentity.BuildKey(device);
        return device;
    }

    private static UsbInterfaceInfo BulkInterface(byte number, byte cls, byte sub, byte proto, byte inAddress,
        byte outAddress) => new()
        {
            InterfaceNumber = number,
            Class = cls,
            SubClass = sub,
            Protocol = proto,
            Endpoints =
        [
            new UsbEndpointInfo { EndpointAddress = inAddress, Attributes = 2 },
            new UsbEndpointInfo { EndpointAddress = outAddress, Attributes = 2 }
        ]
        };

    private static UsbDevNodeRawRecord PnpRecord(params string[] compatibleIds) => new()
    {
        InstanceId = @"USB\VID_12D1&PID_107E&MI_02\5&1234&0&0002",
        DeviceDescription = "DBAdapter Reserved Interface",
        HardwareIds = [@"USB\VID_12D1&PID_107E&MI_02", @"USB\VID_12D1&PID_107E"],
        CompatibleIds = compatibleIds
    };

    private sealed class Kit(IReadOnlyList<UsbDeviceInfo> devices) : ICommKit
    {
        public IReadOnlyList<string> GetAvailableUsbApis() => [];
        public IReadOnlyList<UsbApiCapabilities> GetAvailableUsbApiCapabilities() => [];
        public IReadOnlyList<UsbDeviceInfo> EnumerateUsbDevices(UsbApiKind apiKind = UsbApiKind.Auto,
            UsbDeviceFilter? filter = null) => devices;
        public Task<IReadOnlyList<UsbDeviceInfo>> EnumerateUsbDevicesAsync(UsbApiKind apiKind = UsbApiKind.Auto,
            UsbDeviceFilter? filter = null, CancellationToken cancellationToken = default) => Task.FromResult(devices);
        public void ResetUsbEnumerationCache() { }
        public IDisposable MonitorUsbDevices(Action<IReadOnlyList<UsbDeviceChange>> onChanged,
            UsbApiKind apiKind = UsbApiKind.Auto, UsbDeviceFilter? filter = null, TimeSpan? pollInterval = null,
            bool fireInitialSnapshot = false, Action<Exception>? onError = null) => throw new NotSupportedException();
        public UsbSessionCollection OpenUsbDeviceSessions(UsbApiKind apiKind = UsbApiKind.Auto,
            UsbDeviceFilter? filter = null) => throw new NotSupportedException();
        public IUsbDeviceSession? OpenUsbDeviceSession(UsbApiKind apiKind = UsbApiKind.Auto,
            UsbDeviceFilter? filter = null) => throw new NotSupportedException();
        public IUsbDeviceSession? OpenUsbDeviceSession(UsbApiKind apiKind, UsbDeviceFilter? filter,
            UsbSessionOptions? options) => throw new NotSupportedException();
        public IUsbDeviceSession? OpenUsbDeviceSessionByKey(string deviceKey, UsbApiKind apiKind = UsbApiKind.Auto)
            => throw new NotSupportedException();
        public Task<bool> WaitForDeviceAppearAsync(UsbApiKind apiKind = UsbApiKind.Auto, UsbDeviceFilter? filter = null,
            TimeSpan? timeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> WaitForDeviceDisappearAsync(UsbApiKind apiKind = UsbApiKind.Auto,
            UsbDeviceFilter? filter = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<bool> WaitForModeSwitchAsync(UsbDeviceFilter? removedFilter, UsbDeviceFilter? appearedFilter,
            UsbApiKind apiKind = UsbApiKind.Auto, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool RegisterUsbApi(string apiName, Func<IUsbApiProvider> providerFactory) => false;
        public IReadOnlyList<string> GetAvailableSerialPorts() => [];
        public SerialTransport CreateSerialTransport(string portName, int baudRate = 3000000)
            => throw new NotSupportedException();
        public AdbTcpTransport CreateAdbTcpTransport(string host, int port = 5555, int connectTimeoutMs = 5000)
            => throw new NotSupportedException();
        public FastbootTcpTransport CreateFastbootTcpTransport(string host, int port = 5554,
            int connectTimeoutMs = 30000) => throw new NotSupportedException();
        public FastbootUdpTransport CreateFastbootUdpTransport(string host, int port = 5554,
            int timeoutMs = FastbootUdpTransport.DefaultAttemptTimeoutMs,
            int maxTransmissionAttempts = FastbootUdpTransport.DefaultTransmissionAttempts)
            => throw new NotSupportedException();
    }

    private sealed class FakeUsbDevice : UsbDevice
    {
        private readonly byte _endpointIn;
        private readonly byte _endpointOut;

        public FakeUsbDevice(ushort vendorId = 0x12D1, ushort productId = 0x107E,
            IReadOnlyList<UsbInterfaceInfo>? interfaces = null, byte endpointIn = 0x81, byte endpointOut = 0x01)
        {
            VendorId = vendorId;
            ProductId = productId;
            DevicePath = "test-device";
            SerialNumber = "SERIAL";
            InterfaceMetadataObserved = true;
            Interfaces = interfaces ?? [BulkInterface(3, 0xff, 0x13, 0x23, endpointIn, endpointOut)];
            InterfaceClass = Interfaces[0].Class;
            InterfaceSubClass = Interfaces[0].SubClass;
            InterfaceProtocol = Interfaces[0].Protocol;
            _endpointIn = endpointIn;
            _endpointOut = endpointOut;
        }

        public override byte EndpointIn => _endpointIn;
        public override byte EndpointOut => _endpointOut;
        protected override string BackendName => "test";
        protected override bool IsOpen => true;

        protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
            => UsbChunkResult.Fatal(1);
        protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
            => UsbChunkResult.Fatal(1);
        public override int CreateHandle() => 0;
        public override int GetSerialNumber() => 0;
        public override void Reset() => throw new NotSupportedException();
        public override byte[] Read(int length) => throw new NotSupportedException();
        public override long Write(byte[] data, int length) => throw new NotSupportedException();
        public override void Dispose() { }
    }
}