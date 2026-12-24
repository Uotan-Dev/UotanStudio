using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Vendor parity checks for the ADB wire protocol against the AOSP host behavior: sync-path checksums,
/// OPEN/OKAY/WRTE/CLSE ownership rules, synchronized stream close, and the ADB USB protocol-1 zero-length packet.
/// <para>对照 AOSP 主机行为的 ADB 线上协议一致性校验：同步路径校验和、OPEN/OKAY/WRTE/CLSE 归属规则、
/// 已同步流的关闭，以及 ADB USB 协议 1 的零长度包。</para>
/// </summary>
public sealed class AdbVendorParityTests
{
    [Theory]
    [InlineData(0x01000001u, true)]
    [InlineData(0x01000000u, false)]
    public void Connect_SyncOpenFrame_UsesNegotiatedLegacyChecksum(uint peerVersion, bool expectZeroChecksum)
    {
        var created = CreateSession();
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(peerVersion));

        session.Connect();
        var cnxnIndex = HeaderIndices(transport.Writes, AdbCommand.Cnxn)[0];
        var cnxnPayload = transport.Writes[cnxnIndex + 1];
        Assert.Equal(AdditiveChecksum(cnxnPayload), HeaderChecksum(transport.Writes[cnxnIndex]));

        session.Connection.OpenStream("shell:x", AdbStream.ProtocolReceiveBudgetBytes, 400);
        var openIndex = HeaderIndices(transport.Writes, AdbCommand.Open)[^1];
        var openPayload = transport.Writes[openIndex + 1];
        var checksum = HeaderChecksum(transport.Writes[openIndex]);
        if (expectZeroChecksum)
        {
            Assert.Equal(0u, checksum);
        }
        else
        {
            Assert.NotEqual(0u, checksum);
            Assert.Equal(AdditiveChecksum(openPayload), checksum);
        }
    }

    [Fact]
    public void Connect_OpenOnHeaderAndPayloadBoundaries_EmitsZeroLengthPacketAfterEachWrite()
    {
        var created = CreateSession(maxPacketSize: 8);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        session.Connection.OpenStream("shell:a", AdbStream.ProtocolReceiveBudgetBytes, 400);

        var expected = new[] { "write:24", "zlp", "write:8", "zlp" };
        Assert.Equal(expected, transport.Events.TakeLast(expected.Length).ToArray());
    }

    [Fact]
    public void Connect_OpenPayloadOnPacketBoundary_EmitsOneZeroLengthPacket()
    {
        var created = CreateSession(maxPacketSize: 64);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        var service = "shell:" + new string('a', 57);
        session.Connection.OpenStream(service, AdbStream.ProtocolReceiveBudgetBytes, 400);

        var expected = new[] { "write:24", "write:64", "zlp" };
        Assert.Equal(expected, transport.Events.TakeLast(expected.Length).ToArray());
        Assert.Equal(1, transport.ZeroLengthPackets);
    }

    [Fact]
    public void Connect_OpenPayloadNotOnPacketBoundary_EmitsNoZeroLengthPacket()
    {
        var created = CreateSession(maxPacketSize: 64);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        session.Connection.OpenStream("shell:x", AdbStream.ProtocolReceiveBudgetBytes, 400);

        var expected = new[] { "write:24", "write:8" };
        Assert.Equal(expected, transport.Events.TakeLast(expected.Length).ToArray());
        Assert.Equal(0, transport.ZeroLengthPackets);
    }

    [Theory]
    [InlineData(0x02, 64)]
    [InlineData(0x01, 0)]
    public void Connect_NonAdbProtocolOrUnknownPacketSize_EmitsNoZeroLengthPacket(byte protocol, ushort maxPacketSize)
    {
        var created = CreateSession(maxPacketSize, protocol);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        var service = "shell:" + new string('a', 57);
        session.Connection.OpenStream(service, AdbStream.ProtocolReceiveBudgetBytes, 400);

        Assert.Equal(0, transport.ZeroLengthPackets);
    }

    [Fact]
    public async Task ConnectAsync_OpenOnPacketBoundary_EmitsZeroLengthPacketAndZeroChecksum()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = CreateSession(maxPacketSize: 8);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        await session.ConnectAsync(ct);
        await session.Connection.OpenProtocolStreamAsync("shell:a", ct);

        var expected = new[] { "write:24", "zlp", "write:8", "zlp" };
        Assert.Equal(expected, transport.Events.TakeLast(expected.Length).ToArray());
        var openIndex = HeaderIndices(transport.Writes, AdbCommand.Open)[^1];
        Assert.Equal(0u, HeaderChecksum(transport.Writes[openIndex]));
    }

    [Fact]
    public async Task Read_OkayWindow_ReleasesOnePermitPerAckAndIgnoresZeroArg0()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = CreateSession(maxPacketSize: 64, peerMaxPayload: 4);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion, peerMaxPayload: 4));

        session.Connect();
        using var stream = session.Connection.OpenStream("shell:x", AdbStream.ProtocolReceiveBudgetBytes, 400);
        var openIndex = HeaderIndices(transport.Writes, AdbCommand.Open)[^1];
        var localId = HeaderArg0(transport.Writes[openIndex]);
        const uint RemoteId = 7;

        transport.Enqueue(OkayFrame(RemoteId, localId));
        await WaitUntilAsync(() => stream.RemoteId == RemoteId, ct);

        await stream.WriteAsync(new byte[32], ct);
        transport.Enqueue(OkayFrame(RemoteId, localId));
        transport.Enqueue(WriteFrame(RemoteId, localId, Encoding.UTF8.GetBytes("m")));
        Assert.Equal("m", await ReadPayloadAsync(stream, ct));
        await Assert.ThrowsAsync<TimeoutException>(() => stream.WriteAsync(new byte[8], ct).AsTask());

        transport.Enqueue(OkayFrame(0, localId));
        transport.Enqueue(WriteFrame(RemoteId, localId, Encoding.UTF8.GetBytes("n")));
        Assert.Equal("n", await ReadPayloadAsync(stream, ct));
        await Assert.ThrowsAsync<TimeoutException>(() => stream.WriteAsync(new byte[4], ct).AsTask());
    }

    [Fact(Timeout = 15000)]
    public async Task Read_MismatchedWriteAndUnknownStream_AreIgnoredWithoutClosing()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = CreateSession(maxPacketSize: 64);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        using var stream = session.Connection.OpenProtocolStream("shell:x");
        var openIndex = HeaderIndices(transport.Writes, AdbCommand.Open)[^1];
        var localId = HeaderArg0(transport.Writes[openIndex]);
        const uint RemoteId = 7;

        transport.Enqueue(OkayFrame(RemoteId, localId));
        await WaitUntilAsync(() => stream.RemoteId == RemoteId, ct);
        transport.Enqueue(WriteFrame(99, localId, Encoding.UTF8.GetBytes("bad")));
        transport.Enqueue(WriteFrame(RemoteId, 999, Encoding.UTF8.GetBytes("stray")));
        transport.Enqueue(WriteFrame(RemoteId, localId, Encoding.UTF8.GetBytes("good")));

        Assert.Equal("good", await ReadPayloadAsync(stream, ct));
        Assert.Empty(HeaderIndices(transport.Writes, AdbCommand.Clse));
    }

    [Fact]
    public async Task Close_BeforeRemoteIdArrives_DoesNotSendCloseFrameWithZeroRemoteId()
    {
        var created = CreateSession(maxPacketSize: 64);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        var stream = session.Connection.OpenStream("shell:x", AdbStream.ProtocolReceiveBudgetBytes, 400);

        await stream.CloseAsync();

        Assert.True(stream.IsClosed);
        Assert.Empty(HeaderIndices(transport.Writes, AdbCommand.Clse));
    }

    [Fact(Timeout = 15000)]
    public async Task Read_CloseWithForeignRemoteIdBeforeOkay_IsIgnored()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = CreateSession(maxPacketSize: 64);
        using var authentication = created.Authentication;
        using var session = created.Adb;
        var transport = created.Usb;
        transport.Enqueue(CnxnFrame(AdbConstants.ProtocolVersion));

        session.Connect();
        using var stream = session.Connection.OpenProtocolStream("shell:x");
        var openIndex = HeaderIndices(transport.Writes, AdbCommand.Open)[^1];
        var localId = HeaderArg0(transport.Writes[openIndex]);
        const uint RemoteId = 7;

        transport.Enqueue(CloseFrame(99, localId));
        transport.Enqueue(OkayFrame(RemoteId, localId));
        await WaitUntilAsync(() => stream.RemoteId == RemoteId, ct);
        transport.Enqueue(WriteFrame(RemoteId, localId, Encoding.UTF8.GetBytes("alive")));

        Assert.Equal("alive", await ReadPayloadAsync(stream, ct));
    }

    private static (TestUsbSession Usb, AdbSession Adb, AdbAuthentication Authentication) CreateSession(
        ushort maxPacketSize = 64, byte protocol = AdbConstants.InterfaceProtocol,
        uint peerMaxPayload = AdbConstants.MaxPayload)
    {
        var usb = new TestUsbSession(maxPacketSize, protocol);
        var authentication = AdbAuthentication.CreateNew();
        var session = new AdbSession(new TestUsbTransport(usb), authentication);
        return (usb, session, authentication);
    }

    private static byte[] CnxnFrame(uint peerVersion, uint peerMaxPayload = AdbConstants.MaxPayload,
        string banner = "device::features=shell_v2") =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Cnxn, peerVersion, peerMaxPayload,
            Encoding.UTF8.GetBytes(banner)), peerVersion);

    private static byte[] OkayFrame(uint remoteId, uint localId) =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Okay, remoteId, localId, []));

    private static byte[] WriteFrame(uint remoteId, uint localId, byte[] payload) =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Wrte, remoteId, localId, payload));

    private static byte[] CloseFrame(uint remoteId, uint localId) =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Clse, remoteId, localId, []));

    private static List<int> HeaderIndices(IReadOnlyList<byte[]> writes, AdbCommand command)
    {
        var indices = new List<int>();
        for (var index = 0; index < writes.Count; index++)
        {
            if (writes[index].Length != AdbConstants.HeaderSize)
            {
                continue;
            }

            var (decoded, _, _, _, _) = AdbMessaging.ParseHeader(writes[index]);
            if (decoded == command)
            {
                indices.Add(index);
            }
        }

        return indices;
    }

    private static uint HeaderArg0(byte[] header) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));

    private static uint HeaderChecksum(byte[] header) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));

    private static uint AdditiveChecksum(byte[] payload)
    {
        uint sum = 0;
        foreach (var value in payload)
        {
            sum += value;
        }

        return sum;
    }

    private static async Task<string> ReadPayloadAsync(AdbStream stream, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var chunk = await stream.ReadAsync(deadline.Token);
        return Encoding.UTF8.GetString(chunk!);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "The scripted device response was not observed in time.");
            await Task.Delay(5, cancellationToken);
        }
    }

    private sealed class TestUsbTransport(TestUsbSession session) : ICommTransport, ICommTransportUsbSession,
        ICommTransportZeroLengthWrite
    {
        private bool _disposed;

        public IUsbDeviceSession UsbSession => session;

        public bool IsConnected => !_disposed;

        public IReadOnlyList<byte[]> Writes => session.Writes;

        public IReadOnlyList<string> Events => session.Events;

        public int ZeroLengthPackets => session.ZeroLengthPackets;

        public void Connect()
        {
        }

        public void Disconnect() => _disposed = true;

        public void Reset() => session.Reset();

        public long Write(byte[] data, int offset, int length, int timeoutMs)
            => session.Write(data, offset, length, timeoutMs);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => session.WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => session.ReadIntoAsync(buffer, offset, length, timeoutMs, cancellationToken);

        public Task WriteZeroLengthPacketAsync(int timeoutMs, CancellationToken cancellationToken = default)
            => session.WriteZlpAsync(timeoutMs, cancellationToken);

        public Stream GetStream() => throw new NotSupportedException();

        public void Dispose()
        {
            _disposed = true;
            session.Dispose();
        }
    }

    private sealed class TestUsbSession : IUsbDeviceSession
    {
        private readonly Lock _gate = new();
        private readonly Queue<byte[]> _reads = new();
        private readonly SemaphoreSlim _available = new(0, int.MaxValue);
        private readonly List<byte[]> _writes = [];
        private readonly List<string> _events = [];
        private byte[]? _head;
        private int _offset;

        public TestUsbSession(ushort maxPacketSize, byte protocol)
        {
            DeviceInfo = new UsbDeviceInfo
            {
                InterfaceClass = 0xff,
                InterfaceSubClass = 0x42,
                InterfaceProtocol = protocol,
                Interfaces =
                [
                    new UsbInterfaceInfo
                    {
                        InterfaceNumber = 0,
                        Class = 0xff,
                        SubClass = 0x42,
                        Protocol = protocol,
                        Endpoints =
                        [
                            new UsbEndpointInfo
                            {
                                EndpointAddress = 0x01,
                                Attributes = 0x02,
                                MaxPacketSize = maxPacketSize
                            },
                            new UsbEndpointInfo
                            {
                                EndpointAddress = 0x81,
                                Attributes = 0x02,
                                MaxPacketSize = maxPacketSize
                            }
                        ]
                    }
                ]
            };
        }

        public UsbDeviceInfo DeviceInfo { get; }

        public int DefaultTimeoutMs => 2000;

        public bool ResetReenumeratesDevice => false;

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public int ZeroLengthPackets { get; private set; }

        public IReadOnlyList<byte[]> Writes
        {
            get { lock (_gate) { return [.. _writes]; } }
        }

        public IReadOnlyList<string> Events
        {
            get { lock (_gate) { return [.. _events]; } }
        }

        public void Enqueue(byte[] data)
        {
            lock (_gate)
            {
                _reads.Enqueue(data);
            }

            _available.Release();
        }

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public int ReadInto(Span<byte> buffer, int timeoutMs) => throw new NotSupportedException();

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long Write(byte[] data, int length) => RecordWrite(data, 0, length);

        public long Write(byte[] data, int length, int timeoutMs) => RecordWrite(data, 0, length);

        public long Write(byte[] data, int offset, int length, int timeoutMs)
            => RecordWrite(data, offset, length);

        public void WriteZlp(int timeoutMs) => RecordZlp();

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs) => throw new NotSupportedException();

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting) => throw new NotSupportedException();

        public void SetConfiguration(byte configuration) => throw new NotSupportedException();

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length,
            int timeoutMs) => throw new NotSupportedException();

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void Reset()
        {
        }

        public async Task<byte[]> ReadAsync(int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            var buffer = new byte[length];
            var read = await ReadIntoAsync(buffer, 0, length, timeoutMs, cancellationToken).ConfigureAwait(false);
            return read == length ? buffer : buffer[..read];
        }

        public async Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            if (length == 0)
            {
                return 0;
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    if (_head is null && _reads.Count > 0)
                    {
                        _head = _reads.Dequeue();
                        _offset = 0;
                    }

                    if (_head is not null)
                    {
                        var take = Math.Min(length, _head.Length - _offset);
                        Array.Copy(_head, _offset, buffer, offset, take);
                        _offset += take;
                        if (_offset >= _head.Length)
                        {
                            _head = null;
                            _offset = 0;
                        }

                        return take;
                    }
                }

                await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(RecordWrite(data, 0, length));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(RecordWrite(data, offset, length));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default)
            => Task.FromResult(RecordWrite(data, offset, length));

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecordZlp();
            return Task.CompletedTask;
        }

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset,
            int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset,
            int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ResetAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose()
        {
        }

        private long RecordWrite(byte[] data, int offset, int length)
        {
            var copy = data.AsSpan(offset, length).ToArray();
            lock (_gate)
            {
                _writes.Add(copy);
                _events.Add($"write:{length}");
            }

            return length;
        }

        private void RecordZlp()
        {
            lock (_gate)
            {
                ZeroLengthPackets++;
                _events.Add("zlp");
            }
        }
    }
}