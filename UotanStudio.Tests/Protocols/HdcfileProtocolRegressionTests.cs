using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using UotanStudio.Comm.Protocols.Hdc;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HdcfileProtocolRegressionTests
{
    [Theory]
    [InlineData(true, 8, 5, 418611)]
    [InlineData(true, 8, 1, 418611)]
    [InlineData(true, 8, 4, 49152)]
    [InlineData(true, 8, 128, 49152)]
    [InlineData(true, 0, 0, 49152)]
    [InlineData(false, 8, 5, 49152)]
    public void SendStreamBody_FileBegin_UsesMutuallySupportedChunkSize(bool huge, int size, int flags, int chunkSize)
    {
        var channel = new FileChannel(huge);
        var features = new byte[size];
        if (size > 0)
        {
            features[0] = (byte)flags;
        }

        channel.Reply(HdcCommand.FileBegin, features);
        channel.Reply(HdcCommand.FileFinish, [1]);
        var bytes = new byte[chunkSize + 1];
        bytes[chunkSize - 1] = 0xA5;
        bytes[chunkSize] = 0x5A;
        using var source = new MemoryStream(bytes);

        HdcTransferEngine.SendStreamBody(channel, source, source.Length, false, null, TestContext.Current.CancellationToken);

        Assert.Collection(channel.Sent,
            first =>
            {
                Assert.Equal(HdcCommand.FileData, first.Command);
                Assert.Equal(chunkSize + 64, first.Payload.Length);
                Assert.Equal(0xA5, first.Payload[^1]);
            },
            last =>
            {
                Assert.Equal(HdcCommand.FileData, last.Command);
                Assert.Equal(65, last.Payload.Length);
                Assert.Equal(0x5A, last.Payload[64]);
                Assert.Equal((long)chunkSize, HdcTransferCodec.DecodeChunk(last.Payload).Offset);
            },
            finish =>
            {
                Assert.Equal(HdcCommand.FileFinish, finish.Command);
                Assert.Equal(new byte[] { 0 }, finish.Payload);
            });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    public void SendStreamBody_InvalidFeatureLength_RejectsBeforeReadingOrSendingData(int size)
    {
        var channel = new FileChannel(true);
        channel.Reply(HdcCommand.FileBegin, new byte[size]);
        using var source = new MemoryStream([42]);

        Assert.Throws<InvalidDataException>(() => HdcTransferEngine.SendStreamBody(channel, source, 1, false, null,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, source.Position);
        Assert.Empty(channel.Sent);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ReceiveContents_LocalCapability_AdvertisesOnlyHugeBufferBit(bool huge, int expected)
    {
        var channel = new FileChannel(huge);
        var bytes = new byte[huge ? 81920 : 4096];
        bytes[^1] = 42;
        channel.Reply(HdcCommand.FileData, HdcTransferCodec.EncodeChunk(0, bytes));
        using var output = new MemoryStream();

        HdcTransferEngine.ReceiveContents(channel, new TransferConfig { FileSize = bytes.Length }, output, null,
            TestContext.Current.CancellationToken);

        Assert.Equal(bytes, output.ToArray());
        Assert.Collection(channel.Sent,
            begin =>
            {
                Assert.Equal(HdcCommand.FileBegin, begin.Command);
                Assert.Equal(new byte[] { (byte)expected, 0, 0, 0, 0, 0, 0, 0 }, begin.Payload);
            },
            finish =>
            {
                Assert.Equal(HdcCommand.FileFinish, finish.Command);
                Assert.Equal(new byte[] { 1 }, finish.Payload);
            });
    }

    [Theory]
    [InlineData(44, '\0', false)]
    [InlineData(44, 'H', true)]
    [InlineData(108, 'H', true)]
    [InlineData(108, 'X', false)]
    public async Task OpenAsync_ServerGreeting_UsesOnlyHugeBufferTag(int length, char tag, bool expected)
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var server = new HdcServerClient(port: ((IPEndPoint)listener.LocalEndpoint).Port);
        var opening = HdcServerTaskChannel.OpenAsync(server, "test", "file recv test", guard.Token);
        using var peer = await listener.AcceptTcpClientAsync(guard.Token);
        var frame = new byte[4 + length];
        BinaryPrimitives.WriteInt32BigEndian(frame, length);
        "OHOS HDC"u8.CopyTo(frame.AsSpan(4));
        frame[4 + 10] = (byte)'H';
        frame[4 + 11] = (byte)tag;
        await peer.GetStream().WriteAsync(frame, guard.Token);

        using var channel = await opening;

        Assert.Equal(expected, ((IHdcTaskChannel)channel).SupportsHugeBuffer);
    }

    [Theory]
    [InlineData(-1000000000L, "80EC94A3FCFFFFFFFF01")]
    [InlineData(-1L, "FFFFFFFFFFFFFFFFFF01")]
    [InlineData(0L, "00")]
    [InlineData(1L, "01")]
    [InlineData(long.MinValue, "80808080808080808001")]
    [InlineData(long.MaxValue, "FFFFFFFFFFFFFFFF7F")]
    public void TransferConfig_SignedNanoseconds_UsesUnsignedWireBits(long time, string varint)
    {
        var expected = Convert.FromHexString("080110" + varint + "1880EC94A3FCFFFFFFFF0122002A00320038004000480152005A0062006A00");
        var config = new TransferConfig { FileSize = 1, Atime = time, Mtime = -1000000000 };

        Assert.Equal(expected, HdcSyncClient.SerializeTransferConfig(config));
        var decoded = HdcSyncClient.DeserializeTransferConfig(expected);

        Assert.Equal(time, decoded.Atime);
        Assert.Equal(-1000000000L, decoded.Mtime);
    }

    [Fact]
    public void TransferConfig_SizeBeyondSignedRange_StillRejectsInvalidSize()
    {
        var data = Convert.FromHexString("08808080808080808080011000180022002A00320038004000480152005A0062006A00");

        Assert.Throws<OverflowException>(() => HdcSyncClient.DeserializeTransferConfig(data));
        Assert.Throws<ArgumentOutOfRangeException>(() => HdcSyncClient.SerializeTransferConfig(new TransferConfig { FileSize = -1 }));
    }

    [Theory]
    [InlineData(HdcCommand.DirMode, "")]
    [InlineData(HdcCommand.FileMode, "01")]
    [InlineData(HdcCommand.FileBegin, "")]
    public void SendStream_InvalidModeAcknowledgement_StopsBeforeFileCheck(HdcCommand reply, string payload)
    {
        var channel = new FileChannel(false);
        channel.Reply(reply, Convert.FromHexString(payload));
        using var source = new MemoryStream([1]);
        var mode = Convert.FromHexString("08ED830210E80718E90722002A00");

        Assert.Throws<InvalidDataException>(() => HdcTransferEngine.SendStream(channel, source, "/data/test", 1, false,
            false, null, TestContext.Current.CancellationToken, mode));

        Assert.Equal(HdcCommand.FileMode, Assert.Single(channel.Sent).Command);
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void SendStream_CancelledWithModeAcknowledgement_DoesNotStartFile()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var channel = new FileChannel(false) { OnRead = cancellation.Cancel };
        channel.Reply(HdcCommand.FileMode, []);
        using var source = new MemoryStream([1]);

        Assert.Throws<OperationCanceledException>(() => HdcTransferEngine.SendStream(channel, source, "/data/test", 1,
            false, false, null, cancellation.Token, Convert.FromHexString("08ED830210E80718E90722002A00")));

        Assert.Equal(HdcCommand.FileMode, Assert.Single(channel.Sent).Command);
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void PrepareMode_IllegalTypeBitsOrContext_RejectsMetadataBeforeTransfer()
    {
        using var source = new MemoryStream([1]);

        Assert.Throws<ArgumentOutOfRangeException>(() => HdcTransferEngine.PrepareMode(source,
            _ => new HdcFileMode((UnixFileMode)0x8000, 1, 2)));
        Assert.Throws<ArgumentException>(() => HdcTransferEngine.PrepareMode(source,
            _ => new HdcFileMode(0, 1, 2, "bad\0label")));
        Assert.Throws<ArgumentException>(() => HdcTransferEngine.PrepareMode(source,
            _ => new HdcFileMode(0, 1, 2, new string('a', 61440))));
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void SendDirectory_ModeEnabled_SendsDirectoriesOnceAndPerFileMetadata()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var child = temp.CreateSubdirectory("root").CreateSubdirectory("sub");
            File.WriteAllBytes(Path.Combine(child.FullName, "a"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(child.FullName, "b"), new byte[] { 2 });
            var ct = TestContext.Current.CancellationToken;
            var directories = new List<DirectoryInfo>();
            var (root, files) = HdcTransferEngine.CollectDirectoryFiles(child.Parent!.FullName, 2, 2, ct, directories);
            var channel = new FileChannel(false);
            channel.Reply(HdcCommand.FileMode, []);
            channel.Reply(HdcCommand.FileMode, []);
            channel.Reply(HdcCommand.FileMode, []);
            channel.Reply(HdcCommand.FileBegin, []);
            channel.Reply(HdcCommand.FileFinish, [1]);
            channel.Reply(HdcCommand.FileMode, []);
            channel.Reply(HdcCommand.FileBegin, []);
            channel.Reply(HdcCommand.FileFinish, [1]);

            HdcTransferEngine.SendDirectory(channel, root, files, "/data/test", false, false, null, ct,
                entry => new HdcFileMode((UnixFileMode)0x1ED, entry?.Name == "b" ? 2u : 1u, 3), directories);

            Assert.Equal(new[] { 3006, 3007, 3007, 3001, 3003, 3006, 3001, 3003, 3004 },
                channel.Sent.Select(frame => (int)frame.Command));
            Assert.Equal(Convert.FromHexString("08ED83021001180322002A00"), channel.Sent[0].Payload);
            Assert.Equal(Convert.FromHexString("08ED83011001180322002A08726F6F742F737562"), channel.Sent[1].Payload);
            Assert.Equal(Convert.FromHexString("08ED83011001180322002A04726F6F74"), channel.Sent[2].Payload);
            Assert.Equal(Convert.FromHexString("08ED83021002180322002A00"), channel.Sent[5].Payload);
            Assert.Equal(new byte[] { 0 }, channel.Sent[8].Payload);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private sealed class FileChannel(bool huge) : IHdcTaskChannel
    {
        private readonly Queue<HdcMessage> _replies = new();
        public List<(HdcCommand Command, byte[] Payload)> Sent { get; } = [];
        public bool IsClosed => _replies.Count == 0;
        public bool SupportsHugeBuffer => huge;

        public void Reply(HdcCommand command, byte[] payload) => _replies.Enqueue(new HdcMessage(command, 0, 0, payload));

        public Action? OnRead { get; init; }

        public HdcMessage? ReadMessage(int timeoutMs, CancellationToken cancellationToken)
        {
            OnRead?.Invoke();
            return _replies.Dequeue();
        }

        public void SendCommand(HdcCommand command, byte[] payload) => Sent.Add((command, payload));
    }
}