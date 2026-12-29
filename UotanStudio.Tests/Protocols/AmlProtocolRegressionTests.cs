using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Amlogic;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AmlProtocolRegressionTests
{
    [Theory]
    [InlineData(18)]
    [InlineData(512)]
    public async Task AmlcBootAsync_ValidCommandAndEnd_AcknowledgesAfterTrailer(int length)
    {
        var transport = new BootTransport();
        transport.Replies.Enqueue(Command(length));
        transport.Replies.Enqueue(Okay());
        transport.Replies.Enqueue(Okay());
        transport.Replies.Enqueue(Command(length, 1));
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await session.AmlcBootAsync(fip, TestContext.Current.CancellationToken);

        Assert.Equal(new (byte, ushort, ushort)[] { (0x50, 512, 0), (0x60, 0, 3), (0x60, 0, 511), (0x50, 512, 0) },
            transport.Controls);
        var trailer = new byte[512];
        "AMLS"u8.CopyTo(trailer);
        trailer[4] = 7;
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(8), 0x04030201);
        Assert.Collection(transport.Writes,
            ack => Assert.Equal(Okay(), ack),
            data => Assert.Equal(new byte[] { 1, 2, 3, 4 }, data),
            packet => Assert.Equal(trailer, packet),
            ack => Assert.Equal(Okay(), ack));
        Assert.Empty(transport.Replies);
    }

    [Theory]
    [InlineData(17, 0, 4, 0, false)]
    [InlineData(19, 0, 4, 0, false)]
    [InlineData(511, 0, 4, 0, false)]
    [InlineData(512, 0, 4, 0, true)]
    [InlineData(18, 1, 4, 0, false)]
    [InlineData(512, 2, 4, 0, false)]
    [InlineData(512, 0, 0, 0, false)]
    [InlineData(512, 0, 5, 0, false)]
    [InlineData(512, 0, 4, 128, false)]
    public async Task AmlcBootAsync_InvalidFirstCommand_RejectsBeforeAck(int length, int type, int size, int flags,
        bool corruptTag)
    {
        var transport = new BootTransport();
        var request = Command(512, (byte)type);
        request[8] = (byte)size;
        request[16] = (byte)flags;
        if (corruptTag)
        {
            request[3] = (byte)'S';
        }

        transport.Replies.Enqueue(request[..length]);
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.AmlcBootAsync(fip, TestContext.Current.CancellationToken));

        Assert.Single(transport.Controls);
        Assert.Empty(transport.Writes);
        Assert.Equal(0, fip.Position);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(15, true)]
    [InlineData(16, false)]
    [InlineData(16, true)]
    public async Task AmlcBootAsync_TruncatedOrFailedStatus_StopsBeforeNextCommand(int length, bool trailer)
    {
        var transport = new BootTransport();
        transport.Replies.Enqueue(Command(512));
        if (trailer)
        {
            transport.Replies.Enqueue(Okay());
        }

        var reply = Okay()[..length];
        if (length == 16)
        {
            "FAIL"u8.CopyTo(reply);
        }

        transport.Replies.Enqueue(reply);
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.AmlcBootAsync(fip, TestContext.Current.CancellationToken));

        Assert.Equal(trailer ? 3 : 2, transport.Writes.Count);
        Assert.Equal(trailer ? 3 : 2, transport.Controls.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AmlcBootAsync_ShortHostWrite_StopsAtFailedTransfer(int failAt)
    {
        var transport = new BootTransport { ShortWriteAt = failAt };
        transport.Replies.Enqueue(Command(512));
        transport.Replies.Enqueue(Okay());
        transport.Replies.Enqueue(Okay());
        transport.Replies.Enqueue(Command(512, 1));
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.AmlcBootAsync(fip, TestContext.Current.CancellationToken));

        Assert.Equal(failAt, transport.Writes.Count);
        Assert.Equal(failAt, transport.Controls.Count);
    }

    [Fact]
    public async Task AmlcBootAsync_InvalidEndSignature_DoesNotConfirmHandoff()
    {
        var transport = new BootTransport();
        transport.Replies.Enqueue(Command(512));
        transport.Replies.Enqueue(Okay());
        transport.Replies.Enqueue(Okay());
        var end = Command(18, 1);
        end[0] = 0;
        transport.Replies.Enqueue(end);
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.AmlcBootAsync(fip, TestContext.Current.CancellationToken));

        Assert.Empty(transport.Replies);
        Assert.Equal(3, transport.Writes.Count);
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(3, 0)]
    public async Task AmlcBootAsync_NotBootRom_RejectsBeforeStart(int major, int minor)
    {
        var transport = new BootTransport { Identity = [(byte)major, (byte)minor, 0, 0] };
        var session = await IdentifyAsync(transport);
        using var fip = new MemoryStream([1, 2, 3, 4]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.AmlcBootAsync(fip, TestContext.Current.CancellationToken));

        Assert.Empty(transport.Controls);
        Assert.Empty(transport.Writes);
    }

    [Theory]
    [InlineData(false, "10000000")]
    [InlineData(true, "01000000")]
    public async Task MediaWriteAsync_SecondChunkRetry_UsesSelectedSequenceAndRestartsNextPartition(bool unitStep, string secondSequence)
    {
        var options = unitStep
            ? new AmlogicFlashOptions { MediaSequencePolicy = AmlogicMediaSequencePolicy.Step1 }
            : new AmlogicFlashOptions();
        var transport = new BootTransport { Identity = [3, 0, 0, 0] };
        transport.Replies.Enqueue("OK!!"u8.ToArray());
        transport.Replies.Enqueue("FAIL"u8.ToArray());
        transport.Replies.Enqueue("OK!!"u8.ToArray());
        transport.Replies.Enqueue("OK!!"u8.ToArray());
        var session = await IdentifyAsync(transport);
        var bytes = new byte[0x10000 + 3];
        bytes[0] = 0x7B;
        bytes[^3] = 1;
        bytes[^2] = 2;
        bytes[^1] = 3;
        using var source = new MemoryStream(bytes);
        using var next = new MemoryStream([0xA5]);

        await session.MediaWriteAsync(source, bytes.Length, options.MediaSequencePolicy, null, TestContext.Current.CancellationToken);
        await session.MediaWriteAsync(next, 1, options.MediaSequencePolicy, null, TestContext.Current.CancellationToken);

        const string suffix = "EF000002000000000000000000000000";
        Assert.Collection(transport.ControlPayloads,
            p => Assert.Equal("0000000000000100000000007B000000" + suffix, Convert.ToHexString(p)),
            p => Assert.Equal("0000000003000000" + secondSequence + "01020300" + suffix, Convert.ToHexString(p)),
            p => Assert.Equal("0100000003000000" + secondSequence + "01020300" + suffix, Convert.ToHexString(p)),
            p => Assert.Equal("000000000100000000000000A5000000" + suffix, Convert.ToHexString(p)));
        Assert.All(transport.Controls, c => Assert.Equal(((byte)0x32, (ushort)1, (ushort)0xFFFF), c));
        Assert.Collection(transport.Writes,
            p => Assert.Equal(bytes[..0x10000], p),
            p => Assert.Equal(new byte[] { 1, 2, 3 }, p),
            p => Assert.Equal(new byte[] { 1, 2, 3 }, p),
            p => Assert.Equal(new byte[] { 0xA5 }, p));
        Assert.Empty(transport.Replies);
    }

    [Fact]
    public async Task MediaWriteAsync_RetryBudgetExhausted_DoesNotSendNextChunk()
    {
        var transport = new BootTransport { Identity = [3, 0, 0, 0] };
        transport.Replies.Enqueue("FAIL"u8.ToArray());
        transport.Replies.Enqueue("FAIL"u8.ToArray());
        transport.Replies.Enqueue("FAIL"u8.ToArray());
        var session = await IdentifyAsync(transport);
        using var source = new MemoryStream(new byte[0x10001]);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() => session.MediaWriteAsync(source, 0x10001,
            AmlogicMediaSequencePolicy.Step1, null, TestContext.Current.CancellationToken));

        Assert.Equal(0x10000L, source.Position);
        Assert.Equal(new byte[] { 0, 1, 2 }, transport.ControlPayloads.Select(p => p[0]));
        Assert.All(transport.ControlPayloads, p => Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(8))));
        Assert.Empty(transport.Replies);
    }

    [Fact]
    public void Validate_UndefinedMediaSequencePolicy_RefusesConfirmedFlash()
    {
        var options = new AmlogicFlashOptions
        {
            FlashConfirmation = "FLASH",
            MediaSequencePolicy = (AmlogicMediaSequencePolicy)2
        };

        var error = Assert.Throws<InvalidOperationException>(options.Validate);

        Assert.Contains(nameof(AmlogicFlashOptions.MediaSequencePolicy), error.Message, StringComparison.Ordinal);
    }

    private static async Task<AmlogicSession> IdentifyAsync(BootTransport transport)
    {
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        return session;
    }

    private static byte[] Command(int length, byte type = 0)
    {
        var command = new byte[length];
        "AMLC"u8.CopyTo(command);
        command[4] = 7;
        command[8] = 4;
        command[17] = type;
        return command;
    }

    private static byte[] Okay()
    {
        var result = new byte[16];
        "OKAY"u8.CopyTo(result);
        return result;
    }

    private sealed class BootTransport : IAmlogicTransport
    {
        public ushort ProductId => 0xC003;
        public int ShortWriteAt { get; init; }
        public byte[] Identity { get; init; } = [0, 7, 0, 16];
        public Queue<byte[]> Replies { get; } = new();
        public List<byte[]> Writes { get; } = [];
        public List<(byte, ushort, ushort)> Controls { get; } = [];
        public List<byte[]> ControlPayloads { get; } = [];

        public Task<int> ControlInAsync(byte request, ushort value, ushort index, Memory<byte> buffer, int timeoutMs,
            CancellationToken cancellationToken)
        {
            Assert.Equal(0x20, request);
            Identity.AsSpan().CopyTo(buffer.Span);
            return Task.FromResult(Identity.Length);
        }

        public Task<int> ControlOutAsync(byte request, ushort value, ushort index, ReadOnlyMemory<byte> data,
            int timeoutMs, CancellationToken cancellationToken)
        {
            Controls.Add((request, value, index));
            ControlPayloads.Add(data.ToArray());
            return Task.FromResult(data.Length);
        }

        public Task<int> BulkWriteAsync(ReadOnlyMemory<byte> data, int timeoutMs, CancellationToken cancellationToken)
        {
            Writes.Add(data.ToArray());
            return Task.FromResult(Writes.Count == ShortWriteAt ? data.Length - 1 : data.Length);
        }

        public Task<int> BulkReadAsync(Memory<byte> buffer, int timeoutMs, CancellationToken cancellationToken)
        {
            var reply = Replies.Dequeue();
            reply.AsSpan().CopyTo(buffer.Span);
            return Task.FromResult(reply.Length);
        }
    }
}