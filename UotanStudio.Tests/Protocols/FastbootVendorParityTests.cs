using System.Net;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Fastboot.Transport;
using UotanStudio.Comm.Transports.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Parity checks for the AOSP fastboot semantics that span framing, slot resolution and transport
/// recovery, driving scripted transports so no device is contacted.
/// <para>针对跨分帧、槽位解析与传输恢复的 AOSP fastboot 语义的对齐校验，使用脚本化传输，不接触设备。</para>
/// </summary>
public sealed class FastbootVendorParityTests
{
    [Theory]
    [InlineData("OKAY2", 2)]
    [InlineData("OKAYmany", 0)]
    [InlineData("FAILunknown variable", 0)]
    public void GetSlotCount_DeviceAnswer_ReportsZeroUnlessValidNumber(string reply, int expected)
    {
        var transport = new ScriptedFastbootTransport(new Dictionary<string, string>
        {
            ["getvar:slot-count"] = reply,
        });
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Equal(expected, session.GetSlotCount());
    }

    [Fact]
    public void ResolvePartition_ColonQualifiedSlotCapablePartition_SuffixesFirstToken()
    {
        var transport = new ScriptedFastbootTransport(new Dictionary<string, string>
        {
            ["getvar:has-slot:vendor_boot"] = "OKAYyes",
            ["getvar:current-slot"] = "OKAY_a",
        });
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Equal("vendor_boot_a:default", session.ResolvePartition("vendor_boot:default"));
        Assert.Equal("vendor_boot_a:default", session.ResolvePartition("vendor_boot_a:default"));
        Assert.DoesNotContain("getvar:has-slot:vendor_boot:default", transport.Commands);
    }

    [Fact]
    public void ResolvePartition_SlotCapableWithoutCurrentSlot_ThrowsFastbootException()
    {
        var transport = new ScriptedFastbootTransport(new Dictionary<string, string>
        {
            ["getvar:has-slot:boot"] = "OKAYyes",
            ["getvar:current-slot"] = "FAILno slot",
        });
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Throws<FastbootException>(() => session.ResolvePartition("boot"));
    }

    [Fact]
    public void ErasePartition_SlotCapablePartition_SendsResolvedEraseCommand()
    {
        var transport = new ScriptedFastbootTransport(new Dictionary<string, string>
        {
            ["getvar:has-slot:boot"] = "OKAYyes",
            ["getvar:current-slot"] = "OKAYa",
            ["erase:boot_a"] = "OKAY",
        });
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        session.ErasePartition("boot").ThrowIfFailed();

        Assert.Contains("erase:boot_a", transport.Commands);
        Assert.DoesNotContain("erase:boot", transport.Commands);
    }

    [Fact]
    public void SetActiveSlot_LeadingUnderscore_SendsSingleLetterWireSlot()
    {
        var transport = new ScriptedFastbootTransport(new Dictionary<string, string>
        {
            ["set_active:a"] = "OKAY",
        });
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        session.SetActiveSlot("_a").ThrowIfFailed();

        Assert.Contains("set_active:a", transport.Commands);
        Assert.DoesNotContain("set_active:_a", transport.Commands);
    }

    [Fact]
    public void CheckFastbootInfoRequirements_Version_AcceptsOnlyAospHostVersion()
    {
        using var session = new FastbootSession(new ScriptedFastbootTransport(new Dictionary<string, string>()), timeoutMs: 500);

        Assert.True(session.CheckFastbootInfoRequirements("0"));
        Assert.True(session.CheckFastbootInfoRequirements("1"));
        Assert.False(session.CheckFastbootInfoRequirements("2"));
        Assert.False(session.CheckFastbootInfoRequirements(""));
        Assert.False(session.CheckFastbootInfoRequirements("abc"));
    }

    [Fact]
    public void ParseDeviceSize_BareValue_TreatsItAsImplicitHexadecimal()
    {
        Assert.Equal(0x1000L, FastbootSession.ParseDeviceSize("1000"));
        Assert.Equal(0x1000L, FastbootSession.ParseDeviceSize("0x1000"));
        Assert.Equal(0x1000L, FastbootSession.ParseDeviceSize(" 0X1000 "));
        Assert.Equal(0L, FastbootSession.ParseDeviceSize("not-a-size"));
        Assert.Equal(0L, FastbootSession.ParseDeviceSize(""));
    }

    [Fact]
    public void ReceiveResponse_UnpaddedMaximumInfoFrame_IsDecodedAtPacketBoundary()
    {
        var ct = TestContext.Current.CancellationToken;
        var info = new string('i', 252);
        var transport = new PacketBoundedTransport("INFO" + info, "OKAYdone");
        using var session = new FastbootSession(transport, timeoutMs: 500);

        var response = session.ExecuteCommand("getvar:all", ct);

        Assert.Equal(FastbootResponseState.Success, response.State);
        Assert.Equal("done", response.Info);
        Assert.Equal(info, Assert.Single(response.InfoLines));
    }

