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
            VerifyAfter = false
        });
        var wire = new FesWire();
        wire.Reply(4);
        wire.Reply(4);
        wire.Reply();
        wire.Reads.Enqueue([3, 0x76, 0x61, 0x6A, 0, 0, 0, 0, 0, 0, 0, 0]);
        for (var i = 0; i < 6; i++)
        {
            wire.Reply();
        }

        await flasher.ExecuteAsync(new SunxiFesSession(wire), cancellationToken: token);

        const uint firstSector = SunxiCardImageBuilder.FirstUsableLba;
        AssertHeader(wire.Writes[6], 0x0206, firstSector, Chunk, 0x8000);
        Assert.Equal(data[..Chunk], wire.Writes[7]);
        AssertHeader(wire.Writes[8], 0x0206, firstSector + 128, 512, 0x18000);
        Assert.Equal(data[Chunk..], wire.Writes[9]);
        Assert.Empty(wire.Reads);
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