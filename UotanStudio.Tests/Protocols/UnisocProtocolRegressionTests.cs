using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Firmware.Formats.Pac;
using Xunit;
using Request = UotanStudio.Comm.Protocols.Unisoc.UnisocStorageSession.RepartitionRequest;

namespace UotanStudio.Tests.Protocols;

public sealed class UnisocProtocolRegressionTests
{
    private static readonly UnisocFlashOptions Direct = new()
    {
        ApplyRepartition = true,
        FlashConfirmation = "FLASH",
        RepartitionConfirmation = "REPARTITION",
        RepartitionFormat = UnisocRepartitionFormat.DirectMiB
    };

    private static readonly UnisocFlashOptions Vendor = Direct with { RepartitionFormat = UnisocRepartitionFormat.VendorExtTable };

    [Fact]
    public async Task Repartition_DirectFormat_SendsOnlyInlineLittleEndianRecords()
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        var request = Request.Prepare(Direct, [new("boot", 0, 258L << 20, false), new("data", null, 0, true)], VendorTable());

        await engine.OpenStorage().ApplyRepartitionAsync(request, ct);

        var frame = Assert.Single(link.Writes);
        var expected = new byte[152];
        new byte[] { 98, 0, 111, 0, 111, 0, 116, 0 }.CopyTo(expected, 0);
        expected[72] = 2;
        expected[73] = 1;
        new byte[] { 100, 0, 97, 0, 116, 0, 97, 0 }.CopyTo(expected, 76);
        expected.AsSpan(148).Fill(0xFF);
        AssertFrame(frame, 0x0B, expected);
    }

    [Fact]
    public async Task Repartition_VendorFormat_StagesSnapshotThenCommitsWithEmptyPayload()
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        var table = VendorTable();
        var request = Request.Prepare(Vendor, [], table);
        Array.Clear(table);

        await engine.OpenStorage().ApplyRepartitionAsync(request, ct);

        Assert.Collection(link.Writes,
            frame => AssertFrame(frame, 0x14, VendorTable()),
            frame => AssertFrame(frame, 0x0B, []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repartition_RefusedFirstCommand_DoesNotCommitOrTryAnotherFormat(bool vendor)
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        var request = Request.Prepare(vendor ? Vendor : Direct, [new("boot", 0, 1 << 20, false)], VendorTable());
        link.Reject = true;

        var error = await Assert.ThrowsAsync<UnisocProtocolException>(() =>
            engine.OpenStorage().ApplyRepartitionAsync(request, ct));

        Assert.Contains("0x00FE", error.Message);
        Assert.Equal(vendor ? 0x14 : 0x0B, Assert.Single(link.Writes)[2]);
    }

    [Fact]
    public async Task Repartition_CancelledAfterStaging_FaultsWithoutCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        var request = Request.Prepare(Vendor, [], VendorTable());
        link.OnRead = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.OpenStorage().ApplyRepartitionAsync(request, cancellation.Token));

        AssertFrame(Assert.Single(link.Writes), 0x14, VendorTable());
        Assert.True(link.Disposed);
    }

    [Fact]
    public async Task Repartition_UnconfirmedLegacyCall_WritesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.OpenStorage().RepartitionAsync(VendorTable(), ct));

        Assert.Empty(link.Writes);
    }

    [Fact]
    public void Prepare_MissingConsentOrExplicitFormat_RefusesValidTable()
    {
        var table = VendorTable();
        foreach (var options in new[]
        {
            Vendor with { ApplyRepartition = false },
            Vendor with { FlashConfirmation = null },
            Vendor with { RepartitionConfirmation = "repartition" },
            Vendor with { RepartitionFormat = UnisocRepartitionFormat.Unspecified },
            Vendor with { RepartitionFormat = (UnisocRepartitionFormat)99 }
        })
        {
            Assert.Throws<InvalidOperationException>(() => Request.Prepare(options, [], table));
        }
    }

    [Fact]
    public void Prepare_WrongTableOrMalformedGroup_RejectsInsteadOfGuessing()
    {
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, [], VendorTable()));
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Vendor, [new("boot", 0, 1 << 20, false)], null));
        var malformed = VendorTable();
        malformed[8] = 15;
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Vendor, [], malformed));
        Assert.Equal(65528, Request.Prepare(Vendor, [], VendorTable(431)).Payload.Length);
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Vendor, [], VendorTable(432)));
    }

    [Fact]
    public void Prepare_WholeRecordFrameLimit_Accepts862AndRejects863()
    {
        var parts = Enumerable.Range(0, 863).Select(i => new SprdPacPartition($"p{i}", (long)i << 20, 1 << 20, false)).ToArray();

        Assert.Equal(65512, Request.Prepare(Direct, parts[..862], null).Payload.Length);
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, parts, null));
    }

    [Fact]
    public void Prepare_InvalidLayout_RejectsUnrepresentableSizesAndAmbiguousNames()
    {
        var part = new SprdPacPartition("boot", 0, 1 << 20, false);
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, [part with { size = 1 }], null));
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, [part with { size = (long)uint.MaxValue << 20 }], null));
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, [new("data", null, 0, true), part], null));
        Assert.Throws<InvalidDataException>(() => Request.Prepare(Direct, [part, part], null));
        Assert.Throws<ArgumentException>(() => Request.Prepare(Direct, [part with { id = new string('a', 36) }], null));
    }

    private static byte[] VendorTable(int records = 1)
    {
        var table = new byte[16 + 152 * records];
        table[0] = 1;
        "EMMC"u8.CopyTo(table.AsSpan(4));
        table[8] = 16;
        BinaryPrimitives.WriteInt32LittleEndian(table.AsSpan(12), records * 152);
        table[16] = 97;
        table[160] = 8;
        return table;
    }

    private static void AssertFrame(byte[] frame, byte command, byte[] payload)
    {
        Assert.Equal(payload.Length + 8, frame.Length);
        Assert.Equal(0x7E, frame[0]);
        Assert.Equal(0x7E, frame[^1]);
        Assert.Equal((ushort)command, BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1)));
        Assert.Equal(payload.Length, BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(3)));
        Assert.Equal(payload, frame[5..^3]);
    }

    private static async Task<UnisocDeviceEngine> AttachAsync(Link link, CancellationToken ct)
    {
        var engine = await UnisocDeviceEngine.OpenAsync(link, new UnisocSessionOptions(AttachExistingFdl2: true), ct);
        link.Writes.Clear();
        return engine;
    }

    private sealed class Link : IUnisocTransport
    {
        public List<byte[]> Writes { get; } = [];
        public bool Reject { get; set; }
        public Action? OnRead { get; set; }
        public bool Disposed { get; private set; }

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken, int? timeoutMilliseconds = null)
        {
            Writes.Add(data.ToArray());
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken, int? timeoutMilliseconds = null)
        {
            byte[] reply = Reject
                ? [0x7E, 0, 0xFE, 0, 0, 0xFF, 0x01, 0x7E]
                : [0x7E, 0, 0x80, 0, 0, 0xFF, 0x7F, 0x7E];
            reply.AsSpan().CopyTo(buffer.Span);
            OnRead?.Invoke();
            return Task.FromResult(reply.Length);
        }

        public void Dispose() => Disposed = true;
    }
}