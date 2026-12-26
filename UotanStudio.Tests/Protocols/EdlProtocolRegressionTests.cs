using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>Checks the device acknowledgement required to complete a Sahara upload.
/// <para>验证完成 Sahara 上传所需的设备确认。</para></summary>
public sealed class EdlProtocolRegressionTests
{
    private const uint FirehoseId = 13;
    private const uint OtherId = 36;

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public async Task HandshakeAsync_MissingDoneResponseOrNextHello_ReportsTimeoutWithoutCompletion(
        bool pendingReceived, bool multipleImages, bool allowSinglePending)
    {
        using var transport = CreateUpload(pendingReceived ? 0u : null);
        using var programmer = new MemoryStream([0xA5]);
        using var other = new MemoryStream([0x5A]);
        var images = new Dictionary<uint, Stream> { [FirehoseId] = programmer };
        if (multipleImages)
        {
            images.Add(OtherId, other);
        }

        var sahara = new SaharaProtocol(transport, timeoutMs: 50) { AllowSingleFirehosePendingCompletion = allowSinglePending };
        var completions = 0;
        sahara.HandshakeComplete += (_, _) => completions++;
        try
        {
            var error = await Assert.ThrowsAsync<EdlException>(() =>
                sahara.HandshakeAsync(images, TestContext.Current.CancellationToken));

            Assert.Equal(EdlErrorCode.ReadPortTimeout, error.ErrorCode);
            Assert.Equal(0, completions);
            Assert.False(sahara.FirehoseAlreadyRunning);
            AssertUploadWrites(transport);
        }
        finally
        {
            sahara.Dispose();
        }
    }

    [Theory]
    [InlineData(1u, false)]
    [InlineData(0u, true)]
    public async Task HandshakeAsync_CompleteOrOptedInSingleFirehosePending_CompletesOnce(uint status, bool allowSinglePending)
    {
        using var transport = CreateUpload(status);
        using var programmer = new MemoryStream([0xA5]);
        var sahara = new SaharaProtocol(transport, timeoutMs: 50) { AllowSingleFirehosePendingCompletion = allowSinglePending };
        var completions = new List<SaharaMode>();
        sahara.HandshakeComplete += (_, mode) => completions.Add(mode);
        try
        {
            var mode = await sahara.HandshakeAsync(programmer, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(SaharaMode.ImageTxPending, mode);
            Assert.Equal(mode, Assert.Single(completions));
            AssertUploadWrites(transport);
        }
        finally
        {
            sahara.Dispose();
        }
    }

    private static ScriptedCommTransport CreateUpload(uint? doneStatus)
    {
        var transport = new ScriptedCommTransport();
        transport.Enqueue(Packet(1, 48, 2, 1, 0x400, 0, 0, 0, 0, 0, 0, 0));
        transport.Enqueue(Packet(3, 20, FirehoseId, 0, 1));
        transport.Enqueue(Packet(4, 16, FirehoseId, 0));
        if (doneStatus is { } status)
        {
            transport.Enqueue(Packet(6, 12, status));
        }

        return transport;
    }

    private static void AssertUploadWrites(ScriptedCommTransport transport) =>
        Assert.Collection(transport.Writes,
            hello => Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(hello)),
            payload => Assert.Equal(new byte[] { 0xA5 }, payload),
            done => Assert.Equal(Packet(5, 8), done));

    private static byte[] Packet(params ReadOnlySpan<uint> words)
    {
        var packet = new byte[words.Length * sizeof(uint)];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(i * sizeof(uint)), words[i]);
        }

        return packet;
    }
}