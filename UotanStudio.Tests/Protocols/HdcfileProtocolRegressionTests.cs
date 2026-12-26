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

    private sealed class FileChannel(bool huge) : IHdcTaskChannel
    {
        private readonly Queue<HdcMessage> _replies = new();
        public List<(HdcCommand Command, byte[] Payload)> Sent { get; } = [];
        public bool IsClosed => _replies.Count == 0;
        public bool SupportsHugeBuffer => huge;

        public void Reply(HdcCommand command, byte[] payload) => _replies.Enqueue(new HdcMessage(command, 0, 0, payload));

        public HdcMessage? ReadMessage(int timeoutMs, CancellationToken cancellationToken) => _replies.Dequeue();

        public void SendCommand(HdcCommand command, byte[] payload) => Sent.Add((command, payload));
    }
}