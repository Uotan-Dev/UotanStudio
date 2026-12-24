using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Hash.Crc16Xmodem;
using UotanStudio.Hash.Sums;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Vendor parity tests for the UNISOC BSL wire contract: HDLC escaping and known frame vectors, the exact
/// Boot ROM version marker, running-FDL2 attach and loader metadata transcode control, native partition-name
/// termination, and session faulting on handshake write failures.
/// <para>紫光展锐 BSL 线上契约的厂商对照测试：HDLC 转义与已知帧向量、Boot ROM 版本标记的精确匹配、已运行 FDL2
/// 的挂载与加载器元数据的转义控制、原生分区名终止符，以及握手写入失败时的会话失效。</para>
/// </summary>
public class UnisocVendorParityTests
{
    [Fact]
    public void Frame_DelimiterBytesInPayload_UsesVendorTranscodeVectorAndRoundTrips()
    {
        var payload = new byte[] { 0x7E, 0x7D };
        var vector = Convert.FromHexString("7E000100027D5E7D5D817F7E");

        var encoded = UnisocFrames.EncodeCommand(UnisocCommand.StartData, payload, UnisocChecksumKind.Sum,
            transcode: true);

        Assert.Equal(vector, encoded);
        var parser = new UnisocFrameParser();
        parser.Append(vector);
        Assert.Equal(UnisocParseStatus.Frame, parser.TryRead(UnisocChecksumKind.Sum, true, out var parsed));
        Assert.Equal((ushort)UnisocCommand.StartData, parsed.Type);
        Assert.Equal(payload, parsed.Payload);
    }

    [Fact]
    public void Frame_PlainModeDelimiterPayload_SkipsEscapingAndRoundTrips()
    {
        var payload = new byte[] { 0x7E, 0x7D };
        var vector = Convert.FromHexString("7E000100027E7D817F7E");

        var encoded = UnisocFrames.EncodeCommand(UnisocCommand.StartData, payload, UnisocChecksumKind.Sum,
            transcode: false);

        Assert.Equal(vector, encoded);
        var parser = new UnisocFrameParser();
        parser.Append(vector);
        Assert.Equal(UnisocParseStatus.Frame, parser.TryRead(UnisocChecksumKind.Sum, false, out var parsed));
        Assert.Equal(payload, parsed.Payload);
    }

