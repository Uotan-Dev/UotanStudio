using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkXFlashOptionalDownloadActTests
{
    private const uint Magic = 0xFEEEEEEF;
    private const int BlockSize = 512;

    private static byte[] FrameHeader(uint payloadLength)
    {
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), payloadLength);
        return header;
    }

    private static void EnqueueStatusFrame(Queue<byte[]> pending)
    {
        pending.Enqueue(FrameHeader(2));
        pending.Enqueue(new byte[2]);
    }

    private static void EnqueuePayloadFrame(Queue<byte[]> pending, uint value)
    {
        pending.Enqueue(FrameHeader(4));
        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, value);
        pending.Enqueue(payload);
    }

    private static MtkXFlashStorageInfo CreateNorStorage()
    {
        var geometry = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(geometry, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(geometry.AsSpan(4), BlockSize);
        BinaryPrimitives.WriteUInt64LittleEndian(geometry.AsSpan(8), 2 * BlockSize);
        var packetLengths = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(packetLengths, BlockSize);
        BinaryPrimitives.WriteUInt32LittleEndian(packetLengths.AsSpan(4), BlockSize);
        return MtkXFlashStorageInfo.Parse(MtkXFlashStorageKind.Nor, geometry, packetLengths);
    }

    private static MtkSession CreateReadySession(ScriptedCommTransport transport)
    {
        var session = new MtkSession(transport);
        var type = typeof(MtkSession);
        type.GetField("_state", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, MtkSessionState.XFlashStorageReady);
        type.GetField("<XFlashStorage>k__BackingField",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, CreateNorStorage());
        type.GetField("_xflash", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, new MtkXFlashChannel(transport));
        return session;
    }

    private static List<uint> ExtractWordPayloads(IReadOnlyList<byte[]> writes)
    {
        var words = new List<uint>();
        for (var index = 0; index + 1 < writes.Count; index++)
        {
            var header = writes[index];
            var payload = writes[index + 1];
            if (header.Length == 12 && payload.Length == 4
                && BinaryPrimitives.ReadUInt32LittleEndian(header) == Magic
                && BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)) == 1
                && BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)) == 4)
            {
                words.Add(BinaryPrimitives.ReadUInt32LittleEndian(payload));
            }
        }

        return words;
    }

    private static uint ReadHeaderWord(byte[] chunk, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(chunk.AsSpan(offset));

    [Fact]
    public async Task WriteXFlashStorageAsync_SingleBlock_IssuesPostWriteOptionalDownloadAct()
    {
        var transport = new ScriptedCommTransport();
        var pending = new Queue<byte[]>();
        var headerPayloadLength = 0u;
        transport.OnWrite = written =>
        {
            if (written.Length == 12 && ReadHeaderWord(written, 0) == Magic
                && ReadHeaderWord(written, 4) == 1)
            {
                headerPayloadLength = ReadHeaderWord(written, 8);
            }
            else if (written.Length == 4 && headerPayloadLength == 4)
            {
                var word = BinaryPrimitives.ReadUInt32LittleEndian(written);
                if (word is 0x010004 or 0x010009 or 0x080005)
                {
                    EnqueueStatusFrame(pending);
                    if (word == 0x080005)
                    {
                        EnqueuePayloadFrame(pending, 0);
                        EnqueueStatusFrame(pending);
                    }
                }
            }
            else if (written.Length == 56 && headerPayloadLength == 56)
            {
                EnqueueStatusFrame(pending);
            }
            else if (written.Length == BlockSize && headerPayloadLength == BlockSize)
            {
                EnqueueStatusFrame(pending);
                EnqueueStatusFrame(pending);
            }

            if (pending.Count == 0)
            {
                return [];
            }

            var responses = pending.ToArray();
            pending.Clear();
            return responses;
        };

        using var session = CreateReadySession(transport);
        using var source = new MemoryStream(new byte[BlockSize]);
        await session.WriteXFlashStorageAsync(8, 0, BlockSize, source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(MtkSessionState.Faulted, session.State);
        var words = ExtractWordPayloads(transport.Writes);
        var devctrlIndex = words.IndexOf(0x010009);
        Assert.True(devctrlIndex >= 0);
        Assert.True(devctrlIndex + 1 < words.Count);
        Assert.Equal(0x080005u, words[(int)devctrlIndex + 1]);
        Assert.Contains(session.Evidence, evidence => evidence.Protocol == "mtk"
            && evidence.Phase == "xflash-optional-download-act"
            && evidence.Outcome == CommandOutcomeKind.Completed);
    }
}