using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MediatekProtocolRegressionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_UnconfirmedEcho_RetriesWithoutSendingIdentityCommands(bool serial)
    {
        var transport = new ScriptedCommTransport { OnWrite = bytes => [bytes] };
        using var session = new MtkSession(transport);
        if (serial)
        {
            session.NoteDescriptorlessSerial();
        }

        await Assert.ThrowsAsync<MtkProtocolException>(() => session.InitializeAsync(TestContext.Current.CancellationToken));

        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.DeviceInfo);
        Assert.Equal(Enumerable.Repeat((byte)0xA0, serial ? 6 : 5),
            transport.Writes.Select(bytes => Assert.Single(bytes)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_RetryThenFullHandshake_ReusesOnlyVerifiedIdentity(bool serial)
    {
        var token = TestContext.Current.CancellationToken;
        var echoes = serial ? 2 : 1;
        var transport = new ScriptedCommTransport
        {
            OnWrite = bytes => bytes[0] switch
            {
                0xA0 when echoes-- > 0 => [[0xA0]],
                0xA0 => [[0x5F]],
                0x0A => [[0xF5]],
                0x50 => [[0xAF]],
                0x05 => [[0xFA]],
                0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
                0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
                0xD8 => [[0xD8, 0, 0, 0, 0, 0, 0]],
                0xFE => [[1]],
                0xFF => [[2]],
                _ => throw new InvalidOperationException("Unexpected boot command.")
            }
        };
        using var session = new MtkSession(transport);
        if (serial)
        {
            session.NoteDescriptorlessSerial();
        }

        var identity = await session.InitializeAsync(token);
        var cached = await session.InitializeAsync(token);

        Assert.Equal(0x1234, identity.HardwareCode);
        Assert.Same(identity, cached);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
        byte[] expected = [0xA0, 0xA0, 0x0A, 0x50, 0x05, 0xFD, 0xFC, 0xD8, 0xFE, 0xFF];
        if (serial)
        {
            expected = [0xA0, .. expected];
        }
        Assert.Equal(expected, transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_MultiPacketFrame_AcknowledgesOnceAfterAllBytesAreWritten()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var output = new MemoryStream();
        await AttachAndStartReadAsync(session, transport, token);
        var data = new byte[1024];
        data.AsSpan(0, 512).Fill(0x12);
        data.AsSpan(512).Fill(0x34);
        EnqueueFrame(transport, data);
        EnqueueFrame(transport, new byte[4]);
        var acknowledgements = new List<long>();
        transport.OnWrite = bytes =>
        {
            if (bytes is [0, 0, 0, 0])
            {
                acknowledgements.Add(output.Length);
            }
            return [];
        };
        var reads = transport.ReadCount;

        await session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token);

        Assert.Equal(data, output.ToArray());
        Assert.Equal(1024L, Assert.Single(acknowledgements));
        Assert.Equal(3 * 2 + 1 + 2 + 2, transport.ReadCount - reads);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Theory]
    [InlineData(512, 513)]
    [InlineData(2097152, 1048577)]
    public async Task ReadXFlashStorageAsync_OutOfRangeHeader_RejectsBeforeReadingPayloadOrAcknowledging(
        int requested, int declared)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var output = new MemoryStream();
        await AttachAndStartReadAsync(session, transport, token);
        transport.Enqueue(Header(declared));
        var reads = transport.ReadCount;
        var writes = transport.Writes.Count;

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.ReadXFlashStorageAsync(1, 0, requested, output, cancellationToken: token));

        Assert.Equal(3 * 2 + 1, transport.ReadCount - reads);
        Assert.Equal(4, transport.Writes.Count - writes);
        Assert.Equal(0, output.Length);
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_TruncatedSecondPacket_DoesNotPublishOrAcknowledgePartialFrame()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var output = new MemoryStream();
        await AttachAndStartReadAsync(session, transport, token);
        transport.Enqueue(Header(1024));
        transport.Enqueue(new byte[512]);
        var writes = transport.Writes.Count;

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token));

        Assert.Equal(4, transport.Writes.Count - writes);
        Assert.Equal(0, output.Length);
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    private static async Task AttachAndStartReadAsync(MtkSession session, ScriptedCommTransport transport,
        CancellationToken token)
    {
        var geometry = new byte[50];
        BinaryPrimitives.WriteUInt32LittleEndian(geometry, 0x30);
        BinaryPrimitives.WriteUInt32LittleEndian(geometry.AsSpan(4), 512);
        BinaryPrimitives.WriteUInt64LittleEndian(geometry.AsSpan(8), 2097152);
        byte[] packets = [0, 4, 0, 0, 0, 2, 0, 0];
        foreach (var reply in new[] { geometry, packets })
        {
            EnqueueFrame(transport, new byte[4]);
            EnqueueFrame(transport, new byte[4]);
            EnqueueFrame(transport, reply);
            EnqueueFrame(transport, new byte[4]);
        }
        await session.AttachRunningXFlashAgentAsync(MtkXFlashStorageKind.Ufs, cancellationToken: token);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
    }

    private static void EnqueueFrame(ScriptedCommTransport transport, byte[] payload)
    {
        transport.Enqueue(Header(payload.Length));
        transport.Enqueue(payload);
    }

    private static byte[] Header(int length)
    {
        byte[] header = [0xEF, 0xEE, 0xEE, 0xFE, 1, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), length);
        return header;
    }
}