    [Fact]
    public async Task Open_BootRomVersionWithNonNulSixthByte_MarksSecureBoot()
    {
        var transport = new FakeTransport();
        transport.Enqueue(0x81, "SPRD3X"u8.ToArray(), UnisocChecksumKind.Crc16);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);

        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);

        Assert.Equal(UnisocBootStage.BootRom, session.Stage);
        Assert.True(session.Identity.SecureBoot);
    }

    [Fact]
    public async Task Open_EmptyUnsupportedCommand_DisablesTranscodeAndContinuesUnescaped()
    {
        var transport = new FakeTransport();
        transport.Enqueue(0xFE, [], UnisocChecksumKind.Sum);
        transport.EnqueueAck();

        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);

        Assert.Equal(UnisocBootStage.Fdl2, session.Stage);
        var types = transport.WrittenTypes();
        Assert.Contains((ushort)UnisocCommand.DisableTranscode, types);
        Assert.DoesNotContain((ushort)UnisocCommand.Connect, types);
        await WriteTildePartitionAsync(session, transport, TestContext.Current.CancellationToken);
        var start = transport.LastWrittenFrame(UnisocCommand.StartData);
        Assert.NotNull(start);
        Assert.Equal(UnisocConstants.HeaderByte, start![5]);
        Assert.Equal(0x00, start[6]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UploadFdl2_LoaderInfoRequestsDisableHdlc_DisablesTranscodeAndContinuesUnescaped(bool useNewt)
    {
        var transport = new FakeTransport();
        transport.Enqueue(0x81, "FDL1"u8.ToArray(), UnisocChecksumKind.Sum);
        transport.EnqueueAck();
        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);
        Assert.Equal(UnisocBootStage.Fdl1, session.Stage);

        transport.EnqueueAck();
        transport.EnqueueAck();
        transport.EnqueueAck();
        transport.Enqueue(0x96, LoaderMetadata(useNewt), UnisocChecksumKind.Sum);
        transport.EnqueueAck();
        await session.UploadFdl2Async(new MemoryStream(new byte[4]), 0x9EFFFE00,
            TestContext.Current.CancellationToken);

        Assert.Equal(UnisocBootStage.Fdl2, session.Stage);
        Assert.Contains((ushort)UnisocCommand.DisableTranscode, transport.WrittenTypes());
        await WriteTildePartitionAsync(session, transport, TestContext.Current.CancellationToken);
        var start = transport.LastWrittenFrame(UnisocCommand.StartData);
        Assert.NotNull(start);
        Assert.Equal(UnisocConstants.HeaderByte, start![5]);
        Assert.Equal(0x00, start[6]);
    }

    [Fact]
    public async Task Storage_PartitionTableNameWithoutTerminator_IsRejectedAndFaults()
    {
        var transport = RunningFdl2Transport();
        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);
        var record = new byte[UnisocConstants.PartitionRecordSize];
        record.AsSpan(0, UnisocConstants.PartitionNameSize).Fill(0x61);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(UnisocConstants.PartitionNameSize), 65536);
        transport.Enqueue(0xBA, record, UnisocChecksumKind.Sum, transcode: false);

        await Assert.ThrowsAsync<UnisocProtocolException>(() =>
            session.OpenStorage().ReadPartitionTableAsync(TestContext.Current.CancellationToken));
        Assert.True(transport.IsDisposed);
    }

    [Fact]
    public async Task Storage_ReadGptWhenQueryUnavailable_ReturnsNullWithoutFaulting()
    {
        var transport = RunningFdl2Transport();
        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);
        transport.Enqueue(0x84, [], UnisocChecksumKind.Sum, transcode: false);
        transport.EnqueueAck(UnisocChecksumKind.Sum, transcode: false);

        var snapshot = await session.OpenStorage().ReadGptAsync(UnisocStorageSession.DefaultGptWindowBytes,
            TestContext.Current.CancellationToken);

        Assert.Null(snapshot);
        Assert.False(transport.IsDisposed);
        Assert.Contains((ushort)UnisocCommand.ReadEnd, transport.WrittenTypes());
    }

    [Fact]
    public async Task Storage_PartitionTableNameWithNulAtLastUnit_IsAccepted()
    {
        var transport = RunningFdl2Transport();
        using var session = await UnisocDeviceSession.OpenAsync(transport, null, TestContext.Current.CancellationToken);
        var name = new string('p', 35);
        var record = new byte[UnisocConstants.PartitionRecordSize];
        for (var unit = 0; unit < name.Length; unit++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(unit * 2, 2), name[unit]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(UnisocConstants.PartitionNameSize), 65536);
        transport.Enqueue(0xBA, record, UnisocChecksumKind.Sum, transcode: false);

        var entry = Assert.Single(await session.OpenStorage().ReadPartitionTableAsync(TestContext.Current.CancellationToken));
        Assert.Equal(name, entry.Name);
        Assert.Equal(65536u, entry.SizeValue);
    }

    [Fact]
    public async Task UploadFdl1_ConnectWriteFailure_FaultsSessionAndClosesTransport()
    {
        var transport = new FakeTransport();
        transport.Enqueue(0x81, "SPRD3\0"u8.ToArray(), UnisocChecksumKind.Crc16);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);
        var options = new UnisocSessionOptions(Fdl1StartDelayMs: 0);
        using var session = await UnisocDeviceSession.OpenAsync(transport, options,
            TestContext.Current.CancellationToken);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);
        transport.EnqueueAck(UnisocChecksumKind.Crc16);
        transport.Enqueue(0x81, "FDL1"u8.ToArray(), UnisocChecksumKind.Sum);
        transport.FailConnectWrites = true;

        await Assert.ThrowsAsync<IOException>(() => session.UploadFdl1Async(new MemoryStream([0xA5]), 0x40004000,
            TestContext.Current.CancellationToken));
        Assert.True(transport.IsDisposed);
        await Assert.ThrowsAsync<UnisocProtocolException>(() =>
            session.ReadChipUidAsync(TestContext.Current.CancellationToken));
    }

    private static FakeTransport RunningFdl2Transport()
    {
        var transport = new FakeTransport();
        transport.Enqueue(0xFE, [], UnisocChecksumKind.Sum);
        transport.EnqueueAck();
        return transport;
    }

    private static byte[] LoaderMetadata(bool useNewt)
    {
        if (useNewt)
        {
            return [0x6E, 0x65, 0x77, 0x74, 0x00, 0x00, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00];
        }

        var legacy = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(legacy, 2);
        BinaryPrimitives.WriteUInt32LittleEndian(legacy.AsSpan(4), 1);
        return legacy;
    }

    private static async Task WriteTildePartitionAsync(UnisocDeviceSession session, FakeTransport transport,
        CancellationToken cancellationToken)
    {
        transport.EnqueueAck(UnisocChecksumKind.Sum, transcode: false);
        transport.EnqueueAck(UnisocChecksumKind.Sum, transcode: false);
        transport.EnqueueAck(UnisocChecksumKind.Sum, transcode: false);
        await using var image = new MemoryStream([0xA5]);
        await session.OpenStorage().WritePartitionAsync("~", image, 1, UnisocFlashOptions.ConfirmationPhrase,
            cancellationToken);
    }

    private static byte[] BuildFrame(ushort type, ReadOnlySpan<byte> payload, UnisocChecksumKind kind, bool transcode)
    {
        var raw = new byte[4 + payload.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(raw, type);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(2), (ushort)payload.Length);
        payload.CopyTo(raw.AsSpan(4));
        var checksum = kind == UnisocChecksumKind.Crc16
            ? Crc16Xmodem.Compute(raw.AsSpan(0, 4 + payload.Length))
            : SprdChecksum16.Compute(raw.AsSpan(0, 4 + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(4 + payload.Length), checksum);
        var frame = new List<byte> { UnisocConstants.HeaderByte };
        foreach (var value in raw)
        {
            if (transcode && value is UnisocConstants.HeaderByte or UnisocConstants.EscapeByte)
            {
                frame.Add(UnisocConstants.EscapeByte);
                frame.Add((byte)(value ^ UnisocConstants.EscapeMask));
            }
            else
            {
                frame.Add(value);
            }
        }

        frame.Add(UnisocConstants.HeaderByte);
        return [.. frame];
    }

    private sealed class FakeTransport : IUnisocTransport
    {
        private readonly Queue<byte[]> _replies = new();
        private readonly List<byte[]> _writes = [];
        private byte[]? _pending;

        public bool IsDisposed { get; private set; }

        public bool FailConnectWrites { get; set; }

        public void Enqueue(ushort type, byte[] payload, UnisocChecksumKind kind, bool transcode = true) =>
            _replies.Enqueue(BuildFrame(type, payload, kind, transcode));

        public void EnqueueAck(UnisocChecksumKind kind = UnisocChecksumKind.Sum, bool transcode = true) =>
            Enqueue(0x80, [], kind, transcode);

        public IReadOnlyList<ushort> WrittenTypes() => _writes
            .Where(frame => frame.Length >= 3 && frame[0] == UnisocConstants.HeaderByte)
            .Select(frame => BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1)))
            .ToList();

        public byte[]? LastWrittenFrame(UnisocCommand command)
        {
            for (var index = _writes.Count - 1; index >= 0; index--)
            {
                var frame = _writes[index];
                if (frame.Length >= 5 && frame[0] == UnisocConstants.HeaderByte &&
                    BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1)) == (ushort)command)
                {
                    return frame;
                }
            }

            return null;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken,
            int? timeoutMilliseconds = null)
        {
            var frame = data.ToArray();
            if (FailConnectWrites && frame.Length >= 3 &&
                BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1)) == (ushort)UnisocCommand.Connect)
            {
                throw new IOException("simulated CONNECT write failure");
            }

            _writes.Add(frame);
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken,
            int? timeoutMilliseconds = null)
        {
            byte[] source;
            if (_pending is { } pending)
            {
                source = pending;
                _pending = null;
            }
            else if (_replies.Count > 0)
            {
                source = _replies.Dequeue();
            }
            else
            {
                return Task.FromResult(0);
            }

            var count = Math.Min(source.Length, buffer.Length);
            source.AsSpan(0, count).CopyTo(buffer.Span);
            if (source.Length > count)
            {
                _pending = source[count..];
            }

            return Task.FromResult(count);
        }

        public void Dispose() => IsDisposed = true;
    }
}