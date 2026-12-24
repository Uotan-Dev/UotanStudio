using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Protocols.Hdc;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class HdcVendorParityTests
{
    [Fact]
    public void HeartbeatPayload_IncludesCounterAndEmptyReservedField()
    {
        Assert.Equal(new byte[] { 0x08, 0x00, 0x12, 0x00 }, HdcDaemonCodec.Heartbeat(0));
        Assert.Equal(new byte[] { 0x08, 0xAC, 0x02, 0x12, 0x00 }, HdcDaemonCodec.Heartbeat(300));
    }

    [Fact]
    public void HandshakeCapabilities_UseVendorVersionAndConnectionType()
    {
        var tcp = HdcCapabilities.Decode(HdcConnection.BuildHandshakeCapabilities("TCP", "win"));
        Assert.Equal("1", tcp["authtype"]);
        Assert.Equal("Ver: 3.3.0a,TCP,win,heartbeat", tcp["supportfeatures"]);
        var usb = HdcCapabilities.Decode(HdcConnection.BuildHandshakeCapabilities("USB", "linux"));
        Assert.Equal("Ver: 3.3.0a,USB,linux,heartbeat", usb["supportfeatures"]);
        Assert.Equal("Ver: 3.3.0a", HdcConnection.ClientVersion);
    }

    [Fact]
    public void HeartbeatSupport_RequiresPeerAdvertisedHeartbeatFeature()
    {
        Assert.True(HdcConnection.SupportsHeartbeat(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["supportfeatures"] = "Ver: 3.3.0a,USB,win,heartbeat",
        }));
        Assert.False(HdcConnection.SupportsHeartbeat(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["supportfeatures"] = "Ver: 3.3.0a,USB,win",
        }));
        Assert.False(HdcConnection.SupportsHeartbeat(new Dictionary<string, string>(StringComparer.Ordinal)));
    }

    [Fact]
    public void RemoteCommand_Marker_PrecedesPathArguments()
    {
        var directory = "host dir" + Path.DirectorySeparatorChar;
        var command = HdcServerRemoteCommand.Build("file recv", "host dir", "-z", "/data/remote file", "/local/out");
        Assert.Equal($"file recv remote -cwd \"{directory}\" -z \"/data/remote file\" /local/out", command);
    }

    [Fact(Timeout = 15000)]
    public async Task GetProp_ParamGetFailureText_IsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var exchange = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync(cancellationToken);
                var stream = client.GetStream();
                var greeting = new byte[44];
                Encoding.ASCII.GetBytes("OHOS HDC", greeting);
                await WriteFrameAsync(stream, greeting, cancellationToken);
                var reply = await ReadFrameAsync(stream, cancellationToken);
                Assert.Equal("usb-key", Encoding.UTF8.GetString(reply, 12, 32).TrimEnd('\0'));
                var command = Encoding.UTF8.GetString(await ReadFrameAsync(stream, cancellationToken));
                Assert.StartsWith("shell param get ", command, StringComparison.Ordinal);
                await WriteFrameAsync(stream, Encoding.UTF8.GetBytes("Get parameter \"persist.test\" fail\r\n"), cancellationToken);
            }, cancellationToken);
            using var server = new HdcServerClient("127.0.0.1", port);
            using var session = server.CreateSession("usb-key");
            var services = Assert.IsType<HdcDeviceServices>(session.CreateDeviceServices());
            var error = await Assert.ThrowsAsync<IOException>(async () =>
            {
                await Task.Run(() => services.GetProp("persist.test"), cancellationToken);
            });
            await exchange;
            Assert.Contains("Get parameter \"persist.test\" fail", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task WriteFrameAsync(NetworkStream stream, ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        Assert.InRange(length, 1, HdcServerClient.MaximumFrameBytes);
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return payload;
    }
}