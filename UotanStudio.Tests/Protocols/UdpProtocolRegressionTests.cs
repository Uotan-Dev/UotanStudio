using System.Net;
using System.Net.Sockets;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Fastboot.Transport;
using UotanStudio.Comm.Transports.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class UdpProtocolRegressionTests
{
    [Theory]
    [InlineData(true, null, 60_000)]
    [InlineData(false, null, 30_000)]
    [InlineData(true, 1500, 1500)]
    public void ExecuteCommand_CarrierAndExplicitBudget_SelectExpectedTimeout(bool requestResponse, int? timeoutMs, int expected)
    {
        using var carrier = new RecordingCarrier(requestResponse);
        using var session = new FastbootSession(carrier, timeoutMs);

        var reply = session.ExecuteCommand("getvar:version", TestContext.Current.CancellationToken);

        Assert.True(reply.IsSuccess);
        Assert.Equal(expected, carrier.WriteTimeout);
        Assert.InRange(carrier.ReadTimeout, expected - 1000, expected);
    }

    [Fact]
    public async Task Handshake_SilentEndpoint_SendsOnlyFourIdenticalQueries()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        using var budget = CreateBudget();

        Assert.Throws<IOException>(() => new FastbootUdpTransport("127.0.0.1", port, timeoutMs: 25, maxTransmissionAttempts: 6));

        for (var i = 0; i < 4; i++)
        {
            var query = await server.ReceiveAsync(budget.Token);
            Assert.Equal(new byte[] { 1, 0, 0, 0 }, query.Buffer);
        }

        Assert.Equal(0, server.Available);
    }

    [Fact]
    public async Task ExecuteCommand_LostAck_RetriesIdenticalPacketAndAdvancesSequenceOnce()
    {
        using var budget = CreateBudget();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = await ConnectAsync(server, budget.Token);
        using var session = new FastbootSession(transport);

        var command = Task.Run(() => session.ExecuteCommand("getvar:version", budget.Token), budget.Token);
        var first = await server.ReceiveAsync(budget.Token);
        var retry = await server.ReceiveAsync(budget.Token);
        Assert.Equal(new byte[] { 3, 0, 0x12, 0x35 }, first.Buffer[..4]);
        Assert.Equal("getvar:version"u8.ToArray(), first.Buffer[4..]);
        Assert.Equal(first.Buffer, retry.Buffer);
        server.Send(retry.Buffer, 4, retry.RemoteEndPoint);
        var read = await server.ReceiveAsync(budget.Token);
        Assert.Equal(new byte[] { 3, 0, 0x12, 0x36 }, read.Buffer);
        byte[] response = [.. read.Buffer, .. "OKAY0.4"u8];
        server.Send(response, response.Length, read.RemoteEndPoint);

        var reply = await command;
        Assert.True(reply.IsSuccess);
        Assert.Equal("0.4", reply.Info);
    }

    [Fact]
    public async Task ReadAsync_ExplicitShortDeadline_DoesNotRetryUntilDefaultBudget()
    {
        using var budget = CreateBudget();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = await ConnectAsync(server, budget.Token);

        var read = transport.ReadAsync(new byte[256], 0, 256, 100, budget.Token);
        var request = await server.ReceiveAsync(budget.Token);

        Assert.Equal(new byte[] { 3, 0, 0x12, 0x35 }, request.Buffer);
        await Assert.ThrowsAsync<IOException>(() => read);
        Assert.Equal(0, server.Available);
    }

    [Fact]
    public async Task WriteAsync_UnacknowledgedFirstFragment_DoesNotAdvanceAfterShortTimeout()
    {
        using var budget = CreateBudget();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = await ConnectAsync(server, budget.Token);
        var payload = new byte[8192];

        var write = transport.WriteAsync(payload, 0, payload.Length, 100, budget.Token);
        var request = await server.ReceiveAsync(budget.Token);

        Assert.Equal(8192, request.Buffer.Length);
        Assert.Equal(new byte[] { 3, 1, 0x12, 0x35 }, request.Buffer[..4]);
        await Assert.ThrowsAsync<IOException>(() => write);
        Assert.Equal(0, server.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteCommand_CancelDuringAckOrReply_AbandonsInFlightSequence(bool acknowledgeWrite)
    {
        using var budget = CreateBudget();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = await ConnectAsync(server, budget.Token);
        using var session = new FastbootSession(transport);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);

        var command = Task.Run(() => session.ExecuteCommand("getvar:version", cancel.Token), cancel.Token);
        var request = await server.ReceiveAsync(budget.Token);
        Assert.Equal("getvar:version"u8.ToArray(), request.Buffer[4..]);
        if (acknowledgeWrite)
        {
            server.Send(request.Buffer, 4, request.RemoteEndPoint);
            var read = await server.ReceiveAsync(budget.Token);
            Assert.Equal(new byte[] { 3, 0, 0x12, 0x36 }, read.Buffer);
        }

        await cancel.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => command.WaitAsync(budget.Token));
        Assert.Equal(cancel.Token, exception.CancellationToken);
        Assert.False(session.IsConnected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteCommand_UdpError_AdvancesPastEveryMatchedErrorPacket(bool fragmented)
    {
        using var budget = CreateBudget();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = await ConnectAsync(server, budget.Token);
        using var session = new FastbootSession(transport);

        var first = Task.Run(() => session.ExecuteCommand("getvar:version", budget.Token), budget.Token);
        var request = await server.ReceiveAsync(budget.Token);
        Assert.Equal(new byte[] { 3, 0, 0x12, 0x35 }, request.Buffer[..4]);
        server.Send([0, 0, 0x12, 0x34, 88], 5, request.RemoteEndPoint);
        if (fragmented)
        {
            server.Send([0, 1, 0x12, 0x35, 65], 5, request.RemoteEndPoint);
            var ack = await server.ReceiveAsync(budget.Token);
            Assert.Equal(new byte[] { 0, 0, 0x12, 0x36 }, ack.Buffer);
            server.Send([0, 0, 0x12, 0x36, 66], 5, request.RemoteEndPoint);
        }
        else
        {
            server.Send([0, 0, 0x12, 0x35, 65, 66], 6, request.RemoteEndPoint);
        }

        var error = await Assert.ThrowsAsync<IOException>(() => first);
        Assert.Contains("AB", error.Message);
        var next = Task.Run(() => session.ExecuteCommand("getvar:product", budget.Token), budget.Token);
        var command = await server.ReceiveAsync(budget.Token);
        var sequence = fragmented ? (byte)0x37 : (byte)0x36;
        Assert.Equal(new byte[] { 3, 0, 0x12, sequence }, command.Buffer[..4]);
        Assert.Equal("getvar:product"u8.ToArray(), command.Buffer[4..]);
        server.Send(command.Buffer, 4, command.RemoteEndPoint);
        var read = await server.ReceiveAsync(budget.Token);
        Assert.Equal(new byte[] { 3, 0, 0x12, (byte)(sequence + 1) }, read.Buffer);
        byte[] reply = [.. read.Buffer, .. "OKAYfresh"u8];
        server.Send(reply, reply.Length, read.RemoteEndPoint);
        Assert.Equal("fresh", (await next).Info);
    }

    private static CancellationTokenSource CreateBudget()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(10));
        return source;
    }

    private static async Task<FastbootUdpTransport> ConnectAsync(UdpClient server, CancellationToken cancellationToken)
    {
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        var connect = Task.Run(() => new FastbootUdpTransport("127.0.0.1", port), cancellationToken);
        var query = await server.ReceiveAsync(cancellationToken);
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, query.Buffer);
        server.Send([1, 0, 0, 0, 0x12, 0x34], 6, query.RemoteEndPoint);
        var init = await server.ReceiveAsync(cancellationToken);
        Assert.Equal(new byte[] { 2, 0, 0x12, 0x34, 0, 1, 0x20, 0 }, init.Buffer);
        server.Send(init.Buffer, init.Buffer.Length, init.RemoteEndPoint);
        return await connect;
    }

    private sealed class RecordingCarrier(bool requestResponse) : ICommTransport, IRequestResponseCarrier
    {
        public bool IsRequestResponse => requestResponse;
        public int ReadTimeout { get; private set; }
        public int WriteTimeout { get; private set; }
        public bool IsConnected => true;

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            ReadTimeout = timeoutMs;
            "OKAY"u8.CopyTo(buffer.AsSpan(offset, length));
            return 4;
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            WriteTimeout = timeoutMs;
            return length;
        }

        public void Connect() => throw new NotSupportedException();
        public void Disconnect() => throw new NotSupportedException();
        public void Reset() => throw new NotSupportedException();
        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Stream GetStream() => throw new NotSupportedException();
        public void Dispose() { }
    }
}