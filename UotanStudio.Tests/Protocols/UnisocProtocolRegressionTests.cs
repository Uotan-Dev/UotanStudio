using System.Buffers.Binary;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Firmware.Formats.Pac;
using Xunit;
using Request = UotanStudio.Comm.Protocols.Unisoc.UnisocStorageSession.RepartitionRequest;

namespace UotanStudio.Tests.Protocols;

public sealed class UnisocProtocolRegressionTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SaveUnisocPartitionAsync_ShortOrComplete_OnlyPublishesExactLength(int requested)
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        link.Replies.Enqueue(Ack);
        link.Replies.Enqueue(Convert.FromHexString("7E0093000102FD6B7E"));
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "boot.img");
            await File.WriteAllBytesAsync(path, new byte[] { 9, 8 }, ct);
            var request = new UnisocPartitionReadRequest("boot", 0, requested, path);
            var save = DeviceController.SaveUnisocPartitionAsync(engine.OpenStorage(), request, null, ct);
            if (requested == 1)
            {
                await save;
                Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(path, ct));
            }
            else
            {
                await Assert.ThrowsAsync<EndOfStreamException>(() => save);
                Assert.Equal(new byte[] { 9, 8 }, await File.ReadAllBytesAsync(path, ct));
            }

            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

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

    [Theory]
    [InlineData(16L, "4000000010000000", "0100000050000000")]
    [InlineData(0xFFFFFFE0L, "40000000E0FFFFFF00000000", "010000002000000001000000")]
    public async Task ReadPartition_NonzeroAndCrossingOffsets_AdvancesWireAddress(long offset, string first, string last)
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await UnisocDeviceEngine.OpenAsync(link,
            new UnisocSessionOptions(StorageBlockSize: 64, AttachExistingFdl2: true), ct);
        link.Writes.Clear();
        var block = new byte[72];
        Convert.FromHexString("7E0093004001").CopyTo(block, 0);
        Convert.FromHexString("FE2C7E").CopyTo(block, 69);
        link.Replies.Enqueue(Ack);
        link.Replies.Enqueue(block);
        link.Replies.Enqueue(Convert.FromHexString("7E0093000102FD6B7E"));
        using var output = new MemoryStream();

        var read = await engine.OpenStorage().ReadPartitionAsync("boot", offset, 65, output, ct);

        Assert.Equal(65L, read);
        var expected = new byte[65];
        expected[0] = 1;
        expected[64] = 2;
        Assert.Equal(expected, output.ToArray());
        Assert.Collection(link.Writes,
            start => Assert.Equal(0x10, start[2]),
            frame => AssertFrame(frame, 0x11, Convert.FromHexString(first)),
            frame => AssertFrame(frame, 0x11, Convert.FromHexString(last)),
            frame => AssertFrame(frame, 0x12, []));
    }

    [Theory]
    [InlineData(false, "7E0002000101FCFE7E")]
    [InlineData(true, "7E0002000101FEFC7E")]
    public async Task WritePartition_OddTail_UsesSelectedCommandSum(bool legacy, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await UnisocDeviceEngine.OpenAsync(link,
            new UnisocSessionOptions(AttachExistingFdl2: true) { UseLegacyCommandSum = legacy }, ct);
        link.Writes.Clear();
        using var source = new MemoryStream([1]);

        await engine.OpenStorage().WritePartitionAsync("boot", source, 1, "FLASH", ct);

        Assert.Collection(link.Writes,
            start => Assert.Equal(0x01, start[2]),
            frame => Assert.Equal(Convert.FromHexString(expected), frame),
            frame => AssertFrame(frame, 0x03, []));
    }

    [Fact]
    public void Sum_EvenCommandAndOddReply_PreservesOriginalWireOrder()
    {
        var frame = UnisocFrames.EncodeCommand(UnisocCommand.MidstData, [1, 2], UnisocChecksumKind.Sum, true);
        Assert.Equal(Convert.FromHexString("7E000200020102FEF97E"), frame);
        var parser = new UnisocFrameParser();
        parser.Append(Convert.FromHexString("7E00930001026BFD7E"));
        Assert.Equal(UnisocParseStatus.Malformed, parser.TryRead(UnisocChecksumKind.Sum, true, out _));
        parser.Clear();
        parser.Append(Convert.FromHexString("7E0093000102FD6B7E"));
        Assert.Equal(UnisocParseStatus.Frame, parser.TryRead(UnisocChecksumKind.Sum, true, out var reply));
        Assert.Equal(new byte[] { 2 }, reply.Payload);
    }

    [Fact]
    public async Task WritePartition_InsufficientRemainingBytes_RejectsBeforeStart()
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var engine = await AttachAsync(link, ct);
        using var source = new MemoryStream([1, 2]) { Position = 1 };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            engine.OpenStorage().WritePartitionAsync("boot", source, 2, "FLASH", ct));

        Assert.Empty(link.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_InvalidSecondImage_RejectsBeforeRepartitionOrErase(bool external)
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var session = await UnisocDeviceSession.OpenAsync(link, new UnisocSessionOptions(AttachExistingFdl2: true), ct);
        link.Writes.Clear();
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var plan = CreatePlan(directory.FullName, external ? 1 : (1 << 20) + 1, ct);
            var flasher = new UnisocFlasher(session);
            var options = Direct with { Mode = UnisocFlashMode.FullErase, WipeConfirmation = "WIPE" };
            if (external)
            {
                var path = Path.Combine(directory.FullName, "empty.img");
                File.WriteAllBytes(path, Array.Empty<byte>());
                var replacements = new Dictionary<string, string> { ["b"] = path };
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                    flasher.ExecuteAsync(plan, options, null, ct, replacements));
                using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.Equal(0L, exclusive.Length);
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                    flasher.ExecuteAsync(plan, options, null, ct));
                Assert.Contains("1048577", error.Message);
                Assert.Contains("'b'", error.Message);
            }

            Assert.Empty(link.Writes);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Execute_PackageAndReplacement_TransfersPreflightedStreamsFromStart()
    {
        var ct = TestContext.Current.CancellationToken;
        var link = new Link();
        using var session = await UnisocDeviceSession.OpenAsync(link, new UnisocSessionOptions(AttachExistingFdl2: true), ct);
        link.Writes.Clear();
        var table = new byte[160];
        Convert.FromHexString("7E00BA009861").CopyTo(table, 0);
        table[77] = 1;
        table[81] = 0x62;
        table[153] = 1;
        Convert.FromHexString("39AD7E").CopyTo(table, 157);
        link.Replies.Enqueue(Ack);
        link.Replies.Enqueue(Convert.FromHexString("7E00FE0000FF017E"));
        link.Replies.Enqueue(Ack);
        link.Replies.Enqueue(table);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var plan = CreatePlan(directory.FullName, 1, ct);
            var path = Path.Combine(directory.FullName, "replacement.img");
            File.WriteAllBytes(path, new byte[] { 3, 4, 5 });
            var replacements = new Dictionary<string, string> { ["b"] = path };
            var options = Direct with { Completion = UnisocCompletionMode.Stay };

            await new UnisocFlasher(session).ExecuteAsync(plan, options, null, ct, replacements);

            Assert.Equal(new byte[] { 0x0B, 0x10, 0x12, 0x2D, 10, 1, 2, 3, 10, 1, 2, 3 },
                link.Writes.Select(frame => frame[2]).ToArray());
            Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(link.Writes[5].AsSpan(77)));
            AssertFrame(link.Writes[6], 2, [1, 2]);
            Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(link.Writes[9].AsSpan(77)));
            AssertFrame(link.Writes[10], 2, [3, 4, 5]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static UnisocFlashPlan CreatePlan(string directory, int secondLength, CancellationToken ct)
    {
        var input = Directory.CreateDirectory(Path.Combine(directory, "input")).FullName;
        File.WriteAllBytes(Path.Combine(input, "FDL"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(input, "FDL2"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(input, "a"), new byte[] { 1, 2 });
        using (var file = File.Create(Path.Combine(input, "b")))
        {
            file.SetLength(secondLength);
        }

        File.WriteAllText(Path.Combine(input, "scheme.xml"), """
            <BMAConfig>
              <ProductList><Product name="UotanStudio"><Partitions>
                <Partition id="a" size="1"/><Partition id="b" size="1"/>
              </Partitions></Product></ProductList>
              <SchemeList><Scheme>
                <File><ID>FDL</ID><Block><Base>4096</Base></Block></File>
                <File><ID>FDL2</ID><Block><Base>8192</Base></Block></File>
                <File><ID>a</ID><Flag>1</Flag></File>
                <File><ID>b</ID><Flag>1</Flag></File>
              </Scheme></SchemeList>
            </BMAConfig>
            """);
        var package = Path.Combine(directory, "plan.pac");
        PacBuilder.Build(input, package, cancellationToken: ct);
        return UnisocFlashPlan.Load(package, ct);
    }

    [Fact]
    public void ValidateImageSource_FourGiBBoundary_RejectsOnlyLargerImage()
    {
        const long limit = 1L << 32;
        using var source = new SizedSource(limit + 1);

        UnisocStorageSession.ValidateImageSource(source, limit);
        Assert.Throws<ArgumentOutOfRangeException>(() => UnisocStorageSession.ValidateImageSource(source, limit + 1));
        Assert.Equal(0L, source.Position);
    }

    private sealed class SizedSource(long length) : MemoryStream
    {
        public override long Length => length;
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

    private static readonly byte[] Ack = [0x7E, 0, 0x80, 0, 0, 0xFF, 0x7F, 0x7E];

    private sealed class Link : IUnisocTransport
    {
        public Queue<byte[]> Replies { get; } = new();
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
                : Replies.TryDequeue(out var queued) ? queued : Ack;
            reply.AsSpan().CopyTo(buffer.Span);
            OnRead?.Invoke();
            return Task.FromResult(reply.Length);
        }

        public void Dispose() => Disposed = true;
    }
}