using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkIoTBootTests
{
    [Theory]
    [InlineData(0x2523)]
    [InlineData(0x2625)]
    [InlineData(0x7682)]
    [InlineData(0x7686)]
    [InlineData(0x5932)]
    public async Task InitializeLegacyIoTAsync_ChipDatabase_SelectsMatchingRecordAndReadsNor(ushort hardwareCode)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue(BootReplies(hardwareCode, 0x800000));
        await session.InitializeAsync(token);
        transport.Script.Writes.Clear();

        await session.InitializeLegacyIoTAsync(Stages(hardwareCode), true, token);

        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
        Assert.Equal(new MtkLegacyIoTStorageInfo(hardwareCode, 0x800000, 0x1234) { BaseAddress = 0x10000000 }, session.LegacyIoTStorage);
        Assert.Equal(hardwareCode == 0x2625 ? 4 : 2, transport.ZeroLengthPackets);
        var writes = transport.Script.Writes;
        Assert.Equal(new byte[] { 0xD9 }, writes[0]);
        Assert.Equal(new byte[] { 0, 0, 0, 4 }, writes[2]);
        Assert.Equal(new byte[] { 1, 2, 3, 0 }, writes[5]);
        var record = Assert.Single(writes, bytes => bytes.Length == 36);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, record[17..23]);
        Assert.Equal(0xBA, record[35]);
        Assert.Equal(new byte[] { hardwareCode == 0x2625 ? (byte)0x80 : (byte)0x5A }, writes[^1]);
    }

    [Fact]
    public async Task InitializeLegacyIoTAsync_Mt6261_UploadsBothAgentsJumpsToFirstAndCompletesLoopback()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue(BootReplies(0x6261, 0x400000));
        await session.InitializeAsync(token);
        transport.Script.Writes.Clear();

        await session.InitializeLegacyIoTAsync(Stages(0x6261), true, token);

        Assert.Equal(MtkSessionState.LegacyIoTStorageReady, session.State);
        Assert.Equal(new MtkLegacyIoTStorageInfo(0x6261, 0x400000, 0xABCD), session.LegacyIoTStorage);
        Assert.Equal(2, transport.ZeroLengthPackets);
        var writes = transport.Script.Writes;
        Assert.Equal(new byte[] { 0xD7 }, writes[0]);
        Assert.Equal(new byte[] { 0, 0, 0, 2 }, writes[3]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, writes[4]);
        Assert.Equal(new byte[] { 0xD7 }, writes[5]);
        Assert.Equal(new byte[] { 0, 0, 0x20, 0 }, writes[6]);
        Assert.Equal(new byte[] { 0xD5 }, writes[10]);
        Assert.Equal(new byte[] { 0, 0, 0x10, 0 }, writes[11]);
        Assert.Equal(13, writes.Count(b => b.Length == 36));
        Assert.Equal(new byte[] { 0xD2, 1, 1 }, writes[^260]);
        Assert.Equal(Loopback(), writes.TakeLast(256).SelectMany(bytes => bytes).ToArray());
    }

    [Theory]
    [InlineData(0x6261, false, typeof(UnauthorizedAccessException))]
    [InlineData(0x6255, true, typeof(NotSupportedException))]
    [InlineData(0x2523, true, typeof(ArgumentException))]
    public async Task InitializeLegacyIoTAsync_RefusedBeforeUpload_PreservesBootloader(ushort hardwareCode,
        bool confirmed, Type expectedError)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue(Identity(hardwareCode));
        await session.InitializeAsync(token);
        transport.Script.Writes.Clear();

        await Assert.ThrowsAsync(expectedError, () => session.InitializeLegacyIoTAsync(Stages(0x6261), confirmed, token));

        Assert.Empty(transport.Script.Writes);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    [Theory]
    [InlineData(0x6261, 0)]
    [InlineData(0x2523, 0)]
    [InlineData(0x6261, 0x400000)]
    public async Task InitializeLegacyIoTAsync_EmptyNorOrFailedFinalEcho_FaultsWithoutInventory(ushort hardwareCode,
        uint capacity)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        var replies = BootReplies(hardwareCode, capacity);
        if (capacity != 0)
        {
            replies[^1] = 0;
        }
        transport.Script.Enqueue(replies);
        await session.InitializeAsync(token);

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.InitializeLegacyIoTAsync(Stages(hardwareCode), true, token));

        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    [Fact]
    public async Task InitializeLegacyIoTAsync_SlaChallengeWithoutProvider_StopsBeforeAgentData()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue([.. Identity(0x6261), 0xD7, 0, 0, 0x10, 0, 0, 0, 0, 4, 0, 0, 0, 2, 0x1D, 0x0D]);
        await session.InitializeAsync(token);
        transport.Script.Writes.Clear();

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.InitializeLegacyIoTAsync(Stages(0x6261), true, token));

        Assert.Equal(0x1D0Du, error.Status);
        Assert.Equal(4, transport.Script.Writes.Count);
        Assert.Equal(0, transport.ZeroLengthPackets);
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    [Fact]
    public async Task InitializeLegacyIoTAsync_CancelDuringEnvironmentRequest_FaultsBeforeAgentUpload()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue(Identity(0x2523));
        await session.InitializeAsync(cancellation.Token);
        transport.Script.Writes.Clear();
        transport.Script.OnWrite = _ =>
        {
            cancellation.Cancel();
            return [];
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.InitializeLegacyIoTAsync(Stages(0x2523), true, cancellation.Token));

        Assert.Equal(new byte[] { 0xD9 }, Assert.Single(transport.Script.Writes));
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    [Fact]
    public async Task InitializeLegacyIoTAsync_UnknownChipId_DoesNotSendDatabaseRecord()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new BootTransport();
        using var session = new MtkSession(transport);
        transport.Script.Enqueue(BootReplies(0x2523, 0x400000));
        await session.InitializeAsync(token);
        var stages = Stages(0x2523);
        stages[2] = new(0, 0, new byte[36]);

        await Assert.ThrowsAsync<MtkProtocolException>(() => session.InitializeLegacyIoTAsync(stages, true, token));

        Assert.DoesNotContain(transport.Script.Writes, bytes => bytes.Length == 36);
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.LegacyIoTStorage);
    }

    internal static MtkIoTStage[] Stages(ushort hardwareCode)
    {
        var first = new MtkIoTStage(0x1000, 2, new byte[] { 1, 2, 3, 4 });
        if (hardwareCode == 0x6261)
        {
            return [first, new(0x2000, 0, new byte[] { 5, 6 }), new(0, 0, new byte[0x2520])];
        }
        var database = new byte[72];
        new byte[] { 1, 2, 3, 4, 5, 6 }.CopyTo(database, 36 + 17);
        database[^1] = 0xBA;
        return [new(0x3000, 0, new byte[] { 1, 2, 3 }), first, new(0, 0, database), new(0, 0, new byte[36])];
    }

    private static byte[] Identity(ushort code) =>
    [
        0x5F, 0xF5, 0xAF, 0xFA, 0xFD, (byte)(code >> 8), (byte)code, 0, 0,
        0xFC, .. new byte[8], 0xD8, .. new byte[6], 1, 5
    ];

    private static byte[] Loopback() => Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();

    internal static byte[] BootReplies(ushort hardwareCode, uint capacity)
    {
        byte[] first = [0xD7, 0, 0, 0x10, 0, 0, 0, 0, 4, 0, 0, 0, 2, 0, 0, 6, 2, 0, 0];
        byte[] jump = [0xD5, 0, 0, 0x10, 0, 0, 0, 0xC0];
        if (hardwareCode == 0x6261)
        {
            byte[] second = [0xD7, 0, 0, 0x20, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 6, 5, 0, 0];
            var nor = new byte[54];
            BinaryPrimitives.WriteUInt16BigEndian(nor.AsSpan(6), 0xABCD);
            BinaryPrimitives.WriteUInt32BigEndian(nor.AsSpan(8), capacity);
            return
            [
                .. Identity(hardwareCode), .. first, .. second, .. jump, 1, 2, 3, 0x5A,
                .. Enumerable.Repeat((byte)0x69, 12), 0x5A, 0xA5, 0x69, 0, 0, 0x0C, 0xA2,
                .. nor, .. new byte[35 + 44 + 30 + 24], 0x5A, 0x5A, .. new byte[8], 0xC1,
                0xA5, .. new byte[28], 0x5A, .. new byte[28], 0x5A, 0xC0, 0x5A, .. Loopback()
            ];
        }
        var info = new byte[62];
        BinaryPrimitives.WriteUInt32BigEndian(info, 0x10000000);
        BinaryPrimitives.WriteUInt32BigEndian(info.AsSpan(4), capacity);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(8), 0x1234);
        byte[] nvdm = hardwareCode == 0x2625 ? [0x5A, .. new byte[8]] : [];
        return
        [
            .. Identity(hardwareCode), 0xD9, 0, 0, 0x30, 0, 0, 0, 0, 4, 4, 0, 0xA0, 0, 0, 0, 0x10, 0,
            0, 0, 2, 2, 0, 0, .. new byte[6 + 5 * 2 + 6 + 6], .. first, .. jump,
            0x0C, 0x3F, 0xF3, 0x5A, 0x69, 0x69, 1, 2, 3, 4, 5, 6, 0x5A, .. new byte[4], .. info, 0x5A, .. nvdm
        ];
    }

    internal sealed class BootTransport : ICommTransport, ICommTransportZeroLengthWrite
    {
        internal ScriptedCommTransport Script { get; } = new();
        internal int ZeroLengthPackets { get; private set; }
        public bool IsConnected => Script.IsConnected;
        public void Connect() => Script.Connect();
        public void Disconnect() => Script.Disconnect();
        public void Reset() => Script.Reset();
        public void Dispose() => Script.Dispose();
        public Stream GetStream() => Script.GetStream();
        public int Read(byte[] buffer, int offset, int length, int timeoutMs) => Script.Read(buffer, offset, length, timeoutMs);
        public long Write(byte[] data, int offset, int length, int timeoutMs) => Script.Write(data, offset, length, timeoutMs);
        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default) =>
            Script.ReadAsync(buffer, offset, length, timeoutMs, cancellationToken);
        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default) =>
            Script.WriteAsync(data, offset, length, timeoutMs, cancellationToken);
        public Task WriteZeroLengthPacketAsync(int timeoutMs, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ZeroLengthPackets++;
            return Task.CompletedTask;
        }
    }
}