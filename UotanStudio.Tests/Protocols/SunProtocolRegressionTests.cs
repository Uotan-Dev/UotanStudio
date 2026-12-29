using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class SunProtocolRegressionTests
{
    private const int Chunk = 64 * 1024;

    [Theory]
    [InlineData(0x0301)]
    [InlineData(0x0302)]
    [InlineData(0x0303)]
    public async Task RawUpload_LastByteIsAddressableButCrossingItDoesNotStartIo(int command)
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        var destination = new byte[Chunk];
        Task Read(uint start) => command switch
        {
            0x0301 => session.UploadNandAsync(start, destination, SunxiFesDataTag.Raw, token),
            0x0302 => session.UploadSpinandAsync(start, destination, SunxiFesDataTag.Raw, token),
            _ => session.UploadNorAsync(start, destination, SunxiFesDataTag.Raw, token)
        };

        await Assert.ThrowsAsync<OverflowException>(() => Read(0xFFFF0001));
        Assert.Empty(wire.Writes);
        wire.Reply(Chunk);
        await Read(0xFFFF0000);

        AssertHeader(Assert.Single(wire.Writes), (ushort)command, 0xFFFF0000, Chunk, 0x10000);
        Assert.Equal(0xA5, destination[^1]);
        Assert.Empty(wire.Reads);
    }

    [Theory]
    [InlineData(SunxiFesDataTag.Dram, 0xFFFEFFFFu, 1, 0x7F00u)]
    [InlineData(SunxiFesDataTag.Flash, 0xFFFFFF7Fu, 512, 0x8000u)]
    public async Task TaggedTransfer_ExactEnd_UsesTagUnitsAndFinishesOnlyLastFrame(
        SunxiFesDataTag tag, uint start, int tail, uint flags)
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        var data = new byte[Chunk + tail];
        data[^1] = 0x7B;
        wire.Reply();
        wire.Reply();
        await session.DownloadAsync(start, data, tag, token);

        Assert.Collection(wire.Writes,
            header => AssertHeader(header, 0x0206, start, Chunk, flags),
            first => Assert.Equal(data[..Chunk], first),
            header => AssertHeader(header, 0x0206, uint.MaxValue, (uint)tail, flags | 0x10000),
            last => Assert.Equal(data[Chunk..], last));

        wire.Writes.Clear();
        wire.Reply(Chunk);
        wire.Reply(tail);
        await session.UploadAsync(start, data, tag, token);

        Assert.Collection(wire.Writes,
            header => AssertHeader(header, 0x0207, start, Chunk, flags),
            header => AssertHeader(header, 0x0207, uint.MaxValue, (uint)tail, flags | 0x10000));
        Assert.Equal(0xA5, data[^1]);
        Assert.Empty(wire.Reads);
    }

    [Theory]
    [InlineData(SunxiFesDataTag.Dram, 0xFFFF0000u, Chunk + 1)]
    [InlineData(SunxiFesDataTag.Raw, uint.MaxValue, 513)]
    [InlineData(SunxiFesDataTag.Flash, 0xFFFFFF80u, Chunk + 1)]
    public async Task TaggedTransfer_OneByteOverLimit_RejectsBeforeAnyFrame(
        SunxiFesDataTag tag, uint start, int length)
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        var data = new byte[length];

        await Assert.ThrowsAsync<OverflowException>(() => session.DownloadAsync(start, data, tag, token));
        await Assert.ThrowsAsync<OverflowException>(() => session.UploadAsync(start, data, tag, token));
        Assert.Empty(wire.Writes);
    }

    [Fact]
    public async Task UploadStreamAsync_LastSector_WritesOnlyTheRequestedRange()
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(() => session.UploadStreamAsync(
            0, output, 513, cancellationToken: token));
        await Assert.ThrowsAsync<OverflowException>(() => session.UploadStreamAsync(
            0xFFFFFF80, output, Chunk + 512, cancellationToken: token));
        Assert.Empty(wire.Writes);
        Assert.Equal(0, output.Length);

        wire.Reply(Chunk);
        wire.Reply(512);
        await session.UploadStreamAsync(0xFFFFFF7F, output, Chunk + 512, cancellationToken: token);
        Assert.Collection(wire.Writes,
            header => AssertHeader(header, 0x0207, 0xFFFFFF7F, Chunk, 0x8000),
            header => AssertHeader(header, 0x0207, uint.MaxValue, 512, 0x18000));
        Assert.Equal(Chunk + 512, output.Length);
        Assert.Equal(0xA5, output.ToArray()[^1]);
        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task VerifyValueAsync_FullSectorSpace_Preserves64BitLengthAndRejectsOverflow()
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        const ulong capacity = 1UL << 41;
        await Assert.ThrowsAsync<OverflowException>(() => session.VerifyValueAsync(0, capacity + 1, token));
        await Assert.ThrowsAsync<OverflowException>(() => session.VerifyValueAsync(1, ulong.MaxValue, token));
        Assert.Empty(wire.Writes);

        wire.Reply(12);
        await session.VerifyValueAsync(0, capacity, token);
        AssertHeader(Assert.Single(wire.Writes), 0x020C, 0, 0, 512);
    }

    [Fact]
    public async Task DownloadChunkAsync_InconsistentOrOutOfRange_DoesNotWriteHeader()
    {
        var wire = new FesWire();
        var session = new SunxiFesSession(wire);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => session.DownloadChunkAsync(0, 3, 0, new byte[2], token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.DownloadChunkAsync(
            0, Chunk + 1, 0, new byte[Chunk + 1], token));
        await Assert.ThrowsAsync<OverflowException>(() => session.DownloadChunkAsync(
            uint.MaxValue, 513, 0x18000, new byte[513], token));
        Assert.Empty(wire.Writes);
    }

    [Fact]
    public async Task ExecuteAsync_MultiFramePartition_OnlyLastDownloadSetsFinishBit()
    {
        using var directory = new TempDirectory();
        var data = new byte[Chunk + 512];
        data[^1] = 0xEF;
        var image = SunxiCardImageBuilder.Build(new SunxiCardImageBuilder.Partition("system", 129, data));
        var token = TestContext.Current.CancellationToken;
        using var plan = SunxiFlashPlan.Load(directory.WriteBytes("card.img", image), token);
        var flasher = new SunxiFlasher(plan, new SunxiFlashOptions
        {
            FlashConfirmation = "FLASH",
            Mode = SunxiFlashMode.Partition,
            Partitions = ["system"],
            VerifyAfter = false
        });
        var wire = new FesWire();
        wire.Reply(4);
        wire.Reply(4);
        for (var i = 0; i < 5; i++)
        {
            wire.Reply();
        }

        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        const uint firstSector = SunxiCardImageBuilder.FirstUsableLba;
        Assert.Equal(9, wire.Writes.Count);
        AssertHeader(wire.Writes[3], 0x0206, firstSector, Chunk, 0x8000);
        Assert.Equal(data[..Chunk], wire.Writes[4]);
        AssertHeader(wire.Writes[5], 0x0206, firstSector + 128, 512, 0x18000);
        Assert.Equal(data[Chunk..], wire.Writes[6]);
        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task ExecuteAsync_ExplicitPartition_NoEraseMbrBootOrOtherPartition()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token, useVendor: true);
        Assert.Contains(plan.Steps, step => step.Name == "vendor");
        var wire = QueryReplies();
        wire.Reply();
        wire.Reply();
        wire.Reply();
        wire.Reply();

        var flasher = VendorFlasher(plan, SunxiFlashMode.Partition);
        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        Assert.Equal(7, wire.Writes.Count);
        AssertHeader(wire.Writes[0], 0x0230, 0, 0, 0);
        AssertHeader(wire.Writes[1], 0x0209, 0, 0, 0);
        AssertHeader(wire.Writes[2], 0x020A, 0, 0, 0);
        AssertHeader(wire.Writes[3], 0x0206, 2048, 7, 0x18000);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, wire.Writes[4]);
        AssertHeader(wire.Writes[5], 0x020B, 0, 0, 0);
        Assert.Equal(0x020F, BinaryPrimitives.ReadUInt16LittleEndian(wire.Writes[6]));
        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task ExecuteAsync_ExplicitBootFile_WritesOnlyMatchingTag()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = QueryReplies();
        wire.Reply();
        wire.StatusOk();
        wire.Reply();
        var flasher = new SunxiFlasher(plan, new SunxiFlashOptions
        {
            FlashConfirmation = "FLASH",
            Mode = SunxiFlashMode.Partition,
            Partitions = ["BOOT0_NAND.FEX"]
        });

        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        Assert.Equal(6, wire.Writes.Count);
        AssertHeader(wire.Writes[2], 0x0206, 0, 4, 0x17F03);
        AssertHeader(wire.Writes[4], 0x020D, 0, 0, 0x7F03);
        Assert.Equal(0x020F, BinaryPrimitives.ReadUInt16LittleEndian(wire.Writes[5]));
        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyPartitionSelection_RejectsBeforeIo()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = new FesWire();
        var flasher = new SunxiFlasher(plan, new SunxiFlashOptions
        {
            FlashConfirmation = "FLASH",
            Mode = SunxiFlashMode.Partition
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token));

        Assert.Empty(wire.Writes);
    }

    [Theory]
    [InlineData("sunxi_mbr.fex")]
    [InlineData("missing")]
    public async Task ExecuteAsync_UnsupportedTargetAlongsidePartition_RejectsBeforeDownload(string target)
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = QueryReplies();
        var flasher = new SunxiFlasher(plan, new SunxiFlashOptions
        {
            FlashConfirmation = "FLASH",
            Mode = SunxiFlashMode.Partition,
            Partitions = ["system", target]
        });

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token));

        Assert.Equal(2, wire.Writes.Count);
        AssertHeader(wire.Writes[0], 0x0230, 0, 0, 0);
        AssertHeader(wire.Writes[1], 0x0209, 0, 0, 0);
    }

    [Fact]
    public async Task ExecuteAsync_KeepData_SkipsMbrAndUserStorageButUpdatesBoot()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        Assert.Contains(plan.Steps, step => step.Name == "udisk");
        var wire = StartVendorRun();
        wire.StatusOk();
        wire.ReplyPartitionAndBoot();

        var flasher = VendorFlasher(plan, SunxiFlashMode.KeepData);
        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        Assert.Equal(16, wire.Writes.Count);
        AssertHeader(wire.Writes[2], 0x0206, 0, 16, 0x17F04);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(wire.Writes[3]));
        AssertHeader(wire.Writes[4], 0x020D, 0, 0, 0x7F04);
        AssertHeader(wire.Writes[5], 0x020A, 0, 0, 0);
        AssertHeader(wire.Writes[6], 0x0206, 2048, 7, 0x18000);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, wire.Writes[7]);
        AssertHeader(wire.Writes[8], 0x020B, 0, 0, 0);
        AssertHeader(wire.Writes[9], 0x0206, 0, 4, 0x17F02);
        AssertHeader(wire.Writes[12], 0x0206, 0, 4, 0x17F03);
        Assert.Equal(0x020F, BinaryPrimitives.ReadUInt16LittleEndian(wire.Writes[^1]));
        Assert.Empty(wire.Reads);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExecuteAsync_RequiredStatusRejectedOrExhausted_StopsBeforeNextWrite(bool mbr, bool pending)
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = StartVendorRun();
        if (mbr)
        {
            wire.StatusOk();
            wire.Reply();
        }

        var attempts = pending ? 5 : 1;
        for (var i = 0; i < attempts; i++)
        {
            wire.Reads.Enqueue(pending ? new byte[12] : [3, 0x76, 0x61, 0x6A, 0, 0, 0, 0, 1, 0, 0, 0]);
            wire.Reply();
        }

        var flasher = VendorFlasher(plan, SunxiFlashMode.FullErase);
        var error = await Assert.ThrowsAsync<SunxiEfexException>(() =>
            flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token));

        Assert.Contains(mbr ? "sunxi_mbr.fex" : "erase", error.Message);
        Assert.Contains(pending ? "5 attempts" : "0x00000001", error.Message);
        var firstCheck = mbr ? 7 : 4;
        Assert.Equal(firstCheck + attempts, wire.Writes.Count);
        for (var i = 0; i < attempts; i++)
        {
            AssertHeader(wire.Writes[firstCheck + i], 0x020D, 0, 0, mbr ? 0x7F01u : 0x7F04u);
        }

        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task ExecuteAsync_PartitionEraseConfirmedOnLastAttempt_ContinuesAfterMbr()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = StartVendorRun();
        wire.StatusOk();
        wire.Reply();
        for (var i = 0; i < 4; i++)
        {
            wire.Reads.Enqueue(new byte[12]);
            wire.Reply();
        }

        wire.StatusOk();
        wire.ReplyPartitionAndBoot(twoPartitions: true);

        var flasher = VendorFlasher(plan, SunxiFlashMode.PartitionErase);
        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        AssertHeader(wire.Writes[5], 0x0206, 0, 16384, 0x17F01);
        Assert.Equal("softw411"u8.ToArray(), wire.Writes[6][8..16]);
        AssertHeader(wire.Writes[11], 0x020D, 0, 0, 0x7F01);
        AssertHeader(wire.Writes[12], 0x020A, 0, 0, 0);
        AssertHeader(wire.Writes[13], 0x0206, 2048, 7, 0x18000);
        AssertHeader(wire.Writes[15], 0x0206, 4096, 4, 0x18000);
        Assert.Empty(wire.Reads);
    }

    [Fact]
    public async Task ExecuteAsync_PartitionCrcMismatch_ClosesFlashWithoutBootOrCompletion()
    {
        using var directory = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var plan = LoadVendorPlan(directory, token);
        var wire = QueryReplies();
        wire.Reply();
        wire.Reply();
        wire.Reads.Enqueue([3, 0x76, 0x61, 0x6A, 6, 8, 10, 4, 7, 8, 10, 4]);
        wire.Reply();
        wire.Reply();

        var flasher = VendorFlasher(plan, SunxiFlashMode.Partition, verifyAfter: true);
        var error = await Assert.ThrowsAsync<SunxiEfexException>(() =>
            flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token));

        Assert.Contains("system", error.Message);
        Assert.Contains("0x040A0806", error.Message);
        Assert.Contains("0x040A0807", error.Message);
        Assert.Equal(7, wire.Writes.Count);
        AssertHeader(wire.Writes[5], 0x020C, 2048, 7, 0);
        AssertHeader(wire.Writes[6], 0x020B, 0, 0, 0);
        Assert.Empty(wire.Reads);
    }

    private static SunxiFlasher VendorFlasher(SunxiFlashPlan plan, SunxiFlashMode mode, bool verifyAfter = false) =>
        new(plan, new SunxiFlashOptions
        {
            FlashConfirmation = "FLASH",
            Mode = mode,
            Partitions = ["system"],
            VerifyAfter = verifyAfter
        });

    private static FesWire StartVendorRun()
    {
        var wire = QueryReplies();
        wire.Reply();
        return wire;
    }

    private static FesWire QueryReplies()
    {
        var wire = new FesWire();
        wire.Reads.Enqueue(new byte[4]);
        wire.Reply();
        wire.Reads.Enqueue(new byte[4]);
        wire.Reply();
        return wire;
    }

    private static SunxiFlashPlan LoadVendorPlan(TempDirectory directory, CancellationToken token, bool useVendor = false)
    {
        const int mbrOffset = 6 * 1024;
        const int partitionOffset = mbrOffset + 16384;
        var image = new byte[partitionOffset + 2048];
        "IMAGEWTY"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), 0x100);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(24), image.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(56), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(60), 1024);
        Record(1, "12345678"u8, "1234567890___MBR"u8, "sunxi_mbr.fex"u8, mbrOffset, 16384);
        Record(2, "RFSFAT16"u8, "system"u8, "system.fex"u8, partitionOffset, 7);
        Record(3, "12345678"u8, "UBOOT_0000000000"u8, "u-boot-efex.fex"u8, partitionOffset + 512, 4);
        Record(4, "BOOT"u8, "BOOT0_0000000000"u8, "boot0_nand.fex"u8, partitionOffset + 1024, 4);
        var other = useVendor ? "vendor"u8 : "udisk"u8;
        Record(5, "RFSFAT16"u8, other, other, partitionOffset + 1536, 4);
        var mbr = image.AsSpan(mbrOffset, 16384);
        "softw411"u8.CopyTo(mbr[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(mbr[24..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(mbr[36..], 2048);
        BinaryPrimitives.WriteUInt32LittleEndian(mbr[44..], 1);
        "system"u8.CopyTo(mbr[64..]);
        BinaryPrimitives.WriteUInt32LittleEndian(mbr[(128 + 36)..], 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(mbr[(128 + 44)..], 1);
        other.CopyTo(mbr[(128 + 64)..]);
        new byte[] { 1, 2, 3, 4, 5, 6, 7 }.CopyTo(image, partitionOffset);
        return SunxiFlashPlan.Load(directory.WriteBytes("vendor.img", image), token);

        void Record(int index, ReadOnlySpan<byte> main, ReadOnlySpan<byte> sub, ReadOnlySpan<byte> name,
            int offset, int length)
        {
            var record = image.AsSpan(index * 1024, 1024);
            main.CopyTo(record[8..]);
            sub.CopyTo(record[16..]);
            BinaryPrimitives.WriteInt32LittleEndian(record[36..], length);
            BinaryPrimitives.WriteInt32LittleEndian(record[40..], length);
            BinaryPrimitives.WriteInt32LittleEndian(record[44..], offset);
            name.CopyTo(record[52..]);
        }
    }

    private static void AssertHeader(byte[] header, ushort command, uint address, uint length, uint flags)
    {
        Assert.Equal(20, header.Length);
        Assert.Equal(command, BinaryPrimitives.ReadUInt16LittleEndian(header));
        Assert.Equal(address, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)));
        Assert.Equal(length, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)));
        Assert.Equal(flags, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12)));
        Assert.Equal("AWUC"u8.ToArray(), header[16..]);
    }

    private sealed class FesWire : ISunxiEfexTransport
    {
        public List<byte[]> Writes { get; } = [];
        public Queue<byte[]> Reads { get; } = [];

        public void StatusOk()
        {
            Reads.Enqueue([3, 0x76, 0x61, 0x6A, 0, 0, 0, 0, 0, 0, 0, 0]);
            Reply();
        }

        public void ReplyPartitionAndBoot(bool twoPartitions = false)
        {
            Reply();
            Reply();
            if (twoPartitions)
            {
                Reply();
            }

            Reply();
            Reply();
            StatusOk();
            Reply();
            StatusOk();
            Reply();
        }

        public void Reply(int length = 0)
        {
            if (length > 0)
            {
                var data = new byte[length];
                data[^1] = 0xA5;
                Reads.Enqueue(data);
            }

            var ack = new byte[13];
            "AWUS"u8.CopyTo(ack);
            Reads.Enqueue(ack);
        }

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken, int? timeoutMilliseconds = null)
        {
            Writes.Add(data.ToArray());
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken, int? timeoutMilliseconds = null)
        {
            var data = Reads.Dequeue();
            Assert.Equal(data.Length, buffer.Length);
            data.AsSpan().CopyTo(buffer.Span);
            return Task.FromResult(data.Length);
        }
    }
}