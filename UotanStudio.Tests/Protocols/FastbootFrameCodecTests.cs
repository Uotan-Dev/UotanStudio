using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Fastboot.Transport;
using UotanStudio.Comm.Transports.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class FastbootFrameCodecTests
{
    [Theory]
    [MemberData(nameof(GoldenFrames))]
    public void TryDecode_GoldenFrame_ReportsExpectedKindAndPayload(
        string frame, FastbootFrameKind expectedKind, string? expectedText, long? expectedSize)
    {
        var bytes = Encoding.ASCII.GetBytes(frame);

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var decoded));
        Assert.Equal(expectedKind, decoded.Kind);
        Assert.Equal(expectedText, decoded.Content);
        Assert.Equal(expectedSize, decoded.DataSize);
        Assert.Equal(expectedKind is FastbootFrameKind.Okay or FastbootFrameKind.Fail or FastbootFrameKind.Data, decoded.IsTerminal);
    }

    [Fact]
    public void TryDecode_UnpaddedInfoFrame_StopsAtTheNextStatusPrefix()
    {
        var bytes = Encoding.ASCII.GetBytes("INFOreasonOKAY");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var info));
        Assert.Equal(FastbootFrameKind.Info, info.Kind);
        Assert.Equal("reason", info.Content);
        Assert.Equal(FastbootFrameKind.Okay, FastbootFrameCodec.Classify(bytes, 10));
    }

    [Fact]
    public void TryDecode_EmptyInfoFollowedByOkay_DecodesEmptyPayloadAndNextStatus()
    {
        var bytes = Encoding.ASCII.GetBytes("INFOOKAYdone");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var info));
        Assert.Equal(FastbootFrameKind.Info, info.Kind);
        Assert.Equal(string.Empty, info.Content);
        Assert.Equal(FastbootFrameKind.Okay, FastbootFrameCodec.Classify(bytes, 4));
    }

    [Fact]
    public void TryDecode_UnknownStatusPrefix_DecodesTerminalUnknownFrame()
    {
        var bytes = Encoding.ASCII.GetBytes("NOPEboom");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var decoded));
        Assert.Equal(FastbootFrameKind.Unknown, decoded.Kind);
        Assert.Equal("boom", decoded.Content);
        Assert.True(decoded.IsTerminal);
    }

    [Fact]
    public void TryDecode_Utf8TerminalText_DecodesAcrossTheWholeContent()
    {
        var bytes = Encoding.UTF8.GetBytes("OKAY设备就绪\0");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var decoded));
        Assert.Equal(FastbootFrameKind.Okay, decoded.Kind);
        Assert.Equal("设备就绪", decoded.Content);
    }

    [Fact]
    public void TryDecode_IncompleteFrame_ReturnsFalse()
    {
        Assert.False(FastbootFrameCodec.TryDecode("DAT"u8, 0, out _));
        Assert.False(FastbootFrameCodec.TryDecode("DATA00000"u8, 0, out _));
        Assert.False(FastbootFrameCodec.TryDecode("INFOpartial"u8, 0, out _));
    }

    [Theory]
    [InlineData("", FastbootFrame.DataSizeParseStatus.Malformed)]
    [InlineData("0000000G", FastbootFrame.DataSizeParseStatus.Malformed)]
    [InlineData("123456789", FastbootFrame.DataSizeParseStatus.Malformed)]
    [InlineData("FFFFFFFF", FastbootFrame.DataSizeParseStatus.Valid)]
    [InlineData("100000000", FastbootFrame.DataSizeParseStatus.Malformed)]
    public void ParseDataSize_MalformedOrBoundaryField_ReportsStatus(string field, FastbootFrame.DataSizeParseStatus expected)
    {
        var (size, status) = FastbootFrameCodec.ParseDataSize(field);

        Assert.Equal(expected, status);
        if (expected is FastbootFrame.DataSizeParseStatus.Valid)
        {
            Assert.Equal(uint.MaxValue, size);
        }
        else
        {
            Assert.Null(size);
        }
    }

    [Fact]
    public void TryDecode_OverlongHexField_DoesNotWrapToANegativeLength()
    {
        var bytes = Encoding.ASCII.GetBytes("DATA123456789");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var decoded));
        Assert.Equal(FastbootFrameKind.Data, decoded.Kind);
        Assert.Equal(FastbootFrame.DataSizeParseStatus.Malformed, decoded.DataSizeStatus);
        Assert.Null(decoded.DataSize);
        Assert.Equal("123456789", decoded.Content);
    }

    [Fact]
    public void TryDecode_NullTerminatedDataSize_KeepsTheEightDigitCeiling()
    {
        var bytes = Encoding.ASCII.GetBytes("DATA00000010\0trailing");

        Assert.True(FastbootFrameCodec.TryDecode(bytes, 0, out var decoded));
        Assert.Equal(16L, decoded.DataSize);
        Assert.Equal(FastbootFrame.DataSizeParseStatus.Valid, decoded.DataSizeStatus);
    }

    [Fact]
    public void SkipPadding_UnpaddedFrameFollowedByStatus_KeepsTheNextFrameStart()
    {
        var bytes = Encoding.ASCII.GetBytes("INFOhello\0OKAYdone");

        Assert.Equal(10, FastbootFrameCodec.SkipPadding(bytes, 9));
        Assert.Equal(10, FastbootFrameCodec.SkipPadding(bytes, 10));
    }

    [Fact]
    public async Task CarrierMarkers_DistinguishUdpRequestResponseFromTcpStream()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        var serverTask = Task.Run(async () =>
        {
            var query = await server.ReceiveAsync(TestContext.Current.CancellationToken);
            Reply(server, query.RemoteEndPoint, 1, 0, [0x00, 0x01]);
            var init = await server.ReceiveAsync(TestContext.Current.CancellationToken);
            Reply(server, init.RemoteEndPoint, 2, 1, [0x00, 0x01, 0x20, 0x00]);
        }, TestContext.Current.CancellationToken);

        try
        {
            using var udp = new FastbootUdpTransport("127.0.0.1", port, timeoutMs: 5000, maxTransmissionAttempts: 2);
            await serverTask;

            Assert.IsAssignableFrom<IRequestResponseCarrier>(udp);
            Assert.True(((IRequestResponseCarrier)udp).IsRequestResponse);
            Assert.IsAssignableFrom<ICommTransport>(udp);
        }
        catch
        {
            server.Client.Close();
            try { await serverTask; }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException) { }
            throw;
        }
    }

    [Fact]
    public async Task CarrierMarkers_TcpTransportIsNotRequestResponse()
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
            var read = 0;
            while (read < hello.Length)
            {
                var n = await server.GetStream().ReadAsync(hello.AsMemory(read), cancellationToken);
                if (n == 0) break;
                read += n;
            }
            Assert.Equal("FB01"u8.ToArray(), hello);
            server.GetStream().Write("FB01"u8);
            using var tcp = await connect;

            var carrier = Assert.IsAssignableFrom<IRequestResponseCarrier>(tcp);
            Assert.False(carrier.IsRequestResponse);
            Assert.IsAssignableFrom<ICommTransport>(tcp);
        }
        finally
        {
            listener.Stop();
        }
    }

    public static TheoryData<string, FastbootFrameKind, string?, long?> GoldenFrames => new()
    {
        { "OKAY", FastbootFrameKind.Okay, "", null },
        { "OKAY0.4\0", FastbootFrameKind.Okay, "0.4", null },
        { "FAILno such partition\0", FastbootFrameKind.Fail, "no such partition", null },
        { "INFOtarget reported max download size\0", FastbootFrameKind.Info, "target reported max download size", null },
        { "TEXTsending sparse 'system'\0", FastbootFrameKind.Text, "sending sparse 'system'", null },
        { "DATA00000010\0", FastbootFrameKind.Data, "00000010", 16L },
        { "DATA00036000\0", FastbootFrameKind.Data, "00036000", 0x00036000L },
    };

    private static void Reply(UdpClient server, IPEndPoint destination, byte id, ushort sequence, byte[] payload)
    {
        var packet = new byte[4 + payload.Length];
        packet[0] = id;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), sequence);
        payload.CopyTo(packet, 4);
        _ = server.Send(packet, packet.Length, destination);
    }
}