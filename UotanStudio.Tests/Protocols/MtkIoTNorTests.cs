using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkIoTNorTests
{
    private const uint Capacity = 0x400000;

    [Theory]
    [InlineData(0x6261, "D600003FEFFF0000100100001000")]
    [InlineData(0x2523, "D6003FEFFF0000100100001000")]
    public async Task ReadLegacyIoTNorAsync_FinalUnalignedRange_VerifiesBothPackets(int code, string header)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, (ushort)code, token);
        using var output = new MemoryStream();
        var progress = new ByteProgress();
        var packet = new byte[4096];
        Array.Fill(packet, (byte)0xFF);
        script.Enqueue([0x5A, .. packet.AsSpan(0, 37)]);
        script.Enqueue([.. packet.AsSpan(37), 0xF0, 0, 0x77, 0, 0x77]);

        await session.ReadLegacyIoTNorAsync(Capacity - 4097, 4097, output, progress: progress, cancellationToken: token);

        Assert.Equal(Convert.FromHexString(header), script.Writes[0]);
        Assert.Equal(new byte[] { 0x5A, 0x5A }, script.Writes.Skip(1).SelectMany(bytes => bytes));
        byte[] expected = [.. packet, 0x77];
        Assert.Equal(expected, output.ToArray());
        Assert.Equal(new long[] { 4096, 4097 }, progress.Values);
        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
    }

    [Fact]
    public async Task WriteLegacyIoTNorAsync_ConfirmedAlignedRange_SendsOnlySelectedBytesAndChecksums()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        var packet = new byte[4096];
        Array.Fill(packet, (byte)1);
        var tail = new byte[512];
        tail[511] = 0xA7;
        using var source = new MemoryStream([0xFA, .. packet, .. tail, 0xFB]) { Position = 1 };
        var progress = new ByteProgress();
        script.Enqueue([0x5A, 0x69, 0x69]);

        await session.WriteLegacyIoTNorAsync(512, 4608, source, true, progress: progress, cancellationToken: token);

        Assert.Collection(script.Writes,
            bytes => Assert.Equal(Convert.FromHexString("6220080000000000000200000000000000120000001000"), bytes),
            bytes => Assert.Equal(new byte[] { 0x5A }, bytes),
            bytes => Assert.Equal(packet, bytes),
            bytes => Assert.Equal(new byte[] { 0x10, 0 }, bytes),
            bytes => Assert.Equal(new byte[] { 0x5A }, bytes),
            bytes => Assert.Equal(tail, bytes),
            bytes => Assert.Equal(new byte[] { 0, 0xA7 }, bytes));
        Assert.Equal(4609, source.Position);
        Assert.Equal(new long[] { 4096, 4608 }, progress.Values);
        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
    }

    [Fact]
    public async Task WriteLegacyIoTNorAsync_UnsafeRequests_RejectsBeforeAnyCommand()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var source = new MemoryStream(new byte[512]);
        using var unknownLength = new NonSeekableSource();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.WriteLegacyIoTNorAsync(0, 512, source, false, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.WriteLegacyIoTNorAsync(1, 512, source, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.WriteLegacyIoTNorAsync(0, 511, source, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.WriteLegacyIoTNorAsync(Capacity, 512, source, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            session.WriteLegacyIoTNorAsync(0, 512, unknownLength, true, cancellationToken: token));
        source.Position = 1;
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            session.WriteLegacyIoTNorAsync(0, 512, source, true, cancellationToken: token));

        Assert.Empty(script.Writes);
        Assert.Equal(1, source.Position);
        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
    }

    [Fact]
    public async Task ReadLegacyIoTNorAsync_InvalidRequests_LeaveTransportUntouched()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.ReadLegacyIoTNorAsync(0, 1, Stream.Null, cancellationToken: token));
        Assert.Empty(transport.Script.Writes);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancelled.Cancel();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadLegacyIoTNorAsync(-1, 1, Stream.Null, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadLegacyIoTNorAsync(0, 0, Stream.Null, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadLegacyIoTNorAsync(Capacity - 1, 2, Stream.Null, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadLegacyIoTNorAsync(1, long.MaxValue, Stream.Null, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadLegacyIoTNorAsync(0, 1, Stream.Null, 0, cancellationToken: token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.ReadLegacyIoTNorAsync(0, 1, Stream.Null, cancellationToken: cancelled.Token));

        Assert.Empty(script.Writes);
        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
    }

    [Fact]
    public async Task ReadLegacyIoTNorAsync_BadChecksum_DoesNotPublishOrAcknowledgePacket()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var output = new MemoryStream();
        script.Enqueue([0x5A, 0x23, 0, 0x24]);

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.ReadLegacyIoTNorAsync(0, 1, output, cancellationToken: token));

        Assert.Single(script.Writes);
        Assert.Equal(0, output.Length);
        Assert.Null(session.LegacyIoTStorage);
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    [Fact]
    public async Task WriteLegacyIoTNorAsync_MissingContinue_DoesNotRetryOrReportSuccess()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var source = new MemoryStream(new byte[512]);
        var progress = new ByteProgress();
        script.Enqueue([0x5A, 0x5A]);

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.WriteLegacyIoTNorAsync(0, 512, source, true, progress: progress, cancellationToken: token));

        Assert.Empty(progress.Values);
        Assert.Collection(script.Writes,
            bytes => Assert.Equal(Convert.FromHexString("6220080000000000000000000000000000020000001000"), bytes),
            bytes => Assert.Equal(new byte[] { 0x5A }, bytes),
            bytes => Assert.Equal(new byte[512], bytes),
            bytes => Assert.Equal(new byte[] { 0, 0 }, bytes));
        Assert.Null(session.LegacyIoTStorage);
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    [Fact]
    public async Task WriteLegacyIoTNorAsync_CancelAfterFirstPacket_StopsWithoutSecondPacket()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var source = new MemoryStream(new byte[4608]);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var progress = new ByteProgress(cancellation.Cancel);
        script.Enqueue([0x5A, 0x69]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.WriteLegacyIoTNorAsync(0, 4608, source, true, progress: progress, cancellationToken: cancellation.Token));

        Assert.Equal(4096, source.Position);
        Assert.Equal(4096, Assert.Single(progress.Values));
        Assert.Collection(script.Writes,
            bytes => Assert.Equal(Convert.FromHexString("6220080000000000000000000000000000120000001000"), bytes),
            bytes => Assert.Equal(new byte[] { 0x5A }, bytes),
            bytes => Assert.Equal(new byte[4096], bytes),
            bytes => Assert.Equal(new byte[] { 0, 0 }, bytes));
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    [Fact]
    public async Task ReadLegacyIoTNorAsync_DeadlineWhilePublishing_FaultsWithoutAck()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new MtkIoTBootTests.BootTransport();
        using var session = new MtkSession(transport);
        var script = await BootAsync(session, transport, 0x6261, token);
        using var output = new BlockedDestination();
        script.Enqueue([0x5A, 1, 0, 1]);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            session.ReadLegacyIoTNorAsync(0, 1, output, 100, cancellationToken: token));

        Assert.Single(script.Writes);
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    private static async Task<ScriptedCommTransport> BootAsync(MtkSession session, MtkIoTBootTests.BootTransport transport,
        ushort hardwareCode, CancellationToken token)
    {
        transport.Script.Enqueue(MtkIoTBootTests.BootReplies(hardwareCode, Capacity));
        await session.InitializeAsync(token);
        await session.InitializeLegacyIoTAsync(MtkIoTBootTests.Stages(hardwareCode), true, token);
        transport.Script.Writes.Clear();
        return transport.Script;
    }

    private sealed class ByteProgress(Action? onProgress = null) : IProgress<long>
    {
        public List<long> Values { get; } = [];

        public void Report(long value)
        {
            Values.Add(value);
            onProgress?.Invoke();
        }
    }

    private sealed class NonSeekableSource : MemoryStream
    {
        public override bool CanSeek => false;
    }

    private sealed class BlockedDestination : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Task.Delay(Timeout.Infinite, cancellationToken));
    }
}