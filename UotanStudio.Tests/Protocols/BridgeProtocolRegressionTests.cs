using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class BridgeProtocolRegressionTests
{
    [Theory]
    [InlineData("Offline")]
    [InlineData("Unauthorized")]
    [InlineData("Connected")]
    public void HdcTargetListOwns_MixedCaseKey_RequiresExactServerIdentity(string state)
    {
        var targets = HdcTargetInfo.Parse($"AbC123 USB {state} Phone\n");

        Assert.True(DebugBridgeSessionOpener.HdcTargetListOwns(targets, "AbC123"));
        Assert.False(DebugBridgeSessionOpener.HdcTargetListOwns(targets, "abc123"));
        Assert.True(DebugBridgeSessionOpener.HdcTargetListOwns(targets, null));
        Assert.False(DebugBridgeSessionOpener.HdcTargetListOwns([], null));
    }

    [Fact(Timeout = 15000)]
    public async Task DirectRead_SlowConsumer_HoldsOnlyItsOwnCreditUntilDequeue()
    {
        var token = TestContext.Current.CancellationToken;
        using var transport = Peer();
        using var connection = new AdbConnection(transport, AdbAuthentication.CreateNew());
        await ConnectAsync(connection, token);
        await using var slow = connection.OpenStream("sync:");
        await using var fast = connection.OpenStream("shell:id");
        Deliver(transport, AdbCommand.Okay, 71, slow.LocalId);
        Deliver(transport, AdbCommand.Wrte, 71, slow.LocalId, [1, 2]);
        Deliver(transport, AdbCommand.Okay, 72, fast.LocalId);
        Deliver(transport, AdbCommand.Wrte, 72, fast.LocalId, [3]);

        Assert.Equal(new byte[] { 3 }, await fast.ReadAsync(token));
        Assert.Equal(new[] { (fast.LocalId, 72u) }, Replies(transport, "OKAY"));
        Assert.True(slow.TryRead(out var chunk));
        Assert.Equal(new byte[] { 1, 2 }, chunk);
        Assert.False(slow.TryRead(out _));
        Assert.Equal(new[] { (fast.LocalId, 72u), (slow.LocalId, 71u) }, Replies(transport, "OKAY"));

        Deliver(transport, AdbCommand.Wrte, 71, slow.LocalId, [4]);
        Assert.Equal(new byte[] { 4 }, slow.Read(5000));
        Assert.Null(slow.Read(0));
        Assert.Equal(new[] { (fast.LocalId, 72u), (slow.LocalId, 71u), (slow.LocalId, 71u) }, Replies(transport, "OKAY"));
    }

    [Fact(Timeout = 15000)]
    public async Task DirectRead_Overflow_ClosesOnlyRejectedStreamAndNeverAcknowledgesDiscardedData()
    {
        var token = TestContext.Current.CancellationToken;
        using var transport = Peer();
        using var connection = new AdbConnection(transport, AdbAuthentication.CreateNew());
        await ConnectAsync(connection, token);
        await using var slow = connection.OpenStream("sync:", receiveBudgetBytes: 2, writePermitWaitMs: 1000);
        await using var other = connection.OpenStream("shell:id");
        Deliver(transport, AdbCommand.Okay, 51, slow.LocalId);
        Deliver(transport, AdbCommand.Wrte, 51, slow.LocalId, [1, 2]);
        Deliver(transport, AdbCommand.Wrte, 51, slow.LocalId, [3]);
        Deliver(transport, AdbCommand.Okay, 52, other.LocalId);
        Deliver(transport, AdbCommand.Wrte, 52, other.LocalId, [4]);

        Assert.Equal(new byte[] { 4 }, await other.ReadAsync(token));
        Assert.True(slow.IsFaulted);
        Assert.Equal(new byte[] { 1, 2 }, await slow.ReadAsync(token));
        await Assert.ThrowsAsync<IOException>(() => slow.ReadAsync(token).AsTask());
        Assert.Equal(new[] { (slow.LocalId, 51u) }, Replies(transport, "CLSE"));
        Assert.Equal(new[] { (other.LocalId, 52u) }, Replies(transport, "OKAY"));
    }

    [Theory(Timeout = 15000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sync_OverlongUtf8Request_RejectsBeforeOpeningService(bool v2)
    {
        var token = TestContext.Current.CancellationToken;
        using var transport = Peer(v2);
        using var connection = new AdbConnection(transport, AdbAuthentication.CreateNew());
        await ConnectAsync(connection, token);
        await using var sync = new AdbSyncClient(connection);
        var path = new string('a', 1022) + "文";
        var writesBefore = transport.Writes.Count;

        await Assert.ThrowsAsync<InvalidDataException>(() => sync.StatAsync(path, token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => sync.Stat64Async(path, token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => sync.ListAsync(path, token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => sync.List64Async(path, token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => sync.PullStreamAsync(path, Stream.Null, token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => sync.PullAsync(path, string.Empty, token).AsTask());
        var pushPath = v2 ? path : new string('a', 1019);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            sync.PushAsync(string.Empty, pushPath, cancellationToken: token).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            sync.PushStreamAsync(Stream.Null, pushPath, cancellationToken: token).AsTask());
        Assert.Equal(writesBefore, transport.Writes.Count);
    }

    [Theory(Timeout = 15000)]
    [InlineData(false, "SEND", ",33188")]
    [InlineData(true, "SND2", "")]
    public async Task PushStreamAsync_Exactly1024Bytes_CountsModeOnlyForLegacySend(bool v2, string command, string suffix)
    {
        var token = TestContext.Current.CancellationToken;
        using var transport = Peer(v2);
        using var connection = new AdbConnection(transport, AdbAuthentication.CreateNew());
        await ConnectAsync(connection, token);
        await using var sync = new AdbSyncClient(connection);
        var path = new string('a', 1021 - suffix.Length) + "文";
        uint localId = 0;
        transport.OnWrite = frame =>
        {
            if (frame.AsSpan().StartsWith("OPEN"u8))
            {
                localId = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4));
                return [AdbMessaging.Serialize(new AdbMessage(AdbCommand.Okay, 41, localId))];
            }

            if (frame.AsSpan().StartsWith("DONE"u8))
            {
                return [AdbMessaging.Serialize(new AdbMessage(AdbCommand.Wrte, 41, localId, [.. "OKAY"u8, 0, 0, 0, 0]))];
            }

            return [];
        };

        await sync.PushStreamAsync(Stream.Null, path, cancellationToken: token);

        var request = Assert.Single(transport.Writes, frame => frame.AsSpan().StartsWith(Encoding.ASCII.GetBytes(command)));
        Assert.Equal(1024u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4)));
        Assert.Equal(path + suffix, Encoding.UTF8.GetString(request, 8, 1024));
        Assert.Equal(v2 ? 1044 : 1032, request.Length);
    }

    [Fact]
    public void ServerPush_OverlongModeAndPath_RejectsBeforeConnecting()
    {
        var server = new AdbServerServices("offline", port: 1);
        Assert.Throws<InvalidDataException>(() => server.Push("unused", new string('a', 1019)));
    }

    private static ScriptedCommTransport Peer(bool v2 = false)
    {
        var transport = new ScriptedCommTransport();
        var features = v2 ? "stat_v2,ls_v2,sendrecv_v2" : "shell_v2";
        Deliver(transport, AdbCommand.Cnxn, AdbConstants.ProtocolVersion, AdbConstants.MaxPayload,
            Encoding.UTF8.GetBytes("device::features=" + features));
        return transport;
    }

    private static async Task ConnectAsync(AdbConnection connection, CancellationToken token)
    {
        await connection.ConnectAsync(token);
        Assert.True(await connection.WaitForPeerAsync(5000, token));
    }

    private static void Deliver(ScriptedCommTransport transport, AdbCommand command, uint remoteId, uint localId,
        byte[]? payload = null) => transport.Enqueue(AdbMessaging.Serialize(new AdbMessage(command, remoteId, localId, payload)));

    private static (uint Local, uint Remote)[] Replies(ScriptedCommTransport transport, string command) =>
        [.. transport.Writes.Where(frame => frame.Length == 24 && Encoding.ASCII.GetString(frame, 0, 4) == command)
            .Select(frame => (BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4)),
                BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(8))))];
}