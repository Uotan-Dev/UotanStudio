using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend;
using UotanStudio.Comm.Transports.Usb.Core;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class HarmonyFastbootTests
{
    [Theory]
    [InlineData((ushort)0x1100, "Huawei HarmonyOS fastboot (rescue mode)")]
    [InlineData((ushort)0x1101, "Huawei HarmonyOS fastboot")]
    public void Classify_KnownHarmonyFastboot_VendorSpecificInterface_ReturnsFastboot(ushort productId, string profileName)
    {
        using var session = new UsbDeviceSession("test", UsbApiKind.Native, new FakeUsbDevice(productId));
        var info = session.DeviceInfo;
        Assert.Equal("fastboot", UsbProtocolClassifier.Classify(info));
        Assert.Equal("fastboot", UsbProtocolClassifier.Classify(0x12D1, productId, 0xff, 0xff, 0x00));
        Assert.Equal(profileName, FastbootDeviceProfiles.Find(0x12D1, productId)!.Name);
    }

    [Fact]
    public void Classify_UnknownVendorWithVendorSpecificInterface_StaysUnclassified()
    {
        Assert.Null(UsbProtocolClassifier.Classify(0x1234, 0x5678, 0xff, 0xff, 0x00));
        Assert.Null(UsbProtocolClassifier.Classify(0x12D1, 0x1102, 0xff, 0xff, 0x00));
    }

    [Theory]
    [InlineData((ushort)0x1101, (byte)0xff, (byte)0x50, (byte)0x01, "hdc")]
    [InlineData((ushort)0x1100, (byte)0xff, (byte)0x42, (byte)0x03, "fastboot")]
    public void Classify_StandardInterface_TakesPriorityOverKnownProfile(ushort productId, byte cls, byte sub,
        byte proto, string expected)
    {
        using var session = new UsbDeviceSession("test", UsbApiKind.Native, new FakeUsbDevice(productId, cls: cls, sub: sub, proto: proto));
        var info = session.DeviceInfo;
        Assert.Equal(expected, UsbProtocolClassifier.Classify(info));
        Assert.Equal(expected, UsbProtocolClassifier.Classify(0x12D1, productId, cls, sub, proto));
    }

    [Fact]
    public async Task Factory_KnownHarmonyFastboot_NonStandardInterface_CreatesFastbootSession()
    {
        var ct = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice(0x1100);
        var session = new UsbDeviceSession("test", UsbApiKind.Native, device);
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(session);
        var endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = "exact-key",
            Protocol = "fastboot",
        };

        var created = await new FastbootDeviceSessionFactory().CreateAsync(endpoint, transport, ct);

        using var fastboot = Assert.IsType<FastbootSession>(created);
    }

    [Fact]
    public async Task Factory_UnknownVendorWithVendorSpecificInterface_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice(0x1100, vendorId: 0x1234, productIdOverride: 0x5678);
        var session = new UsbDeviceSession("test", UsbApiKind.Native, device);
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(session);
        var endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = "exact-key",
            Protocol = "fastboot",
        };

        await Assert.ThrowsAsync<IOException>(() =>
            new FastbootDeviceSessionFactory().CreateAsync(endpoint, transport, ct));
    }

    [Fact]
    public async Task Factory_KnownHarmonyFastbootWithoutBulkPair_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var device = new FakeUsbDevice(0x1100, endpointIn: 0, endpointOut: 0);
        var session = new UsbDeviceSession("test", UsbApiKind.Native, device);
        await using var transport = new OwnedDeviceTransport<IUsbDeviceSession>(session);
        var endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = "exact-key",
            Protocol = "fastboot",
        };

        await Assert.ThrowsAsync<IOException>(() =>
            new FastbootDeviceSessionFactory().CreateAsync(endpoint, transport, ct));
    }

    private sealed class FakeUsbDevice : UsbDevice
    {
        private readonly byte _endpointIn;
        private readonly byte _endpointOut;

        public FakeUsbDevice(ushort productId, ushort vendorId = 0x12D1, ushort? productIdOverride = null,
            byte endpointIn = 0x81, byte endpointOut = 0x01, byte cls = 0xff, byte sub = 0xff, byte proto = 0x00)
        {
            VendorId = vendorId;
            ProductId = productIdOverride ?? productId;
            DevicePath = "test-device";
            InterfaceClass = cls;
            InterfaceSubClass = sub;
            InterfaceProtocol = proto;
            InterfaceMetadataObserved = true;
            Interfaces =
            [
                new UsbInterfaceInfo
                {
                    InterfaceNumber = 0,
                    Class = cls,
                    SubClass = sub,
                    Protocol = proto,
                    Endpoints =
                    [
                        new UsbEndpointInfo { EndpointAddress = endpointIn, Attributes = 2, MaxPacketSize = 1024 },
                        new UsbEndpointInfo { EndpointAddress = endpointOut, Attributes = 2, MaxPacketSize = 1024 }
                    ]
                }
            ];
            _endpointIn = endpointIn;
            _endpointOut = endpointOut;
        }

        public override byte EndpointIn => _endpointIn;
        public override byte EndpointOut => _endpointOut;
        protected override string BackendName => "test";
        protected override bool IsOpen => true;

        protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs) => UsbChunkResult.Fatal(1);
        protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs) => UsbChunkResult.Fatal(1);
        public override int CreateHandle() => 0;
        public override int GetSerialNumber() => 0;
        public override void Reset() => throw new NotSupportedException();
        public override byte[] Read(int length) => throw new NotSupportedException();
        public override long Write(byte[] data, int length) => throw new NotSupportedException();
        public override void Dispose() { }
    }
}