using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;


namespace UotanStudio.Tests.Protocols;

public sealed class TransportCapabilitiesProjectionTests
{
    [Fact]
    public void GetCapabilities_UsbDeviceTransport_ReportsPacketBinaryAndTimeoutSemantics()
    {
        ICommTransport transport = new UsbDeviceTransport(new CapabilityProbeUsbSession());

        var capabilities = transport.GetCapabilities();

        Assert.False(capabilities.CarriesUtf8Text);
        Assert.True(capabilities.ShortReadIsMessageBoundary);
        Assert.True(capabilities.TimeoutMeansNoData);
        Assert.True(capabilities.ZeroReadMeansEof);
        Assert.True(capabilities.ReadCancellationIsCooperative);
        Assert.True(capabilities.SupportsZeroLengthWrite);
        Assert.True(transport.TryGetUsbSession(out var session));
        Assert.IsType<CapabilityProbeUsbSession>(session);
    }

    [Fact]
    public void GetCapabilities_UnannotatedTransport_ReportsAllUnknown()
    {
        ICommTransport transport = new PlainTransport();

        var capabilities = transport.GetCapabilities();

        Assert.Equal(TransportCapabilities.Unknown, capabilities);
        Assert.False(capabilities.ShortReadIsMessageBoundary);
        Assert.False(capabilities.TimeoutMeansNoData);
        Assert.False(capabilities.ZeroReadMeansEof);
        Assert.False(capabilities.ReadCancellationIsCooperative);
        Assert.False(transport.TryGetUsbSession(out var session));
        Assert.Null(session);
    }

    [Fact]
    public async Task TryGetUsbSession_WithholdingWrapper_IsNotMistakenForUsbCapability()
    {
        var inner = new UsbDeviceTransport(new CapabilityProbeUsbSession());
        ICommTransport wrapper = new WithholdingTransport(inner);

        Assert.False(wrapper.TryGetUsbSession(out var session));
        Assert.Null(session);
        using var rkdl = new RkdlSession(wrapper);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            rkdl.DownloadBootLoader471([0x01], TestContext.Current.CancellationToken));
    }

    private sealed class PlainTransport : ICommTransport
    {
        public bool IsConnected => false;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs) => 0;

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(0);

        public long Write(byte[] data, int offset, int length, int timeoutMs) => 0;

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(0L);

        public Stream GetStream() => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    private sealed class WithholdingTransport(ICommTransport inner) : ICommTransport
    {
        public bool IsConnected => inner.IsConnected;

        public void Connect() => inner.Connect();

        public void Disconnect() => inner.Disconnect();

        public void Reset() => inner.Reset();

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
            => inner.Read(buffer, offset, length, timeoutMs);

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, offset, length, timeoutMs, cancellationToken);

        public long Write(byte[] data, int offset, int length, int timeoutMs)
            => inner.Write(data, offset, length, timeoutMs);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => inner.WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public Stream GetStream() => inner.GetStream();

        public void Dispose() => inner.Dispose();
    }

    private sealed class CapabilityProbeUsbSession : IUsbDeviceSession
    {
        public int DefaultTimeoutMs => 5000;

        public bool ResetReenumeratesDevice => false;

        public UsbDeviceInfo DeviceInfo => new();

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(Span<byte> buffer, int timeoutMs) => throw new NotSupportedException();

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long Write(byte[] data, int length) => throw new NotSupportedException();

        public long Write(byte[] data, int length, int timeoutMs) => throw new NotSupportedException();

        public long Write(byte[] data, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public void WriteZlp(int timeoutMs) => throw new NotSupportedException();

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting) => throw new NotSupportedException();

        public void SetConfiguration(byte configuration) => throw new NotSupportedException();

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void Reset() => throw new NotSupportedException();

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs, IProgress<long>? progress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ResetAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}