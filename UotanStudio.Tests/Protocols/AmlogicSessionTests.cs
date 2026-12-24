using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Amlogic;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AmlogicSessionTests
{
    private static readonly byte[] V2Identify = [0x02, 0x04, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00];
    private static readonly byte[] SplIdentify = [0x02, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00];
    private static readonly byte[] BootRomIdentify = [0x00, 0x07, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00];

    [Fact]
    public async Task Open_RejectsTheAdnlProductId()
    {
        var transport = new ScriptedTransport { ProductId = 0xC004 };

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken));
        Assert.Empty(transport.ControlOuts);
    }

    [Fact]
    public async Task Open_IdentifiesTheStageAndVersion()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);

        var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);

        Assert.Equal(AmlogicBootStage.V2Burning, session.Status.Stage);
        Assert.Equal("2-4-0-16", session.Status.VersionText);
        Assert.True(session.Status.IsWorldCup);
        Assert.False(session.Status.RequiresPassword);
        Assert.Null(session.Status.ChipId);
        Assert.Equal(0x20, transport.LastControlRequest);
    }

    [Fact]
    public async Task Open_ReadsTheChipIdOnlyAtTheBootRom()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(BootRomIdentify);
        transport.ControlInReads.Enqueue(BootRomIdentify);
        transport.ControlInReads.Enqueue(Encoding.ASCII.GetBytes("G12A\0\0\0\0\0\0\0\0"));

        var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);

        Assert.Equal(AmlogicBootStage.BootRom, session.Status.Stage);
        Assert.Equal("G12A", session.Status.ChipId);
    }

    [Fact]
    public async Task MediaWrite_IsRejectedAtTheSplBeforeAnyOutTransfer()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(SplIdentify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() => session.MediaWriteAsync(
            new MemoryStream(new byte[512]), 512, null, TestContext.Current.CancellationToken));
        Assert.Empty(transport.ControlOuts);
        Assert.Empty(transport.BulkWrites);
    }

    [Fact]
    public async Task WriteLargeMemory_SendsOneChecksummedControlPerSixtyFourKibibytePiece()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        var payload = new byte[0x12000];
        Random.Shared.NextBytes(payload);

        await session.WriteLargeMemoryAsync(0xD9000000, new MemoryStream(payload), payload.Length, null,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, transport.ControlOuts.Count);
        var first = transport.ControlOuts[0];
        Assert.Equal(0x11, first.Request);
        Assert.Equal(0x1000, first.Value);
        Assert.Equal(16, first.Index);
        Assert.Equal(0xD9000000u, BinaryPrimitives.ReadUInt32LittleEndian(first.Data));
        Assert.Equal(0x10000u, BinaryPrimitives.ReadUInt32LittleEndian(first.Data.AsSpan(4)));
        Assert.Equal(AmlogicChecksums.PieceSum(payload.AsSpan(0, 0x10000)),
            BinaryPrimitives.ReadUInt16LittleEndian(first.Data.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(first.Data.AsSpan(12)));

        var second = transport.ControlOuts[1];
        Assert.Equal(0xD9010000u, BinaryPrimitives.ReadUInt32LittleEndian(second.Data));
        Assert.Equal(0x2000u, BinaryPrimitives.ReadUInt32LittleEndian(second.Data.AsSpan(4)));
        Assert.Equal(2, second.Index);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(second.Data.AsSpan(12)));
        Assert.Equal(16 + 2, transport.BulkWrites.Count);
        Assert.Equal(0x1000, transport.BulkWrites[0].Length);
    }

    [Fact]
    public async Task WriteLargeMemory_RejectsAPartialBulkWrite()
    {
        var transport = new ScriptedTransport { BulkWriteLimit = 256 };
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() => session.WriteLargeMemoryAsync(0,
            new MemoryStream(new byte[512]), 512, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WriteLargeMemory_UsesTheShortPieceAsItsBulkBlockLength()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        var payload = new byte[100];
        Random.Shared.NextBytes(payload);

        await session.WriteLargeMemoryAsync(0xD900C000, new MemoryStream(payload), payload.Length, null,
            TestContext.Current.CancellationToken);

        var control = Assert.Single(transport.ControlOuts);
        Assert.Equal(0x11, control.Request);
        Assert.Equal(100, control.Value);
        Assert.Equal(1, control.Index);
        Assert.Equal(0xD900C000u, BinaryPrimitives.ReadUInt32LittleEndian(control.Data));
        Assert.Equal(100u, BinaryPrimitives.ReadUInt32LittleEndian(control.Data.AsSpan(4)));
        Assert.Equal(AmlogicChecksums.PieceSum(payload),
            BinaryPrimitives.ReadUInt16LittleEndian(control.Data.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(control.Data.AsSpan(12)));
        var bulk = Assert.Single(transport.BulkWrites);
        Assert.Equal(payload, bulk);
    }

    [Fact]
    public async Task WriteLargeMemory_AtTheSpl_RearmsAfterEachPiece()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(SplIdentify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        var payload = new byte[0x12000];

        await session.WriteLargeMemoryAsync(0xD9000000, new MemoryStream(payload), payload.Length, null,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, transport.RearmCount);
    }

    [Fact]
    public async Task MediaWrite_SendsTheSequenceAtEightAndTheChecksumAtTwelve()
    {
        var transport = new ScriptedTransport { DefaultBulkReply = "OK!!" };
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        var chunk = new byte[0x1000];
        Random.Shared.NextBytes(chunk);

        await session.MediaWriteAsync(new MemoryStream(chunk), chunk.Length, null,
            TestContext.Current.CancellationToken);

        var control = Assert.Single(transport.ControlOuts);
        Assert.Equal(0x32, control.Request);
        Assert.Equal(1, control.Value);
        Assert.Equal(0xFFFF, control.Index);
        Assert.Equal(32, control.Data.Length);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(control.Data.AsSpan(8)));
        Assert.Equal(AmlogicChecksums.MediaSum(chunk),
            BinaryPrimitives.ReadUInt32LittleEndian(control.Data.AsSpan(12)));
        Assert.Equal(0x00EF, BinaryPrimitives.ReadUInt16LittleEndian(control.Data.AsSpan(16)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(control.Data));
        var written = Assert.Single(transport.BulkWrites);
        Assert.Equal(chunk, written);
    }

    [Fact]
    public async Task MediaWrite_PollsWhileTheDeviceSaysContinue32()
    {
        var transport = new ScriptedTransport { DefaultBulkReply = "OK!!" };
        transport.ControlInReads.Enqueue(V2Identify);
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("Continue:32"));
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);
        var chunk = new byte[512];

        await session.MediaWriteAsync(new MemoryStream(chunk), chunk.Length, null,
            TestContext.Current.CancellationToken);

        Assert.Single(transport.ControlOuts);
        Assert.Single(transport.BulkWrites);
    }

    [Fact]
    public async Task MediaWrite_RetriesTheChunkWhenTheReplyIsNotAnAcknowledgement()
    {
        var transport = new ScriptedTransport { DefaultBulkReply = "FAIL" };
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() => session.MediaWriteAsync(
            new MemoryStream(new byte[512]), 512, null, TestContext.Current.CancellationToken));
        Assert.Equal(AmlogicConstants.MediaAttempts, transport.ControlOuts.Count);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(transport.ControlOuts[2].Data));
    }

    [Fact]
    public async Task SendCommand_IsRejectedAtTheBootRom()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(BootRomIdentify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
            session.SendCommandAsync("disk_initial 0", TestContext.Current.CancellationToken));
        Assert.Empty(transport.ControlOuts);
    }

    [Fact]
    public async Task AmlcBoot_StreamsTheRequestedBlobAndFinishesOnBl2End()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(BootRomIdentify);
        var fip = new byte[128];
        Random.Shared.NextBytes(fip);
        transport.BulkReads.Enqueue(BuildCbw(requestType: 0, sequence: 0x21, dataSize: 64, offset: 0));
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
        transport.BulkReads.Enqueue(BuildCbw(requestType: 1, sequence: 0x21, dataSize: 0, offset: 0));
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await session.AmlcBootAsync(new MemoryStream(fip), TestContext.Current.CancellationToken);

        var controls = transport.ControlOuts;
        Assert.Equal(4, controls.Count);
        Assert.Equal(0x50, controls[0].Request);
        Assert.Equal(0x0200, controls[0].Value);
        Assert.Equal(0x60, controls[1].Request);
        Assert.Equal(0u, controls[1].Value);
        Assert.Equal(63, controls[1].Index);
        Assert.Equal(0x60, controls[2].Request);
        Assert.Equal(0x01FF, controls[2].Index);
        Assert.Equal(0x50, controls[3].Request);
        Assert.Equal(4, transport.BulkWrites.Count);
        Assert.Equal(16, transport.BulkWrites[0].Length);
        Assert.Equal("OKAY", Encoding.ASCII.GetString(transport.BulkWrites[0], 0, 4));
        Assert.Equal(fip.AsSpan(0, 64).ToArray(), transport.BulkWrites[1]);
        Assert.Equal(512, transport.BulkWrites[2].Length);
        Assert.Equal("AMLS", Encoding.ASCII.GetString(transport.BulkWrites[2], 0, 4));
        Assert.Equal(0x21u, BinaryPrimitives.ReadUInt32LittleEndian(transport.BulkWrites[2].AsSpan(4)));
        Assert.Equal(16, transport.BulkWrites[3].Length);
        Assert.Equal("OKAY", Encoding.ASCII.GetString(transport.BulkWrites[3], 0, 4));
        Assert.Equal(fip.AsSpan(16, 48).ToArray(), transport.BulkWrites[2].AsSpan(16, 48).ToArray());
        Assert.All(transport.BulkWrites[2].AsSpan(64).ToArray(), static value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task AmlcBoot_RejectsABlobThatLeavesTheFip()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(BootRomIdentify);
        transport.BulkReads.Enqueue(BuildCbw(requestType: 0, sequence: 1, dataSize: 0x1000, offset: 0x1000));
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicStageTransitionException>(() =>
            session.AmlcBootAsync(new MemoryStream(new byte[128]), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MediaWrite_TreatsContinue34AsAFailedAttemptInsteadOfBusy()
    {
        var transport = new ScriptedTransport { DefaultBulkReply = "Continue:34" };
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<AmlogicProtocolException>(() => session.MediaWriteAsync(new MemoryStream(new byte[512]),
            512, null, TestContext.Current.CancellationToken));
        Assert.Equal(AmlogicConstants.MediaAttempts, transport.ControlOuts.Count);
    }

    [Fact]
    public async Task BulkCommand_ReturnsContinue32WithoutPolling()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("Continue:32"));
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("success"));
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        var reply = await session.BulkCommandAsync("download get_status", TestContext.Current.CancellationToken);

        Assert.Equal("Continue:32", reply);
        Assert.Single(transport.ControlOuts);
    }

    [Fact]
    public async Task BulkCommand_PollsThroughContinue34UntilTheFinalReply()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("Continue:34"));
        transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("success"));
        var session = new AmlogicSession(transport);
        await session.IdentifyAsync(TestContext.Current.CancellationToken);

        var reply = await session.BulkCommandAsync("save_setting", TestContext.Current.CancellationToken);

        Assert.Equal("success", reply);
        Assert.Single(transport.ControlOuts);
    }

    [Fact]
    public async Task Identify_IsCancellable()
    {
        var transport = new ScriptedTransport();
        transport.ControlInReads.Enqueue(V2Identify);
        var session = new AmlogicSession(transport);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => session.IdentifyAsync(source.Token));
    }

    private static byte[] BuildCbw(byte requestType, uint sequence, uint dataSize, uint offset)
    {
        var cbw = new byte[512];
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(4), sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(8), dataSize);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(12), offset);
        cbw[16] = 1;
        cbw[17] = requestType;
        return cbw;
    }

    private sealed class ScriptedTransport : IAmlogicTransport, IAmlogicTransportRearm
    {
        public ushort ProductId { get; set; } = 0xC003;
        public int BulkWriteLimit { get; set; } = int.MaxValue;
        public string DefaultBulkReply { get; set; } = "success";
        public List<(byte Request, ushort Value, ushort Index, byte[] Data)> ControlOuts { get; } = [];
        public List<byte[]> BulkWrites { get; } = [];
        public Queue<byte[]> ControlInReads { get; } = new();
        public Queue<byte[]> BulkReads { get; } = new();
        public byte LastControlRequest { get; private set; }
        public int RearmCount { get; private set; }

        public Task<int> ControlOutAsync(byte request, ushort value, ushort index, ReadOnlyMemory<byte> data,
            int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastControlRequest = request;
            ControlOuts.Add((request, value, index, data.ToArray()));
            return Task.FromResult(data.Length);
        }

        public Task<int> ControlInAsync(byte request, ushort value, ushort index, Memory<byte> buffer, int timeoutMs,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastControlRequest = request;
            var source = ControlInReads.Count > 0
                ? ControlInReads.Dequeue()
                : throw new InvalidOperationException($"No control-in payload is queued for 0x{request:X2}.");
            var length = Math.Min(source.Length, buffer.Length);
            source.AsSpan(0, length).CopyTo(buffer.Span);
            return Task.FromResult(length);
        }

        public Task<int> BulkWriteAsync(ReadOnlyMemory<byte> data, int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var accepted = Math.Min(data.Length, BulkWriteLimit);
            BulkWrites.Add(data.Span[..accepted].ToArray());
            return Task.FromResult(accepted);
        }

        public Task<int> BulkReadAsync(Memory<byte> buffer, int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = BulkReads.Count > 0
                ? BulkReads.Dequeue()
                : Encoding.ASCII.GetBytes(DefaultBulkReply);
            var length = Math.Min(source.Length, buffer.Length);
            source.AsSpan(0, length).CopyTo(buffer.Span);
            return Task.FromResult(length);
        }

        public Task RearmAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RearmCount++;
            return Task.CompletedTask;
        }
    }
}
