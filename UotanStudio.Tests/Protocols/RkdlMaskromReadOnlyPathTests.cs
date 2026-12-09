using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;


namespace UotanStudio.Tests.Protocols;

public sealed class RkdlMaskromReadOnlyPathTests
{
    private const ushort RockchipVid = 0x2207;
    private const ushort MaskromProductId = 0x350B;
    private const ushort LoaderProductId = 0x350B;
    private const ushort MaskromBcdUsb = 0x0200;
    private const ushort LoaderBcdUsb = 0x0201;

    [Fact]
    public void ReadCapability_OnMaskromDevice_SendsTheInformationCommand()
    {
        var fake = new RecordingUsbSession(MaskromProductId, MaskromBcdUsb, capabilityFirstByte: 0x05);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        Assert.True(session.IsMaskromMode);
        Assert.False(session.IsRockusbMode);
        Assert.Throws<RkdlException>(() => session.ReadCapability());
        Assert.Equal(1, fake.WriteCalls);
    }

    [Fact]
    public void ReadStorage_OnMaskromDevice_RejectsBeforeAnyBulkWrite()
    {
        var fake = new RecordingUsbSession(MaskromProductId, MaskromBcdUsb, capabilityFirstByte: 0x05);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var error = Assert.Throws<RkdlException>(() => session.ReadStorageMask());

        Assert.Equal(RkdlError.NotSupported, error.ErrorCode);
        Assert.Equal(0, fake.WriteCalls);
    }

    [Fact]
    public void WriteLBA_OnMaskromDevice_ReadsGeometryButNeverWritesTheStorageCommand()
    {
        var fake = new RecordingUsbSession(MaskromProductId, MaskromBcdUsb, capabilityFirstByte: 0x05);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var error = Assert.Throws<RkdlException>(() => session.WriteLBA(0, new MemoryStream([0x01, 0x02, 0x03]), 3, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(RkdlError.TransferFailed, error.ErrorCode);
        Assert.Equal(1, fake.WriteCalls);
    }

    [Fact]
    public void EraseAllFlash_OnMaskromDevice_ReadsGeometryButNeverWritesTheEraseCommand()
    {
        var fake = new RecordingUsbSession(MaskromProductId, MaskromBcdUsb, capabilityFirstByte: 0x05);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var error = Assert.Throws<RkdlException>(() => session.EraseAllFlash(cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(RkdlError.TransferFailed, error.ErrorCode);
        Assert.Equal(1, fake.WriteCalls);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x01)]
    [InlineData(0x05)]
    public void GetCapabilities_OnMaskromDevice_ReportsUsbBulkIndependentOfStage(byte capabilityFirstByte)
    {
        ICommTransport transport = new UsbDeviceTransport(
            new RecordingUsbSession(MaskromProductId, MaskromBcdUsb, capabilityFirstByte));

        var capabilities = transport.GetCapabilities();

        Assert.False(capabilities.CarriesUtf8Text);
        Assert.True(capabilities.ShortReadIsMessageBoundary);
        Assert.True(capabilities.TimeoutMeansNoData);
        Assert.True(capabilities.ZeroReadMeansEof);
        Assert.True(capabilities.ReadCancellationIsCooperative);
        Assert.True(capabilities.SupportsZeroLengthWrite);
    }

    [Fact]
    public void ReadCapability_OnLoaderDevice_SendsTheInformationCommand()
    {
        var fake = new RecordingUsbSession(LoaderProductId, LoaderBcdUsb, capabilityFirstByte: 0x01);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        Assert.True(session.IsRockusbMode);
        Assert.False(session.IsMaskromMode);
        Assert.Throws<RkdlException>(() => session.ReadCapability());
        Assert.Equal(1, fake.WriteCalls);
    }

    private sealed class RecordingUsbSession(ushort productId, ushort? bcdUsb, byte capabilityFirstByte) : IUsbDeviceSession
    {
        public int WriteCalls { get; private set; }

        public int DefaultTimeoutMs => 1000;

        public bool ResetReenumeratesDevice => false;

        public UsbDeviceInfo DeviceInfo { get; } = new()
        {
            VendorId = RockchipVid,
            ProductId = productId,
            BcdUsb = bcdUsb,
            SerialNumber = "10000030",
            DevicePath = "test",
        };

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public void Dispose()
        {
        }

        public byte[] Read(int length) => new byte[length];

        public byte[] Read(int length, int timeoutMs) => new byte[length];

        public int ReadInto(byte[] buffer, int offset, int length) => Fill(buffer, offset, length);

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs) => Fill(buffer, offset, length);

        public int ReadInto(Span<byte> buffer, int timeoutMs)
        {
            buffer[0] = capabilityFirstByte;
            return buffer.Length;
        }

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => new(length, false, false);

        public long Write(byte[] data, int length) => Write(data, 0, length, DefaultTimeoutMs);

        public long Write(byte[] data, int length, int timeoutMs) => Write(data, 0, length, timeoutMs);

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            WriteCalls++;
            return length;
        }

        public void WriteZlp(int timeoutMs)
        {
        }

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
            => Fill(buffer, offset, length);

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting)
        {
        }

        public void SetConfiguration(byte configuration)
        {
        }

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => new(0, false, false);

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs) => length;

        public void Reset()
        {
        }

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(new byte[length]);

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Fill(buffer, offset, length));

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(new UsbReadResult(length, false, false));

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs, IProgress<long>? progress, CancellationToken cancellationToken = default)
            => Task.FromResult(new UsbReadResult(length, false, false));

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => WriteAsync(data, 0, length, timeoutMs, cancellationToken);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
        {
            WriteCalls++;
            return Task.FromResult<long>(length);
        }

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress, CancellationToken cancellationToken = default)
            => WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Fill(buffer, offset, length));

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(new UsbReadResult(0, false, false));

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult<long>(length);

        public Task ResetAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        private int Fill(byte[]? buffer, int offset, int length)
        {
            if (buffer is null)
            {
                return length;
            }

            if (length > 0)
            {
                buffer[offset] = capabilityFirstByte;
            }

            return length;
        }
    }
}