    [Fact]
    public void ReceiveResponse_InfoWithStaleTail_IgnoresTailAfterTerminatingNul()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new PacketBoundedTransport("INFOprogress\0stale-tail-garbage", "OKAYdone");
        using var session = new FastbootSession(transport, timeoutMs: 500);

        var response = session.ExecuteCommand("oem dmesg", ct);

        Assert.Equal(FastbootResponseState.Success, response.State);
        Assert.Equal("done", response.Info);
        Assert.Equal("progress", Assert.Single(response.InfoLines));
    }

    [Fact]
    public void ReceiveResponse_TextWithDelimiterBytes_KeepsPayloadIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new PacketBoundedTransport("TEXTline1\nline2OKAYinside", "OKAYdone");
        using var session = new FastbootSession(transport, timeoutMs: 500);

        var response = session.ExecuteCommand("oem test", ct);

        Assert.Equal(FastbootResponseState.Success, response.State);
        Assert.Equal("done", response.Info);
        Assert.Equal("line1\nline2OKAYinside", response.Text);
    }

    [Fact]
    public void DownloadData_InfoBeforeData_RemainsOnTerminalResponse()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new DownloadInfoTransport();
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var response = session.DownloadData(new byte[4], cancellationToken: ct);

        Assert.Equal(FastbootResponseState.Success, response.State);
        Assert.Equal("preparing download", Assert.Single(response.InfoLines));
    }

    [Fact(Timeout = 20000)]
    public async Task FastbootTcpTransport_ReadTimeout_ClosesConnection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var accepted = listener.AcceptTcpClientAsync(cancellationToken).AsTask();
            var connect = Task.Run(() => new FastbootTcpTransport("127.0.0.1", port, 5000), cancellationToken);
            using var server = await accepted;
            var hello = new byte[4];
            await ReadExactAsync(server.GetStream(), hello, cancellationToken);
            Assert.Equal("FB01"u8.ToArray(), hello);
            await server.GetStream().WriteAsync("FB01"u8.ToArray(), cancellationToken);
            await server.GetStream().FlushAsync(cancellationToken);
            using var transport = await connect;
            var buffer = new byte[4];

            Assert.Throws<IOException>(() => transport.Read(buffer, 0, buffer.Length, 200));
            Assert.False(transport.IsConnected);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                throw new IOException("Peer closed before the handshake completed.");
            }

            total += read;
        }
    }

    private sealed class ScriptedFastbootTransport(Dictionary<string, string> replies) : ICommTransport
    {
        private readonly Queue<byte[]> _replies = new();

        public List<string> Commands { get; } = [];

        public bool IsConnected => true;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            var command = Encoding.UTF8.GetString(data, offset, length);
            Commands.Add(command);
            _replies.Enqueue(Encoding.ASCII.GetBytes(replies.TryGetValue(command, out var answer) ? answer : "FAILunexpected"));
            return length;
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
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

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Read(buffer, offset, length, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Write(data, offset, length, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }

    private sealed class PacketBoundedTransport : ICommTransport, ICommTransportCapabilities
    {
        private readonly Queue<byte[]> _queue = new();
        private readonly string[] _frames;

        public PacketBoundedTransport(params string[] frames)
        {
            _frames = frames;
        }

        public List<string> Commands { get; } = [];

        public bool IsConnected => true;

        TransportCapabilities ICommTransportCapabilities.Capabilities => TransportCapabilities.UsbBulk;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            Commands.Add(Encoding.UTF8.GetString(data, offset, length));
            foreach (var frame in _frames)
            {
                _queue.Enqueue(Encoding.ASCII.GetBytes(frame));
            }

            return length;
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            if (!_queue.TryDequeue(out var frame))
            {
                return 0;
            }

            var copied = Math.Min(length, frame.Length);
            frame.AsSpan(0, copied).CopyTo(buffer.AsSpan(offset));
            if (copied < frame.Length)
            {
                _queue.Enqueue(frame[copied..]);
            }

            return copied;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Read(buffer, offset, length, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Write(data, offset, length, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }

    private sealed class DownloadInfoTransport : ICommTransport
    {
        private readonly Queue<byte[]> _replies = new();
        private bool _expectPayload;

        public bool IsConnected => true;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            if (_expectPayload)
            {
                _expectPayload = false;
                _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
                return length;
            }

            var command = Encoding.UTF8.GetString(data, offset, length);
            if (command == "getvar:max-download-size")
            {
                _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY0x1000"));
            }
            else if (command == "download:00000004")
            {
                _replies.Enqueue(Encoding.ASCII.GetBytes("INFOpreparing download"));
                _replies.Enqueue(Encoding.ASCII.GetBytes("DATA00000004"));
                _expectPayload = true;
            }
            else
            {
                _replies.Enqueue(Encoding.ASCII.GetBytes("FAILunexpected"));
            }

            return length;
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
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

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Read(buffer, offset, length, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(Write(data, offset, length, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }
}