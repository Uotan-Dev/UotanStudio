using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Transports.Abstractions;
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
        transport.Enqueue(Header(data.Length));
        transport.Enqueue(data[..512]);
        transport.Enqueue(data[512..]);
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

    [Fact]
    public async Task ReadXFlashStorageAsync_MissingCompletionStatus_AcceptsTheCompletedData()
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

        await session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token);

        Assert.Equal(data, output.ToArray());
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_ZeroCompletionProbe_SkipsTheOptionalStatusRead()
    {
        var token = TestContext.Current.CancellationToken;
        async Task<(byte[] Data, int Reads)> ReadOnceAsync(int probeTimeoutMs)
        {
            var transport = new ScriptedCommTransport();
            using var session = new MtkSession(transport);
            using var output = new MemoryStream();
            await AttachAndStartReadAsync(session, transport, token);
            var data = new byte[1024];
            data.AsSpan(0, 512).Fill(0x12);
            data.AsSpan(512).Fill(0x34);
            EnqueueFrame(transport, data);
            session.XFlashCompletionStatusProbeTimeoutMs = probeTimeoutMs;
            var reads = transport.ReadCount;

            await session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token);

            Assert.Equal(data, output.ToArray());
            Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
            return (output.ToArray(), transport.ReadCount - reads);
        }

        var (defaultData, defaultReads) = await ReadOnceAsync(500);
        var (skippedData, skippedReads) = await ReadOnceAsync(0);

        Assert.Equal(defaultData, skippedData);
        Assert.True(skippedReads < defaultReads);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_MissingCompletionStatus_SkipsTheProbeForLaterReadsInTheSession()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var first = new MemoryStream();
        using var second = new MemoryStream();
        await AttachAndStartReadAsync(session, transport, token);
        var data = new byte[1024];
        data.AsSpan(0, 512).Fill(0x12);
        data.AsSpan(512).Fill(0x34);

        EnqueueFrame(transport, data);
        var reads = transport.ReadCount;
        await session.ReadXFlashStorageAsync(1, 0, 1024, first, cancellationToken: token);
        var firstReads = transport.ReadCount - reads;

        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, data);
        reads = transport.ReadCount;
        await session.ReadXFlashStorageAsync(1, 0, 1024, second, cancellationToken: token);
        var secondReads = transport.ReadCount - reads;

        Assert.Equal(data, first.ToArray());
        Assert.Equal(data, second.ToArray());
        Assert.True(secondReads < firstReads);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_PresentCompletionStatus_KeepsProbingLaterReads()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var first = new MemoryStream();
        using var second = new MemoryStream();
        await AttachAndStartReadAsync(session, transport, token);
        var data = new byte[1024];
        data.AsSpan(0, 512).Fill(0x12);
        data.AsSpan(512).Fill(0x34);

        EnqueueFrame(transport, data);
        EnqueueFrame(transport, new byte[4]);
        var reads = transport.ReadCount;
        await session.ReadXFlashStorageAsync(1, 0, 1024, first, cancellationToken: token);
        var firstReads = transport.ReadCount - reads;

        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, new byte[4]);
        EnqueueFrame(transport, data);
        EnqueueFrame(transport, new byte[4]);
        reads = transport.ReadCount;
        await session.ReadXFlashStorageAsync(1, 0, 1024, second, cancellationToken: token);
        var secondReads = transport.ReadCount - reads;

        Assert.Equal(data, first.ToArray());
        Assert.Equal(data, second.ToArray());
        Assert.Equal(firstReads, secondReads);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashPartitionDataAsync_ChunksAtReadPacketLength()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        await AttachXFlashAgentAsync(session, transport, token);
        var area = MtkFlashAreaMap.FromXFlash(session.XFlashStorage!);
        var region = Assert.Single(area.Regions);
        Assert.Equal(1u, region.PhysicalIdentifier);
        Assert.Equal(512, area.ChunkBytes);
        var first = new byte[512];
        first.AsSpan().Fill(0x11);
        var second = new byte[512];
        second.AsSpan().Fill(0x22);
        byte[][] chunks = [first, second];
        byte[] readCommand = [0x05, 0x00, 0x01, 0x00];
        var readCommands = 0;
        var readsBefore = transport.ReadCount;
        var commandReadMarks = new List<int>();
        var requestedRanges = new List<(uint PartitionId, ulong Offset, ulong Length)>();
        transport.OnWrite = bytes =>
        {
            if (bytes.Length == 56)
            {
                requestedRanges.Add((
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)),
                    BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(16))));
            }

            if (!bytes.AsSpan().SequenceEqual(readCommand))
            {
                return [];
            }

            commandReadMarks.Add(transport.ReadCount - readsBefore);
            var chunk = chunks[readCommands++];
            return [Header(4), new byte[4], Header(4), new byte[4], Header(4), new byte[4], Header(chunk.Length), chunk];
        };
        using var output = new MemoryStream();

        await session.ReadXFlashPartitionDataOwnedAsync(1u, 0, 1024, output, null, token);

        Assert.Equal(1024L, output.Length);
        Assert.Equal(first.Concat(second).ToArray(), output.ToArray());
        Assert.Equal(2, readCommands);
        Assert.Equal(2, requestedRanges.Count);
        Assert.Equal((1u, 0UL, 512UL), requestedRanges[0]);
        Assert.Equal((1u, 512UL, 512UL), requestedRanges[1]);
        Assert.Equal(2, commandReadMarks.Count);
        var firstChunkReads = commandReadMarks[1] - commandReadMarks[0];
        var secondChunkReads = (transport.ReadCount - readsBefore) - commandReadMarks[1];
        Assert.True(secondChunkReads < firstChunkReads);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_ChunksAtReadPacketLength()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        await AttachXFlashAgentAsync(session, transport, token);
        var first = new byte[512];
        first.AsSpan().Fill(0x11);
        var second = new byte[512];
        second.AsSpan().Fill(0x22);
        byte[][] chunks = [first, second];
        byte[] readCommand = [0x05, 0x00, 0x01, 0x00];
        var readCommands = 0;
        var requestedRanges = new List<(uint PartitionId, ulong Offset, ulong Length)>();
        transport.OnWrite = bytes =>
        {
            if (bytes.Length == 56)
            {
                requestedRanges.Add((
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)),
                    BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(16))));
            }

            if (!bytes.AsSpan().SequenceEqual(readCommand))
            {
                return [];
            }

            var chunk = chunks[readCommands++];
            return [Header(4), new byte[4], Header(4), new byte[4], Header(4), new byte[4], Header(chunk.Length), chunk];
        };
        using var output = new MemoryStream();

        await session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token);

        Assert.Equal(first.Concat(second).ToArray(), output.ToArray());
        Assert.Equal(2, readCommands);
        Assert.Equal(2, requestedRanges.Count);
        Assert.Equal((1u, 0UL, 512UL), requestedRanges[0]);
        Assert.Equal((1u, 512UL, 512UL), requestedRanges[1]);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_RangeOutsideRegion_RejectsBeforeReading()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        await AttachXFlashAgentAsync(session, transport, token);
        using var output = new MemoryStream();
        var reads = transport.ReadCount;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadXFlashStorageAsync(1, 2097152, 512, output, cancellationToken: token));

        Assert.Equal(reads, transport.ReadCount);
        Assert.Equal(0, output.Length);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public void XFlashCompletionStatusProbeTimeout_Bounds_Accepts(int value)
    {
        using var session = new MtkSession(new ScriptedCommTransport());

        session.XFlashCompletionStatusProbeTimeoutMs = value;

        Assert.Equal(value, session.XFlashCompletionStatusProbeTimeoutMs);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_RejectedCompletionStatus_FaultsAfterDataTransfer()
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
        EnqueueFrame(transport, [1, 0, 0, 0]);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token));

        Assert.Equal((uint?)1, error.Status);
        Assert.Equal(data, output.ToArray());
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    [Fact]
    public async Task ReadXFlashStorageAsync_TransportTimeoutWithoutStatus_IsAcceptedAndLearned()
    {
        var token = TestContext.Current.CancellationToken;
        var inner = new ScriptedCommTransport();
        using var transport = new TimeoutOnEmptyTransport(inner);
        using var session = new MtkSession(transport);
        using var output = new MemoryStream();
        await AttachAndStartReadAsync(session, inner, token);
        var data = new byte[1024];
        data.AsSpan(0, 512).Fill(0x12);
        data.AsSpan(512).Fill(0x34);
        EnqueueFrame(inner, data);

        await session.ReadXFlashStorageAsync(1, 0, 1024, output, cancellationToken: token);

        Assert.Equal(data, output.ToArray());
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Fact]
    public async Task ReadXFlashPartitionDataAsync_RangeOutsideRegion_RejectsBeforeReading()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        await AttachXFlashAgentAsync(session, transport, token);
        using var output = new MemoryStream();
        var reads = transport.ReadCount;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadXFlashPartitionDataOwnedAsync(1u, 2097152, 512, output, null, token));

        Assert.Equal(reads, transport.ReadCount);
        Assert.Equal(0, output.Length);
        Assert.Equal(MtkSessionState.XFlashStorageReady, session.State);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5001)]
    public void XFlashCompletionStatusProbeTimeout_OutOfRange_Rejects(int value)
    {
        using var session = new MtkSession(new ScriptedCommTransport());

        Assert.Equal(500, session.XFlashCompletionStatusProbeTimeoutMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.XFlashCompletionStatusProbeTimeoutMs = value);
        Assert.Equal(500, session.XFlashCompletionStatusProbeTimeoutMs);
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

    private static async Task AttachXFlashAgentAsync(MtkSession session, ScriptedCommTransport transport,
        CancellationToken token, int readPacketLength = 512)
    {
        var geometry = new byte[50];
        BinaryPrimitives.WriteUInt32LittleEndian(geometry, 0x30);
        BinaryPrimitives.WriteUInt32LittleEndian(geometry.AsSpan(4), 512);
        BinaryPrimitives.WriteUInt64LittleEndian(geometry.AsSpan(8), 2097152);
        byte[] packets = [0, 4, 0, 0, 0, 2, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(packets.AsSpan(4), (uint)readPacketLength);
        foreach (var reply in new[] { geometry, packets })
        {
            EnqueueFrame(transport, new byte[4]);
            EnqueueFrame(transport, new byte[4]);
            EnqueueFrame(transport, reply);
            EnqueueFrame(transport, new byte[4]);
        }
        await session.AttachRunningXFlashAgentAsync(MtkXFlashStorageKind.Ufs, cancellationToken: token);
    }

    private static async Task AttachAndStartReadAsync(MtkSession session, ScriptedCommTransport transport,
        CancellationToken token)
    {
        await AttachXFlashAgentAsync(session, transport, token, readPacketLength: 4096);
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

    private sealed class TimeoutOnEmptyTransport(ScriptedCommTransport inner) : ICommTransport
    {
        public bool IsConnected => inner.IsConnected;

        public void Connect() => inner.Connect();

        public void Disconnect() => inner.Disconnect();

        public void Reset() => inner.Reset();

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            var count = inner.Read(buffer, offset, length, timeoutMs);
            return count > 0 ? count : throw new TimeoutException("Simulated serial read timeout.");
        }

        public async Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            var count = await inner.ReadAsync(buffer, offset, length, timeoutMs, cancellationToken).ConfigureAwait(false);
            return count > 0 ? count : throw new TimeoutException("Simulated serial read timeout.");
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs) =>
            inner.Write(data, offset, length, timeoutMs);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) =>
            inner.WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public Stream GetStream() => inner.GetStream();

        public void Dispose()
        {
        }
    }
}