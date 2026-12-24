using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Fastboot payload transfer checks: the host follows the AOSP Linux fastboot semantics and never appends
/// a zero-length packet after a bulk OUT payload, including payloads ending on a maximum-size packet boundary.
/// <para>Fastboot 负载传输校验：宿主遵循 AOSP Linux fastboot 语义，在批量 OUT 负载之后绝不追加零长度包，
/// 包括以最大包边界结尾的负载。</para>
/// </summary>
public sealed class FastbootPayloadTerminationTests
{
    [Theory]
    [InlineData(8192, 512)]
    [InlineData(8192, 64)]
    [InlineData(513, 512)]
    [InlineData(513, 64)]
    public async Task DownloadData_Payload_DoesNotEmitZeroLengthPacket(int payloadLength, ushort maxPacketSize)
    {
        var ct = TestContext.Current.CancellationToken;
        var usb = new ScriptedUsbSession(maxPacketSize);
        using var session = new FastbootSession(new UsbDeviceTransport(usb), timeoutMs: 2000);

        var response = await Task.Run(
            () => session.DownloadData(new byte[payloadLength], cancellationToken: ct), ct);

        Assert.True(response.IsSuccess);
        Assert.Equal(payloadLength, usb.PayloadBytesWritten);
        Assert.Equal(0, usb.ZeroLengthPackets);
    }

    [Fact]
    public void GetVariable_WithBoundedTimeout_WhenDeviceIgnoresVariable_ResetsTransportAndReturnsEmpty()
    {
        var usb = new ScriptedUsbSession(512);
        using var session = new FastbootSession(new UsbDeviceTransport(usb), timeoutMs: 2000);

        var value = session.GetVariable("unlocked", useCache: false, timeoutMs: 50);

        Assert.Equal(string.Empty, value);
        Assert.Equal(1, usb.ResetCount);
    }

    [Fact]
    public void GetVariable_WithBoundedTimeout_WhenUsbResetReenumerates_DisconnectsWithoutResetting()
    {
        var usb = new ScriptedUsbSession(512, resetReenumeratesDevice: true);
        using var session = new FastbootSession(new UsbDeviceTransport(usb), timeoutMs: 2000);

        var value = session.GetVariable("unlocked", useCache: false, timeoutMs: 50);

        Assert.Equal(string.Empty, value);
        Assert.Equal(0, usb.ResetCount);
        Assert.False(session.IsConnected);
    }

    [Fact]
    public void SendCommand_ZeroByteWrite_WhenUsbResetReenumerates_FailsWithoutResetting()
    {
        var usb = new ScriptedUsbSession(512, resetReenumeratesDevice: true, refuseWrites: true);
        using var session = new FastbootSession(new UsbDeviceTransport(usb), timeoutMs: 50);

        var failure = Assert.Throws<FastbootException>(() => session.SendCommand("download:00000004"));

        Assert.Equal(0, usb.ResetCount);
        Assert.False(session.IsConnected);
        Assert.Contains("re-enumerate", failure.Message, StringComparison.Ordinal);
    }

    private sealed class ScriptedUsbSession : IUsbDeviceSession
    {
        private readonly Queue<byte[]> _replies = new();
        private readonly ushort _maxPacketSize;
        private readonly bool _resetReenumeratesDevice;
        private readonly bool _refuseWrites;
        private long _payloadLength;
        private long _payloadRemaining;

        public ScriptedUsbSession(ushort maxPacketSize, bool resetReenumeratesDevice = false, bool refuseWrites = false)
        {
            _maxPacketSize = maxPacketSize;
            _resetReenumeratesDevice = resetReenumeratesDevice;
            _refuseWrites = refuseWrites;
        }

        public int ZeroLengthPackets { get; private set; }

        public int ResetCount { get; private set; }

        public long PayloadBytesWritten { get; private set; }

        public int DefaultTimeoutMs => 2000;

        public bool ResetReenumeratesDevice => _resetReenumeratesDevice;

        public UsbDeviceInfo DeviceInfo => CreateDeviceInfo();

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs)
        {
            if (!_replies.TryDequeue(out var reply))
            {
                return 0;
            }

            var copied = Math.Min(length, reply.Length);
            reply.AsSpan(0, copied).CopyTo(buffer.AsSpan(offset));
            if (copied < reply.Length)
            {
                _replies.Enqueue(reply[copied..]);
            }

            return copied;
        }

        public int ReadInto(Span<byte> buffer, int timeoutMs) => throw new NotSupportedException();

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long Write(byte[] data, int length) => throw new NotSupportedException();

        public long Write(byte[] data, int length, int timeoutMs) => throw new NotSupportedException();

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            if (_refuseWrites)
            {
                return 0;
            }

            if (_payloadRemaining > 0)
            {
                var accepted = (int)Math.Min(_payloadRemaining, length);
                _payloadRemaining -= accepted;
                PayloadBytesWritten += accepted;
                if (_payloadRemaining == 0)
                {
                    _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
                }

                return length;
            }

            var command = Encoding.UTF8.GetString(data, offset, length);
            if (command == "getvar:max-download-size")
            {
                _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY0x100000"));
            }
            else if (command == "getvar:unlocked")
            {
            }
            else if (command.StartsWith("download:", StringComparison.Ordinal))
            {
                _payloadLength = Convert.ToInt64(command["download:".Length..], 16);
                _payloadRemaining = _payloadLength;
                _replies.Enqueue(Encoding.ASCII.GetBytes($"DATA{_payloadLength:x8}"));
            }
            else
            {
                _replies.Enqueue(Encoding.ASCII.GetBytes("FAILunexpected"));
            }

            return length;
        }

        public void WriteZlp(int timeoutMs)
        {
            ZeroLengthPackets++;
        }

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting) => throw new NotSupportedException();

        public void SetConfiguration(byte configuration) => throw new NotSupportedException();

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void Reset()
        {
            ResetCount++;
        }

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
            => Task.CompletedTask;

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public void Dispose()
        {
        }

        private UsbDeviceInfo CreateDeviceInfo() => new()
        {
            Interfaces =
            [
                new UsbInterfaceInfo
                {
                    InterfaceNumber = 0,
                    Class = 0xff,
                    SubClass = 0x42,
                    Protocol = 0x03,
                    Endpoints =
                    [
                        new UsbEndpointInfo { EndpointAddress = 0x01, Attributes = 0x02, MaxPacketSize = _maxPacketSize },
                        new UsbEndpointInfo { EndpointAddress = 0x81, Attributes = 0x02, MaxPacketSize = _maxPacketSize },
                    ],
                },
            ],
        };
    }
}