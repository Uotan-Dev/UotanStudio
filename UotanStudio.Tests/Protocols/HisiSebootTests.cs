using System.Buffers.Binary;
using System.IO.Ports;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc16Xmodem;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HisiSebootTests
{
    private static readonly byte[] Ack = [0x06];
    private static readonly byte[] Nak = [0x15];
    private static readonly byte[] CrcRequest = [0x43];
    private static readonly byte[] Eot = [0x04];

    private static byte[] AckFrame(byte result = 0, byte errorCode = 0)
        => HisiSebootFrames.Acknowledge(HisiSebootStartFlag.Current, result, errorCode);

    private static HisiSebootImage Image(uint length, string fileName = "loader.bin")
        => new()
        {
            FileName = fileName,
            Address = 0x00020000,
            EraseSize = 0x00001000,
            Length = length,
        };

    [Fact]
    public void FrameCodec_ComputeChecksum_MatchesCrc16XmodemKnownVector()
    {
        Assert.Equal((ushort)0x31C3, HisiSebootFrameCodec.ComputeChecksum("123456789"u8));
        Assert.Equal((ushort)0x0000, HisiSebootFrameCodec.ComputeChecksum([]));
    }

    [Theory]
    [InlineData(HisiSebootBootStage.Rom, HisiSebootStartFlag.Current, "EFBEADDE1200F00F00C2010008010000E064")]
    [InlineData(HisiSebootBootStage.Loader, HisiSebootStartFlag.Current, "EFBEADDE12000FF000C2010008010000D985")]
    [InlineData(HisiSebootBootStage.Rom, HisiSebootStartFlag.Legacy, "C8D7E6F51200F00F00C20100080100002FD0")]
    [InlineData(HisiSebootBootStage.Loader, HisiSebootStartFlag.Legacy, "C8D7E6F512000FF000C20100080100001631")]
    public void Frames_Handshake_MatchesReferenceWireBytes(HisiSebootBootStage stage, HisiSebootStartFlag startFlag,
        string expectedHex)
    {
        var frame = HisiSebootFrames.Handshake(stage, startFlag);

        Assert.Equal(Convert.FromHexString(expectedHex), frame);
        Assert.Equal(18, frame.Length);
        Assert.True(HisiSebootFrameCodec.TryDecode(frame, out var decoded, out var consumed));
        Assert.Equal(18, consumed);
        Assert.Equal(startFlag, decoded!.StartFlag);
        Assert.Equal(8, decoded.Payload.Length);
    }

    [Fact]
    public void Frames_FlashDownload_EncodesLittleEndianFieldsAndChecksum()
    {
        var frame = HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, 0x00020000u, 0x12345678u, 0x00001000u,
            HisiSebootFlashType.Rom);

        Assert.Equal("EFBEADDE1800D22D00000200785634120010000002FDAEF5", Convert.ToHexString(frame));
        Assert.True(HisiSebootFrameCodec.TryDecode(frame, out var decoded, out var consumed));
        Assert.Equal(24, consumed);
        Assert.Equal(HisiSebootFrameType.FlashDownload, decoded!.Type);
        Assert.Equal(14, decoded.Payload.Length);
        Assert.Equal(0x00020000u, BinaryPrimitives.ReadUInt32LittleEndian(decoded.Payload.Span));
        Assert.Equal(0x12345678u, BinaryPrimitives.ReadUInt32LittleEndian(decoded.Payload.Span[4..]));
        Assert.Equal(0x00001000u, BinaryPrimitives.ReadUInt32LittleEndian(decoded.Payload.Span[8..]));
        Assert.Equal((byte)HisiSebootFlashType.Rom, decoded.Payload.Span[12]);
        Assert.Equal(unchecked((byte)~decoded.Payload.Span[12]), decoded.Payload.Span[13]);
    }

    [Fact]
    public void Frames_CheckHashRequest_MatchesReferenceLayout()
    {
        var frame = HisiSebootFrames.CheckHashRequest(HisiSebootStartFlag.Current, 0x00020000u, 0x00001000u);

        Assert.Equal("EFBEADDE1600B54A0000000000100000000002008EF1", Convert.ToHexString(frame));
    }

    [Fact]
    public void Frames_AllBuilders_UseExpectedTypeLengthAndInverse()
    {
        AssertFrame(HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, 1, 2, 3),
            HisiSebootFrameType.FlashDownload, 24);
        AssertFrame(HisiSebootFrames.FactoryDownload(HisiSebootStartFlag.Current, 1, 2, 3, 0),
            HisiSebootFrameType.FactoryDownload, 24);
        AssertFrame(HisiSebootFrames.OtpDownload(HisiSebootStartFlag.Current, 2), HisiSebootFrameType.OtpDownload, 14);
        AssertFrame(HisiSebootFrames.ReadEfuse(HisiSebootStartFlag.Current, 1, 2), HisiSebootFrameType.ReadEfuse, 14);
        AssertFrame(HisiSebootFrames.CheckHashRequest(HisiSebootStartFlag.Current, 1, 2),
            HisiSebootFrameType.CheckHash, 22);
        AssertFrame(HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 1, 2), HisiSebootFrameType.Upload, 18);
        AssertFrame(HisiSebootFrames.Lock(HisiSebootStartFlag.Current, 1), HisiSebootFrameType.Lock, 12);
        AssertFrame(HisiSebootFrames.Reset(HisiSebootStartFlag.Current, 1), HisiSebootFrameType.Reset, 12);
        AssertFrame(HisiSebootFrames.VersionDownload(HisiSebootStartFlag.Current, 2),
            HisiSebootFrameType.VersionDownload, 14);
        AssertFrame(HisiSebootFrames.NvDownload(HisiSebootStartFlag.Current, 1, 2, 3, 4, 5),
            HisiSebootFrameType.NvDownload, 26);
        AssertFrame(HisiSebootFrames.SwitchDfu(HisiSebootStartFlag.Current, 1), HisiSebootFrameType.SwitchDfu, 12);
        AssertFrame(AckFrame(), HisiSebootFrameType.Acknowledge, 12);
    }

    [Fact]
    public void Frames_UploadAndNvLayouts_UseReferenceFieldOrder()
    {
        var upload = HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 0x00020000u, 0x00000010u);
        Assert.True(HisiSebootFrameCodec.TryDecode(upload, out var uploadFrame, out _));
        Assert.Equal(0x00000010u, BinaryPrimitives.ReadUInt32LittleEndian(uploadFrame!.Payload.Span));
        Assert.Equal(0x00020000u, BinaryPrimitives.ReadUInt32LittleEndian(uploadFrame.Payload.Span[4..]));

        var nv = HisiSebootFrames.NvDownload(HisiSebootStartFlag.Current, 0x00001000u, 0x20u, 0x30u, 2, 1);
        Assert.True(HisiSebootFrameCodec.TryDecode(nv, out var nvFrame, out _));
        Assert.Equal(0x00001000u, BinaryPrimitives.ReadUInt32LittleEndian(nvFrame!.Payload.Span));
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(nvFrame.Payload.Span[4..]));
        Assert.Equal(0x30u, BinaryPrimitives.ReadUInt32LittleEndian(nvFrame.Payload.Span[8..]));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(nvFrame.Payload.Span[12..]));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(nvFrame.Payload.Span[14..]));
    }

    [Fact]
    public void FrameCodec_TryDecode_RejectsCorruptedOrOversizedFrames()
    {
        var frame = HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 0x00020000u, 4);
        var badStart = frame.ToArray();
        badStart[0] = 0x00;
        Assert.False(HisiSebootFrameCodec.TryDecode(badStart, out _, out _));
        var badType = frame.ToArray();
        badType[7] ^= 0xFF;
        Assert.False(HisiSebootFrameCodec.TryDecode(badType, out _, out _));
        var badCrc = frame.ToArray();
        badCrc[^1] ^= 0x01;
        Assert.False(HisiSebootFrameCodec.TryDecode(badCrc, out _, out _));
        Assert.False(HisiSebootFrameCodec.TryDecode(frame.AsSpan(0, frame.Length - 1), out _, out _));
        var oversized = frame.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(oversized.AsSpan(4), (ushort)(HisiSebootFrameCodec.MaxFrameLength + 1));
        Assert.False(HisiSebootFrameCodec.TryDecode(oversized, out _, out _));
        var undersized = frame.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(undersized.AsSpan(4), 4);
        Assert.False(HisiSebootFrameCodec.TryDecode(undersized, out _, out _));
        Assert.False(HisiSebootFrameCodec.TryDecode(frame.AsSpan(0, 3), out _, out _));
    }

    [Fact]
    public void FrameCodec_TryDecode_LegacyStartFlagRoundTrips()
    {
        var frame = HisiSebootFrames.CheckHashRequest(HisiSebootStartFlag.Legacy, 0x00020000u, 0x00001000u);

        Assert.True(HisiSebootFrameCodec.TryDecode(frame, out var decoded, out var consumed));

        Assert.Equal(frame.Length, consumed);
        Assert.Equal(HisiSebootStartFlag.Legacy, decoded!.StartFlag);
        Assert.Equal(HisiSebootFrameType.CheckHash, decoded.Type);
        Assert.Equal(12, decoded.Payload.Length);
    }

    [Fact]
    public void Frames_AcknowledgeAndHashResult_RoundTripPayloads()
    {
        var ackBytes = AckFrame(0x5A, 0x12);
        Assert.True(HisiSebootFrameCodec.TryDecode(ackBytes, out var ackFrame, out _));
        Assert.True(HisiSebootFrames.TryReadAcknowledge(ackFrame!, out var result, out var errorCode));
        Assert.Equal((byte)0x5A, result);
        Assert.Equal((byte)0x12, errorCode);

        var hash = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var hashBytes = HisiSebootFrames.CheckHashResult(HisiSebootStartFlag.Current, hash, 7);
        Assert.Equal(46, hashBytes.Length);
        Assert.True(HisiSebootFrameCodec.TryDecode(hashBytes, out var hashFrame, out _));
        Assert.True(HisiSebootFrames.TryReadHashResult(hashFrame!, out var parsed));
        Assert.Equal(hash, parsed);
        Assert.Equal(7u, BinaryPrimitives.ReadUInt32LittleEndian(hashFrame!.Payload.Span));
        Assert.False(HisiSebootFrames.TryReadHashResult(ackFrame!, out _));
    }

    [Fact]
    public void Ymodem_EncodeHeader_MatchesReferenceLayoutAndParses()
    {
        var header = HisiSebootYmodem.EncodeHeader(0, "loader.bin", 1234);

        Assert.Equal(133, header.Length);
        Assert.Equal((byte)0x01, header[0]);
        Assert.Equal((byte)0x00, header[1]);
        Assert.Equal((byte)0xFF, header[2]);
        Assert.Equal("loader.bin"u8.ToArray(), header.AsSpan(3, 10).ToArray());
        Assert.Equal((byte)0x00, header[13]);
        Assert.Equal("1234"u8.ToArray(), header.AsSpan(14, 4).ToArray());
        Assert.All(header.AsSpan(18, 131 - 18).ToArray(), value => Assert.Equal((byte)0, value));
        var crc = Crc16Xmodem.Compute(header.AsSpan(3, 128));
        Assert.Equal((byte)(crc >> 8), header[131]);
        Assert.Equal((byte)crc, header[132]);
        Assert.True(HisiSebootYmodem.TryParseHeader(header, out var name, out var size));
        Assert.Equal("loader.bin", name);
        Assert.Equal(1234u, size);
    }

    [Fact]
    public void Ymodem_EncodeHeader_RejectsInvalidNames()
    {
        Assert.ThrowsAny<ArgumentException>(() => HisiSebootYmodem.EncodeHeader(0, string.Empty, 1));
        Assert.ThrowsAny<ArgumentException>(() => HisiSebootYmodem.EncodeHeader(0, "bad\nname", 1));
        Assert.ThrowsAny<ArgumentException>(() => HisiSebootYmodem.EncodeHeader(0, new string('a', 130), 1));
    }

    [Theory]
    [InlineData(128, 0x01)]
    [InlineData(1024, 0x02)]
    [InlineData(2048, 0x0A)]
    [InlineData(4096, 0x0B)]
    [InlineData(8192, 0x0C)]
    public void Ymodem_EncodeData_SupportedSizesUseStartByteAndPad(int packetSize, byte startByte)
    {
        var payload = "abc"u8.ToArray();
        var packet = HisiSebootYmodem.EncodeData(7, payload, packetSize);

        Assert.Equal(packetSize + 5, packet.Length);
        Assert.Equal(startByte, packet[0]);
        Assert.Equal((byte)7, packet[1]);
        Assert.Equal(unchecked((byte)~7), packet[2]);
        Assert.Equal(payload, packet.AsSpan(3, 3).ToArray());
        Assert.All(packet.AsSpan(6, packetSize - 3).ToArray(), value => Assert.Equal((byte)0, value));
        var crc = Crc16Xmodem.Compute(packet.AsSpan(3, packetSize));
        Assert.Equal((byte)(crc >> 8), packet[packetSize + 3]);
        Assert.Equal((byte)crc, packet[packetSize + 4]);
        Assert.True(HisiSebootYmodem.TryDecode(packet, out var decoded, out var consumed));
        Assert.Equal(packet.Length, consumed);
        Assert.False(decoded!.IsControl);
        Assert.Equal((byte)7, decoded.Number);
        Assert.Equal(packetSize, decoded.PacketSize);
        Assert.Equal(payload, decoded.Data.Span[..3].ToArray());
    }

    [Fact]
    public void Ymodem_EncodeData_KnownShortVectorMatchesReference()
    {
        var packet = HisiSebootYmodem.EncodeData(1, "abc"u8, 128);

        Assert.Equal("0101FE616263", Convert.ToHexString(packet.AsSpan(0, 6)));
        Assert.Equal("C578", Convert.ToHexString(packet.AsSpan(131, 2)));
    }

    [Fact]
    public void Ymodem_EncodeData_OversizedPayloadOrUnsupportedSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HisiSebootYmodem.EncodeData(1, new byte[129], 128));
        Assert.Throws<ArgumentOutOfRangeException>(() => HisiSebootYmodem.EncodeData(1, [1], 256));
    }

    [Fact]
    public void Ymodem_ZeroHeaderAndControlBytes_DecodeAsExpected()
    {
        var zero = HisiSebootYmodem.EncodeZeroHeader();

        Assert.Equal(133, zero.Length);
        Assert.Equal((byte)0x01, zero[0]);
        Assert.Equal((byte)0x00, zero[1]);
        Assert.Equal((byte)0xFF, zero[2]);
        Assert.All(zero.AsSpan(3, 128).ToArray(), value => Assert.Equal((byte)0, value));
        Assert.Equal((byte)0, zero[131]);
        Assert.Equal((byte)0, zero[132]);
        Assert.False(HisiSebootYmodem.TryParseHeader(zero, out _, out _));
        foreach (var control in new byte[] { 0x04, 0x06, 0x15, 0x18, 0x43 })
        {
            Assert.True(HisiSebootYmodem.IsControlByte(control));
            Assert.True(HisiSebootYmodem.TryDecode([control], out var decoded, out var consumed));
            Assert.Equal(1, consumed);
            Assert.True(decoded!.IsControl);
            Assert.Equal(control, (byte)decoded.Control);
        }
    }

    [Fact]
    public void Ymodem_TryDecode_RejectsBrokenComplementOrCrc()
    {
        var packet = HisiSebootYmodem.EncodeData(1, "abc"u8, 128);
        var badComplement = packet.ToArray();
        badComplement[2] ^= 0xFF;
        Assert.False(HisiSebootYmodem.TryDecode(badComplement, out _, out _));
        var badCrc = packet.ToArray();
        badCrc[^1] ^= 0x01;
        Assert.False(HisiSebootYmodem.TryDecode(badCrc, out _, out _));
        Assert.False(HisiSebootYmodem.TryDecode([0x99], out _, out _));
    }

    [Fact]
    public void Ymodem_TryParseHeader_AcceptsHexSizeAndRejectsCorruption()
    {
        var block = new byte[128];
        block[0] = (byte)'x';
        block[1] = 0;
        "0x10"u8.CopyTo(block.AsSpan(2));
        var packet = new byte[133];
        packet[0] = 0x01;
        packet[1] = 0;
        packet[2] = 0xFF;
        block.CopyTo(packet, 3);
        var crc = Crc16Xmodem.Compute(block);
        packet[131] = (byte)(crc >> 8);
        packet[132] = (byte)crc;

        Assert.True(HisiSebootYmodem.TryParseHeader(packet, out var name, out var size));
        Assert.Equal("x", name);
        Assert.Equal(16u, size);
        var badCrc = packet.ToArray();
        badCrc[132] ^= 0x01;
        Assert.False(HisiSebootYmodem.TryParseHeader(badCrc, out _, out _));
        var badName = packet.ToArray();
        badName[3] = 0x0B;
        var badNameCrc = Crc16Xmodem.Compute(badName.AsSpan(3, 128));
        badName[131] = (byte)(badNameCrc >> 8);
        badName[132] = (byte)badNameCrc;
        Assert.False(HisiSebootYmodem.TryParseHeader(badName, out _, out _));
    }

    [Theory]
    [InlineData(HisiSebootBootStage.Rom, "EFBEADDE1200F00F00C2010008010000E064")]
    [InlineData(HisiSebootBootStage.Loader, "EFBEADDE12000FF000C2010008010000D985")]
    public async Task HandshakeAsync_CurrentStartFlag_WritesReferenceVectorAndAcceptsAck(HisiSebootBootStage stage,
        string expectedHex)
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame()] };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { HandshakeAttempts = 1 });

        var result = await session.HandshakeAsync(stage, token);

        Assert.Equal(Convert.FromHexString(expectedHex), Assert.Single(link.Writes));
        Assert.Equal(stage, result.Stage);
        Assert.Equal(115200u, result.BaudRate);
        Assert.Equal((byte)8, result.DataBits);
        Assert.Equal((byte)1, result.StopBits);
        Assert.Equal((byte)0, result.Result);
        Assert.Equal((byte)0, result.ErrorCode);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task HandshakeAsync_LegacyStartFlagAndLetterC_AcceptsWithoutAckFrame()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [CrcRequest] };
        using var session = new HisiSebootSession(link,
            new HisiSebootOptions { StartFlag = HisiSebootStartFlag.Legacy, HandshakeAttempts = 1 });

        var result = await session.HandshakeAsync(HisiSebootBootStage.Rom, token);

        Assert.Equal(Convert.FromHexString("C8D7E6F51200F00F00C20100080100002FD0"), Assert.Single(link.Writes));
        Assert.Equal((byte)0, result.Result);
        Assert.Equal((byte)0, result.ErrorCode);
    }

    [Fact]
    public async Task HandshakeAsync_AckSplitAcrossTransportReads_ReassemblesFrame()
    {
        var token = TestContext.Current.CancellationToken;
        var ack = AckFrame();
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => ack.Select(value => new[] { value }).ToArray()
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { HandshakeAttempts = 1 });

        var result = await session.HandshakeAsync(HisiSebootBootStage.Rom, token);

        Assert.Equal(HisiSebootBootStage.Rom, result.Stage);
        Assert.True(link.ReadCount >= ack.Length);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task HandshakeAsync_FailureAck_ThrowsDeviceFailedAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame(0xA5, 0x07)] };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { HandshakeAttempts = 1 });

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.HandshakeAsync(
            HisiSebootBootStage.Rom, token));

        Assert.Equal("comm.hiseboot.device_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.HandshakeAsync(
            HisiSebootBootStage.Rom, token));
    }

    [Fact]
    public async Task HandshakeAsync_NoReply_TimesOutAfterConfiguredAttempts()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link, new HisiSebootOptions { HandshakeAttempts = 3 });

        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.HandshakeAsync(
            HisiSebootBootStage.Rom, token));

        Assert.Equal("comm.hiseboot.timeout", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(3, link.Writes.Count);
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_Unconfirmed_DoesNoIoAndLeavesSessionUsable()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link);
        using var content = new MemoryStream(new byte[4]);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: false, token));

        Assert.Equal("comm.hiseboot.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
        Assert.False(session.IsFaulted);
        link.OnWrite = _ => [AckFrame()];
        await session.HandshakeAsync(HisiSebootBootStage.Rom, token);
        Assert.Single(link.Writes);
    }

    [Fact]
    public async Task EraseAllAsync_Unconfirmed_DoesNoIoAndLeavesSessionUsable()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.EraseAllAsync(false, token));

        Assert.Equal("comm.hiseboot.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
        Assert.False(session.IsFaulted);
        link.OnWrite = _ => [AckFrame()];
        await session.EraseAllAsync(true, token);
        Assert.Equal(HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, 0, 0, uint.MaxValue),
            Assert.Single(link.Writes));
    }

    [Fact]
    public async Task LockFlashAsync_UnconfirmedThenConfirmed_GatesIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.LockFlashAsync(1, false, token));
        Assert.Equal("comm.hiseboot.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(link.Writes);
        Assert.False(session.IsFaulted);
        link.OnWrite = _ => [AckFrame()];
        await session.LockFlashAsync(1, true, token);
        Assert.Equal(HisiSebootFrames.Lock(HisiSebootStartFlag.Current, 1), Assert.Single(link.Writes));
    }

    [Fact]
    public async Task FlashImageAsync_ValidImage_CompletesYmodemSequence()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new byte[1500];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)i;
        }

        var image = Image((uint)bytes.Length);
        var finalAck = AckFrame();
        var writes = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => writes++ switch
            {
                0 => [CrcRequest],
                1 => [Ack],
                2 => [Ack],
                3 => [Ack],
                4 => [CrcRequest],
                5 => [Ack, finalAck],
                _ => [],
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 1024 });
        using var content = new MemoryStream(bytes);

        await session.FlashImageAsync(image, content, confirmed: true, token);

        Assert.Equal(6, link.Writes.Count);
        Assert.Equal(HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, image.Address, image.Length,
            image.EraseSize, image.Type), link.Writes[0]);
        Assert.Equal(HisiSebootYmodem.EncodeHeader(0, image.FileName, image.Length), link.Writes[1]);
        Assert.Equal(HisiSebootYmodem.EncodeData(1, bytes.AsSpan(0, 1024), 1024), link.Writes[2]);
        Assert.Equal(HisiSebootYmodem.EncodeData(2, bytes.AsSpan(1024, 476), 1024), link.Writes[3]);
        Assert.Equal(Eot, link.Writes[4]);
        Assert.Equal(HisiSebootYmodem.EncodeZeroHeader(), link.Writes[5]);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_RetransmissionRequests_ResendSamePacket()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new byte[2000];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i * 3);
        }

        var finalAck = AckFrame();
        var writes = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => writes++ switch
            {
                0 => [CrcRequest],
                1 => [Ack],
                2 => [CrcRequest],
                3 => [Ack],
                4 => [Nak],
                5 => [Ack],
                6 => [CrcRequest],
                7 => [Ack, finalAck],
                _ => [],
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 1024 });
        using var content = new MemoryStream(bytes);

        await session.FlashImageAsync(Image((uint)bytes.Length), content, confirmed: true, token);

        Assert.Equal(8, link.Writes.Count);
        Assert.Equal(link.Writes[2], link.Writes[3]);
        Assert.Equal((byte)1, link.Writes[2][1]);
        Assert.Equal(link.Writes[4], link.Writes[5]);
        Assert.Equal((byte)2, link.Writes[4][1]);
        Assert.Equal(Eot, link.Writes[6]);
        Assert.Equal(HisiSebootYmodem.EncodeZeroHeader(), link.Writes[7]);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_FinalAckSplitAcrossReads_ReassemblesFrame()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new byte[10];
        var finalAck = AckFrame();
        var writes = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ =>
            {
                var step = writes++;
                return step switch
                {
                    0 => [CrcRequest],
                    1 => [Ack],
                    2 => [Ack],
                    3 => [CrcRequest],
                    4 => finalAck.Select(value => new[] { value }).Prepend(Ack).ToArray(),
                    _ => [],
                };
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 1024 });
        using var content = new MemoryStream(bytes);

        await session.FlashImageAsync(Image((uint)bytes.Length), content, confirmed: true, token);

        Assert.Equal(5, link.Writes.Count);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_DeviceRejectAck_ThrowsAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame(0xA5, 0x11)] };
        using var session = new HisiSebootSession(link);
        using var content = new MemoryStream(new byte[4]);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));

        Assert.Equal("comm.hiseboot.device_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Single(link.Writes);
        Assert.True(session.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));
    }

    [Fact]
    public async Task FlashImageAsync_NoReadyReply_TimesOutWithBoundedPollsAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link, new HisiSebootOptions { ReadyAttempts = 1, Retries = 0 });
        using var content = new MemoryStream(new byte[4]);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));

        Assert.Equal("comm.hiseboot.timeout", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal(new byte[] { 0x03 }, link.Writes[1]);
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_TruncatedContent_ThrowsInvalidDataAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [CrcRequest, Ack]
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 1024 });
        using var content = new MemoryStream(new byte[100]);

        var error = await Assert.ThrowsAsync<EndOfStreamException>(() => session.FlashImageAsync(
            Image(200), content, confirmed: true, token));

        Assert.Equal("comm.hiseboot.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(2, link.Writes.Count);
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_InvalidRequests_DoNoIoAndLeaveSessionUsable()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link, new HisiSebootOptions { MaxTransferBytes = 16 });
        using var content = new MemoryStream(new byte[4]);
        var image = Image(4);
        using var unreadable = new NonReadableStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.FlashImageAsync(
            image with { Length = 0 }, content, true, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.FlashImageAsync(
            image with { Length = 17 }, content, true, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.FlashImageAsync(
            image with { Address = uint.MaxValue - 2, Length = 4 }, content, true, token));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => session.FlashImageAsync(
            image with { FileName = new string('a', 130) }, content, true, token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => session.FlashImageAsync(
            image, (Stream)null!, true, token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.FlashImageAsync(
            image, unreadable, true, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadMemoryAsync(0, 0, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadMemoryAsync(0, 17, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadMemoryAsync(
            uint.MaxValue - 1, 4, token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.CheckHashAsync(0, 4, new byte[31], token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => session.ReadMemoryAsync(0, 4, (Stream)null!, token));

        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_CancellationDuringWrite_FaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ =>
            {
                cancellation.Cancel();
                return [CrcRequest];
            }
        };
        using var session = new HisiSebootSession(link);
        using var content = new MemoryStream(new byte[4]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, cancellation.Token));

        Assert.Single(link.Writes);
        Assert.True(session.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));
    }

    [Fact]
    public async Task EraseAllAsync_Acknowledged_SendsEraseAllCommand()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame()] };
        using var session = new HisiSebootSession(link);

        await session.EraseAllAsync(true, token);

        Assert.Equal(HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, 0, 0, uint.MaxValue),
            Assert.Single(link.Writes));
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task EraseAllAsync_DeviceReject_ThrowsDeviceFailed()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame(0xA5, 0x21)] };
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.EraseAllAsync(true, token));

        Assert.Equal("comm.hiseboot.device_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task ReadMemoryAsync_UploadFlow_WritesReceivedBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[200];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i + 1);
        }

        var packets = new[]
        {
            HisiSebootYmodem.EncodeData(1, payload.AsSpan(0, 128), 128),
            HisiSebootYmodem.EncodeData(2, payload.AsSpan(128, 72), 128),
            HisiSebootYmodem.EncodeEot(),
        };
        var acknowledgements = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = write =>
            {
                if (write.Length == 18 && write[0] == 0xEF)
                {
                    return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "read.bin", 200)];
                }

                if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                {
                    return packets;
                }

                if (write.Length == 1 && write[0] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeZeroHeader()];
                }

                if (write.Length == 1 && write[0] == 0x06)
                {
                    acknowledgements++;
                    return acknowledgements >= 3 ? [AckFrame()] : [];
                }

                return [];
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 128 });
        using var destination = new MemoryStream();

        await session.ReadMemoryAsync(0x00020000, 200, destination, token);

        Assert.Equal(payload, destination.ToArray());
        Assert.Equal(HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 0x00020000, 200), link.Writes[0]);
        Assert.Equal(new byte[] { 0x06, 0x43 }, link.Writes[1]);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task ReadMemoryAsync_CorruptedPacket_SendsNakAndAcceptsResend()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[200];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i + 1);
        }

        var corrupted = HisiSebootYmodem.EncodeData(1, payload.AsSpan(0, 128), 128);
        corrupted[^1] ^= 0x01;
        var packets = new[]
        {
            corrupted,
            HisiSebootYmodem.EncodeData(1, payload.AsSpan(0, 128), 128),
            HisiSebootYmodem.EncodeData(2, payload.AsSpan(128, 72), 128),
            HisiSebootYmodem.EncodeEot(),
        };
        var acknowledgements = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = write =>
            {
                if (write.Length == 18 && write[0] == 0xEF)
                {
                    return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "read.bin", 200)];
                }

                if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                {
                    return packets;
                }

                if (write.Length == 1 && write[0] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeZeroHeader()];
                }

                if (write.Length == 1 && write[0] == 0x06)
                {
                    acknowledgements++;
                    return acknowledgements >= 3 ? [AckFrame()] : [];
                }

                return [];
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 128 });
        using var destination = new MemoryStream();

        await session.ReadMemoryAsync(0x00020000, 200, destination, token);

        Assert.Equal(payload, destination.ToArray());
        Assert.Contains(link.Writes, static write => write.Length == 1 && write[0] == 0x15);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task ReadMemoryAsync_ShortUpload_ThrowsInvalidDataAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[200];
        var packets = new[]
        {
            HisiSebootYmodem.EncodeData(1, payload.AsSpan(0, 128), 128),
            HisiSebootYmodem.EncodeEot(),
        };
        var acknowledgements = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = write =>
            {
                if (write.Length == 18 && write[0] == 0xEF)
                {
                    return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "read.bin", 200)];
                }

                if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                {
                    return packets;
                }

                if (write.Length == 1 && write[0] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeZeroHeader()];
                }

                if (write.Length == 1 && write[0] == 0x06)
                {
                    acknowledgements++;
                    return acknowledgements >= 2 ? [AckFrame()] : [];
                }

                return [];
            }
        };
        using var session = new HisiSebootSession(link, new HisiSebootOptions { PacketSize = 128 });
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadMemoryAsync(
            0x00020000, 200, destination, token));

        Assert.Equal("comm.hiseboot.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task ReadMemoryAsync_ArrayOverload_ReturnsReceivedBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[10];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i + 5);
        }

        var acknowledgements = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = write =>
            {
                if (write.Length == 18 && write[0] == 0xEF)
                {
                    return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "read.bin", 10)];
                }

                if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeData(1, payload, 128), HisiSebootYmodem.EncodeEot()];
                }

                if (write.Length == 1 && write[0] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeZeroHeader()];
                }

                if (write.Length == 1 && write[0] == 0x06)
                {
                    acknowledgements++;
                    return acknowledgements >= 2 ? [AckFrame()] : [];
                }

                return [];
            }
        };
        using var session = new HisiSebootSession(link);

        var bytes = await session.ReadMemoryAsync(0x00020000, 10, token);

        Assert.Equal(payload, bytes);
    }

    [Fact]
    public async Task ExportMemoryAsync_UploadFlow_AtomicallyReplacesFileInTempDirectory()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), "uotan-seboot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "dump.bin");
        try
        {
            await File.WriteAllBytesAsync(path, new byte[] { 0xAA, 0xBB }, token);
            var payload = new byte[10];
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)(i + 1);
            }

            var acknowledgements = 0;
            using var link = new ScriptedCommTransport
            {
                OnWrite = write =>
                {
                    if (write.Length == 18 && write[0] == 0xEF)
                    {
                        return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "dump.bin", 10)];
                    }

                    if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                    {
                        return [HisiSebootYmodem.EncodeData(1, payload, 128), HisiSebootYmodem.EncodeEot()];
                    }

                    if (write.Length == 1 && write[0] == 0x43)
                    {
                        return [HisiSebootYmodem.EncodeZeroHeader()];
                    }

                    if (write.Length == 1 && write[0] == 0x06)
                    {
                        acknowledgements++;
                        return acknowledgements >= 2 ? [AckFrame()] : [];
                    }

                    return [];
                }
            };
            using var session = new HisiSebootSession(link);

            await session.ExportMemoryAsync(0x00020000, 10, path, token);

            Assert.Equal(payload, await File.ReadAllBytesAsync(path, token));
            Assert.Single(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ReadEFuseAsync_TextResponse_StripsLeadingAckFrame()
    {
        var token = TestContext.Current.CancellationToken;
        var text = "Efuse read\nStart bit: 0x1\n0x00000001\r\n";
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [AckFrame(), Encoding.UTF8.GetBytes(text)]
        };
        using var session = new HisiSebootSession(link);

        var result = await session.ReadEFuseAsync(1, 32, token);

        Assert.Equal(text, result);
        Assert.Equal(HisiSebootFrames.ReadEfuse(HisiSebootStartFlag.Current, 1, 32), Assert.Single(link.Writes));
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task ReadEFuseAsync_FailureAck_ThrowsDeviceFailed()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame(0xA5, 0x31)] };
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadEFuseAsync(1, 32, token));

        Assert.Equal("comm.hiseboot.device_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task CheckHashAsync_MatchingResponse_ReturnsReportedHashAndMatch()
    {
        var token = TestContext.Current.CancellationToken;
        var hash = Enumerable.Range(0, 32).Select(i => (byte)(i * 5)).ToArray();
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [HisiSebootFrames.CheckHashResult(HisiSebootStartFlag.Current, hash)]
        };
        using var session = new HisiSebootSession(link);

        var result = await session.CheckHashAsync(0x00020000, 0x00001000, hash, token);

        Assert.Equal(hash, result.Hash);
        Assert.True(result.Matches);
        Assert.Equal(HisiSebootFrames.CheckHashRequest(HisiSebootStartFlag.Current, 0x00020000, 0x00001000),
            Assert.Single(link.Writes));
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task CheckHashAsync_DifferentExpectedDigest_ReturnsMatchFalse()
    {
        var token = TestContext.Current.CancellationToken;
        var hash = new byte[32];
        var other = new byte[32];
        other[0] = 0x01;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [HisiSebootFrames.CheckHashResult(HisiSebootStartFlag.Current, hash)]
        };
        using var session = new HisiSebootSession(link);

        var result = await session.CheckHashAsync(0x00020000, 0x00001000, other, token);

        Assert.Equal(hash, result.Hash);
        Assert.False(result.Matches);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task ResetAsync_Acknowledged_WritesFrameAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [AckFrame()] };
        using var session = new HisiSebootSession(link);

        await session.ResetAsync(token);

        Assert.Equal(HisiSebootFrames.Reset(HisiSebootStartFlag.Current), Assert.Single(link.Writes));
        Assert.True(session.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));
    }

    [Fact]
    public async Task SwitchToDfuAsync_Flag_WritesFrameWithoutReadingAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSebootSession(link);

        await session.SwitchToDfuAsync(1, token);

        Assert.Equal(HisiSebootFrames.SwitchDfu(HisiSebootStartFlag.Current, 1), Assert.Single(link.Writes));
        Assert.Equal(12, link.Writes[0].Length);
        Assert.True(HisiSebootFrameCodec.TryDecode(link.Writes[0], out var switchFrame, out _));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(switchFrame!.Payload.Span));
        Assert.Equal(0, link.ReadCount);
        Assert.True(session.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SwitchToDfuAsync(0, token));
    }

    [Fact]
    public async Task FlashImageAsync_PathOverload_StreamsFileFromTempDirectory()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), "uotan-seboot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "loader.bin");
        try
        {
            var bytes = new byte[10];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i + 9);
            }

            await File.WriteAllBytesAsync(path, bytes, token);
            var finalAck = AckFrame();
            var writes = 0;
            using var link = new ScriptedCommTransport
            {
                OnWrite = _ => writes++ switch
                {
                    0 => [CrcRequest],
                    1 => [Ack],
                    2 => [Ack],
                    3 => [CrcRequest],
                    4 => [Ack, finalAck],
                    _ => [],
                }
            };
            using var session = new HisiSebootSession(link);

            await session.FlashImageAsync(Image((uint)bytes.Length), path, confirmed: true, token);

            Assert.Equal(5, link.Writes.Count);
            Assert.Equal(HisiSebootYmodem.EncodeData(1, bytes, 1024), link.Writes[2]);
            Assert.False(session.IsFaulted);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task FlashImageAsync_ContinuousUnexpectedAckFrames_RejectsWithReplyBudget()
    {
        var token = TestContext.Current.CancellationToken;
        var frames = RepeatedFrames(AckFrame(), 300);
        using var link = new ScriptedCommTransport { OnWrite = _ => frames };
        using var session = new HisiSebootSession(link);
        using var content = new MemoryStream(new byte[4]);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));

        Assert.Equal("comm.hiseboot.reply_budget", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        Assert.Single(link.Writes);
    }

    [Fact]
    public async Task CheckHashAsync_ContinuousUnexpectedFrames_RejectsWithReplyBudget()
    {
        var token = TestContext.Current.CancellationToken;
        var frames = RepeatedFrames(AckFrame(), 300);
        using var link = new ScriptedCommTransport { OnWrite = _ => frames };
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.CheckHashAsync(
            0x00020000, 4, new byte[32], token));

        Assert.Equal("comm.hiseboot.reply_budget", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        Assert.Single(link.Writes);
    }

    [Fact]
    public async Task EraseAllAsync_ContinuousUnexpectedFrames_RejectsWithReplyBudget()
    {
        var token = TestContext.Current.CancellationToken;
        var frames = RepeatedFrames(HisiSebootFrames.Reset(HisiSebootStartFlag.Current), 300);
        using var link = new ScriptedCommTransport { OnWrite = _ => frames };
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.EraseAllAsync(true, token));

        Assert.Equal("comm.hiseboot.reply_budget", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        Assert.Single(link.Writes);
    }

    [Fact]
    public async Task ReadMemoryAsync_NonZeroUploadEndHeader_ThrowsAckInvalidAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[10];
        using var link = new ScriptedCommTransport
        {
            OnWrite = write =>
            {
                if (write.Length == 18 && write[0] == 0xEF)
                {
                    return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "dump.bin", 10)];
                }

                if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeData(1, payload, 128), HisiSebootYmodem.EncodeEot()];
                }

                if (write.Length == 1 && write[0] == 0x43)
                {
                    return [HisiSebootYmodem.EncodeHeader(0, "not-zero", 1)];
                }

                return [];
            }
        };
        using var session = new HisiSebootSession(link);
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadMemoryAsync(
            0x00020000, 10, destination, token));

        Assert.Equal("comm.hiseboot.ack_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public void Constructor_UndefinedStartFlag_ThrowsBeforeAnyIo()
    {
        using var link = new ScriptedCommTransport();

        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { StartFlag = (HisiSebootStartFlag)0x12345678 }));

        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public void Frames_ReversedHashResult_AcceptsReversedTypeByte()
    {
        var hash = Enumerable.Range(0, 32).Select(i => (byte)(i + 3)).ToArray();
        var payload = new byte[36];
        hash.CopyTo(payload, 4);
        var reversed = HisiSebootFrameCodec.Encode(HisiSebootStartFlag.Current,
            HisiSebootFrameType.CheckHashReversed, payload);

        Assert.Equal(0x4A, reversed[6]);
        Assert.Equal(0xB5, reversed[7]);
        Assert.True(HisiSebootFrameCodec.TryDecode(reversed, out var frame, out _));
        Assert.Equal(HisiSebootFrameType.CheckHashReversed, frame!.Type);
        Assert.True(HisiSebootFrames.TryReadHashResult(frame, out var parsed));
        Assert.Equal(hash, parsed);
    }

    [Fact]
    public void Frames_UploadAndSwitchDfu_MatchReferenceWireBytes()
    {
        Assert.Equal("EFBEADDE1200B44B001000000000020045C8",
            Convert.ToHexString(HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 0x00020000u, 0x00001000u)));
        Assert.Equal("EFBEADDE0C001EE100002147",
            Convert.ToHexString(HisiSebootFrames.SwitchDfu(HisiSebootStartFlag.Current)));
        Assert.Equal("EFBEADDE0C001EE101001074",
            Convert.ToHexString(HisiSebootFrames.SwitchDfu(HisiSebootStartFlag.Current, 1)));
    }

    [Fact]
    public async Task CheckHashAsync_ReversedHashResultFrame_ReturnsReportedHashAndMatch()
    {
        var token = TestContext.Current.CancellationToken;
        var hash = Enumerable.Range(0, 32).Select(i => (byte)(i + 7)).ToArray();
        var payload = new byte[36];
        hash.CopyTo(payload, 4);
        var reversed = HisiSebootFrameCodec.Encode(HisiSebootStartFlag.Current,
            HisiSebootFrameType.CheckHashReversed, payload);
        using var link = new ScriptedCommTransport { OnWrite = _ => [reversed] };
        using var session = new HisiSebootSession(link);

        var result = await session.CheckHashAsync(0x00020000, 0x00001000, hash, token);

        Assert.Equal(hash, result.Hash);
        Assert.True(result.Matches);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_ContinuousAckOnEot_RejectsBoundedly()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new byte[4];
        var writes = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => writes++ switch
            {
                0 => [CrcRequest],
                1 => [Ack],
                2 => [Ack],
                3 => RepeatedFrames(Ack, 10),
                _ => [],
            }
        };
        using var session = new HisiSebootSession(link);
        using var content = new MemoryStream(bytes);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.FlashImageAsync(
            Image(4), content, confirmed: true, token));

        Assert.Equal("comm.hiseboot.ack_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        Assert.Equal(4, link.Writes.Count);
    }

    [Fact]
    public async Task ReadEFuseAsync_OversizedTextResponse_ThrowsImageInvalidAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        var text = Encoding.UTF8.GetBytes(new string('A', 70000));
        using var link = new ScriptedCommTransport { OnWrite = _ => [text] };
        using var session = new HisiSebootSession(link);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadEFuseAsync(1, 32, token));

        Assert.Equal("comm.hiseboot.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task ExportMemoryAsync_ShortUpload_KeepsOriginalFileAndRemovesTemporaryFiles()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), "uotan-seboot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "dump.bin");
        try
        {
            var original = new byte[] { 0xAA, 0xBB, 0xCC };
            await File.WriteAllBytesAsync(path, original, token);
            var partial = new byte[128];
            var acknowledgements = 0;
            using var link = new ScriptedCommTransport
            {
                OnWrite = write =>
                {
                    if (write.Length == 18 && write[0] == 0xEF)
                    {
                        return [AckFrame(), HisiSebootYmodem.EncodeHeader(0, "dump.bin", 132)];
                    }

                    if (write.Length == 2 && write[0] == 0x06 && write[1] == 0x43)
                    {
                        return [HisiSebootYmodem.EncodeData(1, partial, 128), HisiSebootYmodem.EncodeEot()];
                    }

                    if (write.Length == 1 && write[0] == 0x43)
                    {
                        return [HisiSebootYmodem.EncodeZeroHeader()];
                    }

                    if (write.Length == 1 && write[0] == 0x06)
                    {
                        acknowledgements++;
                        return acknowledgements >= 2 ? [AckFrame()] : [];
                    }

                    return [];
                }
            };
            using var session = new HisiSebootSession(link);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.ExportMemoryAsync(
                0x00020000, 132, path, token));

            Assert.Equal("comm.hiseboot.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
            Assert.Equal(original, await File.ReadAllBytesAsync(path, token));
            Assert.Single(Directory.GetFiles(directory));
            Assert.True(session.IsFaulted);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Dispose_DoesNotCloseTransportAndRejectsFurtherCommands()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        var session = new HisiSebootSession(link);

        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.HandshakeAsync(HisiSebootBootStage.Rom, token));
        Assert.Equal(0, link.DisposeCount);
        Assert.True(link.IsConnected);
    }

    [Fact]
    public void Constructor_InvalidOptions_Throws()
    {
        using var link = new ScriptedCommTransport();
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { TimeoutMs = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { TimeoutMs = 600001 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { PacketSize = 256 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { Retries = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { HandshakeAttempts = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { ReadyAttempts = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiSebootSession(link,
            new HisiSebootOptions { MaxTransferBytes = 0 }));
        Assert.Throws<ArgumentNullException>(() => new HisiSebootSession(null!));
    }

    [Fact]
    public void Factory_DeclaresSEBOOTKindAndPolicy()
    {
        var factory = new HisiSebootDeviceSessionFactory();

        Assert.Equal(DeviceSessionKind.HisiSeboot, factory.Kind);
        Assert.Equal("hisi-seboot", factory.BringUpPolicy.ProtocolToken);
        Assert.Equal(DeviceSessionKind.HisiSeboot, factory.BringUpPolicy.SessionKind);
        Assert.True(factory.BringUpPolicy.SupportsSerialTransport);
        Assert.Equal(Handshake.None, factory.BringUpPolicy.FlowControl);
        Assert.False(factory.BringUpPolicy.DtrEnable);
        factory.BringUpPolicy.ValidateArrival(null, 115200);
        Assert.Throws<NotSupportedException>(() => factory.BringUpPolicy.ValidateArrival(null, 9600));
    }

    private static byte[][] RepeatedFrames(byte[] frame, int count)
    {
        var frames = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            frames[i] = frame;
        }

        return frames;
    }

    private static void AssertFrame(byte[] bytes, HisiSebootFrameType type, int length)
    {
        Assert.Equal(length, bytes.Length);
        Assert.True(HisiSebootFrameCodec.TryDecode(bytes, out var frame, out var consumed));
        Assert.Equal(length, consumed);
        Assert.Equal(type, frame!.Type);
        Assert.Equal(unchecked((byte)~(byte)type), bytes[7]);
        Assert.Equal(length, frame.Length);
    }

    private sealed class NonReadableStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}