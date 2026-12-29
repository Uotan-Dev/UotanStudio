using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Hdc;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HdcInteropRegressionTests
{
    [Fact]
    public async Task Execute_ServerRawFailureMarker_PreservesAllBytes()
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = guard.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var server = new HdcServerClient(port: ((IPEndPoint)listener.LocalEndpoint).Port);
        var shell = new HdcShellClient(server, "test", "echo log");
        var execution = Task.Run(() => shell.Execute(10000), ct);
        using var peer = await listener.AcceptTcpClientAsync(ct);
        var stream = peer.GetStream();
        Assert.Equal("shell echo log\0", await GreetAsync(stream, ct));

        await WriteFrameAsync(stream, "[Fail] first\n  [Fa"u8.ToArray(), ct);
        await WriteFrameAsync(stream, "il] historical\r\n"u8.ToArray(), ct);
        await WriteFrameAsync(stream, [0, 255], ct);
        peer.Client.Shutdown(SocketShutdown.Send);
        var result = await execution;

        Assert.Equal(new byte[] { 0, 255 }, result.Stdout[^2..]);
        Assert.Equal("[Fail] first\n  [Fail] historical\r\n"u8.ToArray(), result.Stdout[..^2]);
        Assert.Empty(result.Stderr);
        Assert.Equal(-1, result.ExitCode);
    }

    [Fact]
    public async Task Execute_TruncatedServerShellFrame_RejectsPartialOutput()
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = guard.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var server = new HdcServerClient(port: ((IPEndPoint)listener.LocalEndpoint).Port);
        var shell = new HdcShellClient(server, "test", "echo log");
        var execution = Task.Run(() => shell.Execute(10000), ct);
        using var peer = await listener.AcceptTcpClientAsync(ct);
        var stream = peer.GetStream();
        Assert.Equal("shell echo log\0", await GreetAsync(stream, ct));

        await stream.WriteAsync(new byte[] { 0, 0, 0, 3, 65 }, ct);
        peer.Client.Shutdown(SocketShutdown.Send);

        await Assert.ThrowsAsync<EndOfStreamException>(() => execution);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendStream_ServerModeSelection_FollowsRemoteTaskProtocol(bool enabled)
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = guard.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var server = new HdcServerClient(port: ((IPEndPoint)listener.LocalEndpoint).Port);
        using var client = new HdcServerSyncClient(server, "test");
        IHdcSyncClient sync = client;
        if (enabled)
        {
            sync.SendMode = _ => new HdcFileMode((UnixFileMode)0x1ED, 1000, 1001, "ctx");
        }

        using var source = new MemoryStream([0x41]);
        var sending = Task.Run(() => client.SendStream(source, "/data/test", 1, cancellationToken: ct), ct);
        using var peer = await listener.AcceptTcpClientAsync(ct);
        var stream = peer.GetStream();
        var command = await GreetAsync(stream, ct);
        Assert.StartsWith("file send remote -cwd \"", command);
        Assert.EndsWith(enabled ? "\" -m /data/test /data/test\0" : "\" /data/test /data/test\0", command);
        await WriteFrameAsync(stream, [0xB8, 0x0B], ct);
        Assert.Equal(new byte[] { 12, 0 }, await ReadFrameAsync(stream, ct));
        if (enabled)
        {
            Assert.Equal(Convert.FromHexString("BE0B08ED830210E80718E90722036374782A00"), await ReadFrameAsync(stream, ct));
            await WriteFrameAsync(stream, [0xBE, 0x0B], ct);
        }

        Assert.Equal(new byte[] { 0xB9, 0x0B }, (await ReadFrameAsync(stream, ct))[..2]);
        await WriteFrameAsync(stream, [0xBA, 0x0B], ct);
        var data = await ReadFrameAsync(stream, ct);
        Assert.Equal(new byte[] { 0xBB, 0x0B }, data[..2]);
        Assert.Equal(new byte[] { 0x41 }, data[66..]);
        await WriteFrameAsync(stream, [0xBC, 0x0B, 1], ct);
        Assert.Equal(new byte[] { 0xBC, 0x0B, 0 }, await ReadFrameAsync(stream, ct));
        await sending;
    }

    private static async Task<string> GreetAsync(NetworkStream stream, CancellationToken ct)
    {
        var greeting = new byte[44];
        "OHOS HDC"u8.CopyTo(greeting);
        await WriteFrameAsync(stream, greeting, ct);
        var reply = await ReadFrameAsync(stream, ct);
        Assert.Equal("test\0"u8.ToArray(), reply[12..17]);
        return Encoding.UTF8.GetString(await ReadFrameAsync(stream, ct));
    }

    private static async Task WriteFrameAsync(NetworkStream stream, byte[] payload, CancellationToken ct)
    {
        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, ct);
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken ct)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        Assert.InRange(length, 1, 65536);
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, ct);
        return payload;
    }
}