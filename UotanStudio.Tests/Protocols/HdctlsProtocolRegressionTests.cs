using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Tls;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Transports.Tcp;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HdctlsProtocolRegressionTests
{
    [Fact]
    public void HandshakeFeatures_EncryptionIsOptInAndTcpOnly()
    {
        Assert.DoesNotContain("encrypt_tcp", Features("TCP", false));
        Assert.DoesNotContain("encrypt_tcp", Features("USB", true));
        Assert.Contains("encrypt_tcp", Features("TCP", true));

        static string[] Features(string type, bool required)
            => HdcCapabilities.Decode(HdcConnection.BuildHandshakeCapabilities(type, "win", required))["supportfeatures"].Split(',');
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task Connect_UnexpectedPlaintextState_RejectsBeforeSendingCredentials(int state)
    {
        using var guard = Guard();
        var token = guard.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var transport = new HdcTcpTransport("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, requireEncryption: true);
        using var peer = await listener.AcceptTcpClientAsync(token);
        using var connection = new HdcConnection(transport, HdcAuthentication.CreateNew());
        var wire = peer.GetStream();
        var connect = connection.ConnectAsync(token);
        var hello = await ReadHandshakeAsync(wire, 0, token);
        Assert.Contains("encrypt_tcp", HdcCapabilities.Decode(hello)["supportfeatures"].Split(','));
        await wire.WriteAsync(Handshake((byte)state, HdcCapabilities.Encode(new Dictionary<string, string>
        {
            ["authtype"] = "1",
            ["daemonauthstatus"] = "SUCCESS",
        })), token);

        await Assert.ThrowsAsync<InvalidDataException>(() => connect);
        Assert.False(connection.IsConnected);
        Assert.False(transport.IsConnected);
        Assert.Equal(0, await wire.ReadAsync(new byte[1], token));
    }

    [Fact]
    public void DecryptTcpPsk_InvalidEnvelopeOrWrongLength_RejectsKey()
    {
        using var rsa = RSA.Create(3072);
        using var authentication = new HdcAuthentication(rsa);
        Assert.Throws<InvalidDataException>(() => authentication.DecryptTcpPsk("AAAA"u8));
        var shortKey = rsa.Encrypt(new byte[31], RSAEncryptionPadding.OaepSHA1);
        var wrapped = Encoding.ASCII.GetBytes(Convert.ToBase64String(shortKey));
        Assert.Throws<CryptographicException>(() => authentication.DecryptTcpPsk(wrapped));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Connect_PskFlights_OnlyVerifiedTlsCarriesAuthorization(bool corruptFinished, bool finalEnvelope)
    {
        using var guard = Guard();
        var token = guard.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var transport = new HdcTcpTransport("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, requireEncryption: true);
        using var peer = await listener.AcceptTcpClientAsync(token);
        using var connection = new HdcConnection(transport, HdcAuthentication.CreateNew());
        var wire = peer.GetStream();
        var connect = connection.ConnectAsync(token);
        var hello = await ReadHandshakeAsync(wire, 0, token);
        Assert.Contains("encrypt_tcp", HdcCapabilities.Decode(hello)["supportfeatures"].Split(','));
        var challenge = HdcCapabilities.Encode(new Dictionary<string, string> { ["authtype"] = "1", ["encrypttcp"] = "1" });
        await wire.WriteAsync(Handshake(3, challenge), token);
        var publicKey = Encoding.UTF8.GetString(await ReadHandshakeAsync(wire, 3, token)).Split('\f');
        Assert.Equal(2, publicKey.Length);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKey[1]);
        var key = RandomNumberGenerator.GetBytes(32);
        var encrypted = rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA1);
        await wire.WriteAsync(Handshake(6, Encoding.ASCII.GetBytes(Convert.ToBase64String(encrypted))), token);

        using var configuration = TlsConfiguration.CreateServer(new TlsServerOptions
        {
            EnabledProtocols = TlsProtocols.Tls13,
            CipherSuites = [TlsCipherSuite.TLS_AES_128_GCM_SHA256],
            AllowResumption = false,
            PskKeyResolver = (_, _) => ValueTask.FromResult<ReadOnlyMemory<byte>?>(key),
        });
        using var engine = new TlsEngine(configuration);
        var clientHello = await ReadHandshakeAsync(wire, 6, token);
        Assert.Equal(TlsEngineStatus.NeedsPreSharedKey, engine.Handshake(clientHello, out var consumed));
        Assert.Equal("Client_identity"u8.ToArray(), engine.PskIdentity.ToArray());
        engine.SetPreSharedKey(key);
        Assert.Equal(TlsEngineStatus.NeedMoreData, engine.Handshake(clientHello.AsSpan(consumed), out _));
        var output = new byte[65536];
        engine.DrainPendingOutput(output, out var size);
        Assert.True(size > 0);
        if (corruptFinished)
        {
            output[size - 1] ^= 1;
        }

        await wire.WriteAsync(Handshake(6, output[..size]), token);
        if (corruptFinished)
        {
            await Assert.ThrowsAnyAsync<IOException>(() => connect);
            Assert.False(connection.IsConnected);
            Assert.False(transport.IsConnected);
            return;
        }

        var finish = await ReadHandshakeAsync(wire, 6, token);
        Assert.Equal(TlsEngineStatus.Complete, engine.Handshake(finish, out _));
        Assert.Equal("Client_identity"u8.ToArray(), engine.PskIdentity.ToArray());
        Assert.Equal(TlsCipherSuite.TLS_AES_128_GCM_SHA256, engine.NegotiatedCipherSuite);
        if (finalEnvelope)
        {
            Assert.Equal(TlsEngineStatus.Complete, engine.Write([], output, out size));
            await wire.WriteAsync(Handshake(6, output[..size]), token);
        }

        var success = Handshake(4, HdcCapabilities.Encode(new Dictionary<string, string>
        {
            ["devname"] = "secure-loopback",
            ["daemonauthstatus"] = "SUCCESS",
        }));
        var close = HdcDaemonCodec.Encode(new HdcMessage(HdcCommand.ChannelClose, 0, 0, [1]));
        Assert.Equal(TlsEngineStatus.Complete, engine.Write([.. success, .. close], output, out size));
        await wire.WriteAsync(output.AsMemory(0, size), token);
        await connect;
        Assert.True(connection.IsConnected);
        Assert.Throws<InvalidOperationException>(transport.Reset);
        Assert.True(transport.IsEncrypted);
        Assert.Equal("secure-loopback", connection.PeerCapabilities["devname"]);
        var header = new byte[5];
        await wire.ReadExactlyAsync(header, token);
        Assert.Equal(23, header[0]);
        var record = new byte[5 + BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3))];
        header.CopyTo(record, 0);
        await wire.ReadExactlyAsync(record.AsMemory(5), token);
        Assert.Equal(TlsEngineStatus.Complete, engine.Read(record, output, out _, out size));
        var reply = HdcDaemonCodec.Decode(output.AsSpan(0, size));
        Assert.Equal(HdcCommand.ChannelClose, reply.Command);
        Assert.Equal(new byte[] { 0 }, reply.Payload);
    }

    private static CancellationTokenSource Guard()
    {
        var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(20));
        return guard;
    }

    private static byte[] Handshake(byte state, byte[] payload)
        => HdcDaemonCodec.Encode(new HdcMessage(HdcCommand.Handshake, 0, 0,
            HdcDaemonCodec.Handshake(state, 0, string.Empty, payload, HdcConnection.ClientVersion)));

    private static async Task<byte[]> ReadHandshakeAsync(Stream wire, byte state, CancellationToken token)
    {
        var header = new byte[11];
        await wire.ReadExactlyAsync(header, token);
        var (metadata, payload) = HdcDaemonCodec.ReadHeader(header);
        var body = new byte[metadata + payload];
        await wire.ReadExactlyAsync(body, token);
        var message = HdcDaemonCodec.Decode(header, body);
        Assert.Equal(HdcCommand.Handshake, message.Command);
        Assert.Equal(0u, message.ChannelId);
        var handshake = HdcDaemonCodec.ReadHandshake(message.Payload ?? []);
        Assert.Equal(state, handshake.State);
        if (state != 0)
        {
            Assert.Equal(0u, handshake.SessionId);
        }

        return handshake.Buffer;
    }
}