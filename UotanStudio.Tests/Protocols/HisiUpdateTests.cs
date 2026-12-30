using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Diagnostics;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HisiUpdateTests
{
    private static readonly byte[] HandshakeCommand = Convert.FromHexString("26000025A700060000000000000000000001008B997E");
    private static readonly byte[] HandshakeReply = Convert.FromHexString("7E26000025A7");
    private static readonly byte[] SuccessResponse = Convert.FromHexString("7E026AD37E");

    [Fact]
    public void Escape_ConsecutiveDelimiterAndEscapeBytes_ExpandsAndRoundTrips()
    {
        var raw = Convert.FromHexString("007E7E7D7D7E7D7E7E7DFF");

        var escaped = HisiUpdateFrameCodec.Escape(raw);

        Assert.Equal("007D5E7D5E7D5D7D5D7D5E7D5D7D5E7D5E7D5DFF", Convert.ToHexString(escaped));
        Assert.Equal(raw, HisiUpdateFrameCodec.Unescape(escaped));
    }

    [Theory]
    [InlineData("7D")]
    [InlineData("7D7D")]
    [InlineData("7D7E")]
    [InlineData("7E")]
    [InlineData("007D")]
    public void Unescape_InvalidEscapeSequence_ThrowsTaggedInvalidData(string hex)
    {
        var error = Assert.Throws<InvalidDataException>(() => HisiUpdateFrameCodec.Unescape(Convert.FromHexString(hex)));

        Assert.Equal("comm.hisiupdate.escape_invalid", ErrorCodeTag.Resolve(error)?.ToString());
    }

    [Fact]
    public void EncodeFrame_PayloadWithEscapedBytes_UsesCrcBeforeEscapingAndRoundTrips()
    {
        var payload = Convert.FromHexString("7E7D7E");

        var frame = HisiUpdateFrameCodec.EncodeFrame(payload);

        Assert.Equal("7E7D5E7D5D7D5E4A8C7E", Convert.ToHexString(frame));
        Assert.Equal(payload, HisiUpdateFrameCodec.DecodeFrame(frame));
    }

    [Fact]
    public void DecodeFrame_CorruptedChecksumOrDelimiter_ThrowsTaggedInvalidData()
    {
        var frame = Convert.FromHexString("7E7D5E7D5D7D5E4A8C7E");
        var invalidFrames = new[]
        {
            Convert.FromHexString("7E7D5E7D5D7D5E4A8D7E"),
            frame[1..],
            frame[..^1],
            Convert.FromHexString("7E007E00007E"),
        };

        foreach (var invalid in invalidFrames)
        {
            var error = Assert.Throws<InvalidDataException>(() => HisiUpdateFrameCodec.DecodeFrame(invalid));
            Assert.Equal("comm.hisiupdate.frame_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        }
    }

    [Fact]
    public void CreateHandshakeCommand_ReferenceFrame_HasNoLeadingDelimiter()
    {
        Assert.Equal("26000025A70006000000000000000000000100", Convert.ToHexString(HisiUpdateCommands.HandshakePayload));
        Assert.Equal("7E26000025A7", Convert.ToHexString(HisiUpdateCommands.HandshakeReplyPrefix));
        Assert.Equal("26000025A700060000000000000000000001008B997E", Convert.ToHexString(HisiUpdateCommands.CreateHandshakeCommand()));
    }

    [Fact]
    public void CreateControlCommands_ReferenceVectors_MatchExactFrames()
    {
        Assert.Equal("7E0B01020304050607088DF67E",
            Convert.ToHexString(HisiUpdateCommands.CreateUnlockCommand(Convert.FromHexString("0102030405060708"))));
        Assert.Equal("7E0B7D5E7D5D7D5E7D5D00FF1122D3427E",
            Convert.ToHexString(HisiUpdateCommands.CreateUnlockCommand(Convert.FromHexString("7E7D7E7D00FF1122"))));
        Assert.Equal("7E0A225F7E", Convert.ToHexString(HisiUpdateCommands.CreateRebootCommand()));
        Assert.Equal("7E32E9E27E", Convert.ToHexString(HisiUpdateCommands.CreateForceRebootCommand()));
    }

    [Fact]
    public void CreateUnlockCommand_WrongLength_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => HisiUpdateCommands.CreateUnlockCommand(new byte[7]));
        Assert.Throws<ArgumentException>(() => HisiUpdateCommands.CreateUnlockCommand(new byte[9]));
    }

    [Fact]
    public void CreatePartitionHeaderAndTailCommands_ReferenceHeader_ZeroesOffsets92And93AndAppendsZero()
    {
        const string expectedHeader =
            "7E41000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F404142434445464748494A4B4C4D4E4F505152535455565758595A5B000000BA157E";
        const string expectedTail =
            "7E43000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F404142434445464748494A4B4C4D4E4F505152535455565758595A5B0000004F6C7E";
        var raw = new byte[94];
        for (var index = 0; index < raw.Length; index++)
        {
            raw[index] = (byte)index;
        }

        raw[92] = 0xAA;
        raw[93] = 0xBB;

        Assert.Equal(expectedHeader, Convert.ToHexString(HisiUpdateCommands.CreatePartitionHeaderCommand(raw)));
        Assert.Equal(expectedTail, Convert.ToHexString(HisiUpdateCommands.CreatePartitionTailCommand(raw)));
        var normalized = HisiUpdatePartitionHeader.Normalize(raw);
        Assert.Equal(95, normalized.Length);
        Assert.Equal(raw[..92], normalized[..92]);
        Assert.Equal((byte)0, normalized[92]);
        Assert.Equal((byte)0, normalized[93]);
        Assert.Equal((byte)0, normalized[94]);
    }

    [Fact]
    public void Normalize_HeaderOf93Bytes_DoesNotClearOffset92()
    {
        var raw = new byte[93];
        raw[0] = 0x11;
        raw[92] = 0x7D;

        var normalized = HisiUpdatePartitionHeader.Normalize(raw);

        Assert.Equal(94, normalized.Length);
        Assert.Equal((byte)0x11, normalized[0]);
        Assert.Equal((byte)0x7D, normalized[92]);
        Assert.Equal((byte)0, normalized[93]);
    }

    [Fact]
    public void CreatePartitionDataCommand_SequencePlusAddressAndRawLength_AreBigEndian()
    {
        var header = new byte[32];
        header[20] = 0x01;
        header[21] = 0x02;
        header[22] = 0x03;
        header[23] = 0x04;
        var compressed = Convert.FromHexString("78017E7D03");

        Assert.Equal(0x04030201u, HisiUpdatePartitionHeader.ReadFileSequence(header));
        var frame = HisiUpdateCommands.CreatePartitionDataCommand(header, 0x20000, 3, compressed);
        Assert.Equal("7E0F040502010000000378017D5E7D5D03ED9A7E", Convert.ToHexString(frame));
        var payload = HisiUpdateFrameCodec.DecodeFrame(frame);
        Assert.Equal(HisiUpdateConstants.PartitionDataOpcode, payload[0]);
        Assert.Equal(0x04050201u, BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(1, 4)));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5, 4)));
        Assert.Equal(compressed, payload[9..]);

        var wrapHeader = new byte[24];
        wrapHeader.AsSpan(20, 4).Fill(0xFF);
        var wrapPayload = HisiUpdateFrameCodec.DecodeFrame(
            HisiUpdateCommands.CreatePartitionDataCommand(wrapHeader, 2, 1, new byte[] { 0x00 }));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(wrapPayload.AsSpan(1, 4)));
        Assert.Equal(0u, HisiUpdatePartitionHeader.ReadFileSequence(new byte[23]));
    }

    [Fact]
    public void CreatePartitionDataCommand_InvalidArguments_Throw()
    {
        var header = new byte[32];

        Assert.Throws<ArgumentOutOfRangeException>(() => HisiUpdateCommands.CreatePartitionDataCommand(header, 0, 0, new byte[] { 0x00 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HisiUpdateCommands.CreatePartitionDataCommand(header, 0, HisiUpdateConstants.PartitionBlockSize + 1, new byte[] { 0x00 }));
        Assert.Throws<ArgumentException>(() => HisiUpdateCommands.CreatePartitionDataCommand(header, 0, 1, Array.Empty<byte>()));
    }

    [Fact]
    public async Task UnconfirmedWriteEntries_OnCreatedSession_RejectWithoutIoAndKeepState()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiUpdateSession(link, FastOptions());
        using var image = new MemoryStream("abc"u8.ToArray());
        var header = new byte[94];

        var handshake = await Assert.ThrowsAsync<InvalidOperationException>(() => session.HandshakeAsync(false, token));
        var unlock = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendUnlockCodeAsync(new byte[8], false, token));
        var partition = await Assert.ThrowsAsync<InvalidOperationException>(() => session.WritePartitionAsync(header, image, 3, false, cancellationToken: token));
        var reboot = await Assert.ThrowsAsync<InvalidOperationException>(() => session.RebootAsync(false, token));
        var force = await Assert.ThrowsAsync<InvalidOperationException>(() => session.ForceRebootAsync(false, token));

        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(handshake)?.ToString());
        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(unlock)?.ToString());
        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(partition)?.ToString());
        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(reboot)?.ToString());
        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(force)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Created, session.State);
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
        Assert.Equal(0, image.Position);
    }

    [Fact]
    public async Task UnconfirmedUnlockOnReadySession_ZeroIoAndKeepsReadyState()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendUnlockCodeAsync(new byte[8], false, token));

        Assert.Equal("comm.hisiupdate.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_FragmentedReplyAcrossReads_SucceedsOnFirstAttempt()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [[0x7E, 0x26, 0x00], [0x00, 0x25, 0xA7]],
        };
        using var session = new HisiUpdateSession(link, FastOptions());

        await session.HandshakeAsync(true, token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Collection(link.Writes, write => Assert.Equal(HandshakeCommand, write));
        Assert.Equal(2, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_FirstTwoAttemptsUnanswered_SucceedsOnThirdAttempt()
    {
        var token = TestContext.Current.CancellationToken;
        var writes = 0;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ =>
            {
                writes++;
                return writes == 3 ? new[] { HandshakeReply } : Array.Empty<byte[]>();
            },
        };
        using var session = new HisiUpdateSession(link, FastOptions());

        await session.HandshakeAsync(true, token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(3, writes);
        Assert.Equal(3, link.Writes.Count);
        Assert.All(link.Writes, write => Assert.Equal(HandshakeCommand, write));
        Assert.Equal(3, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_Unanswered_ThrowsTimeoutAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => Array.Empty<byte[]>() };
        using var session = new HisiUpdateSession(link, FastOptions());

        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.HandshakeAsync(true, token));

        Assert.Equal("comm.hisiupdate.timeout", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(3, link.Writes.Count);
        Assert.Equal(3, link.ReadCount);
        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(() => session.HandshakeAsync(true, token));
        Assert.Equal("comm.hisiupdate.session_invalid", ErrorCodeTag.Resolve(invalid)?.ToString());
        Assert.Equal(3, link.Writes.Count);
        Assert.Equal(3, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_UnexpectedReply_ThrowsHandshakeFailedAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0x7E, 0x03, 0x00, 0x7E]] };
        using var session = new HisiUpdateSession(link, FastOptions());

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.HandshakeAsync(true, token));

        Assert.Equal("comm.hisiupdate.handshake_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(3, link.Writes.Count);
        Assert.Equal(6, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_ReplyFillsLimitWithoutPrefix_ThrowsResponseTooLong()
    {
        var token = TestContext.Current.CancellationToken;
        var options = FastOptions();
        options.HandshakeAttempts = 1;
        options.MaximumResponseBytes = 8;
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0x7E, 0x26, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]] };
        using var session = new HisiUpdateSession(link, options);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.HandshakeAsync(true, token));

        Assert.Equal("comm.hisiupdate.response_too_long", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Single(link.Writes);
        Assert.Equal(1, link.ReadCount);
    }

    [Fact]
    public async Task HandshakeAsync_WhenAlreadyReady_ThrowsStateInvalidWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.HandshakeAsync(true, token));

        Assert.Equal("comm.hisiupdate.state_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_Confirmed_SendsExactFrameAndAcceptsSuccess()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);

        await session.SendUnlockCodeAsync(Convert.FromHexString("0102030405060708"), true, token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal("7E0B01020304050607088DF67E", Convert.ToHexString(link.Writes[1]));
        Assert.Equal(2, link.ReadCount);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_FragmentedSuccessResponse_Succeeds()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : new[] { new byte[] { 0x7E, 0x02 }, new byte[] { 0x6A, 0xD3, 0x7E } },
        };
        using var session = await CreateReadySessionAsync(link, null, token);

        await session.SendUnlockCodeAsync(new byte[8], true, token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal(3, link.ReadCount);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_DeviceError_ThrowsAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : new[] { Convert.FromHexString("7E0301027E") },
        };
        using var session = await CreateReadySessionAsync(link, null, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));

        Assert.Equal("comm.hisiupdate.device_error", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(2, link.Writes.Count);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;
        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));
        Assert.Equal("comm.hisiupdate.session_invalid", ErrorCodeTag.Resolve(invalid)?.ToString());
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
    }

    [Theory]
    [InlineData("7E7E")]
    [InlineData("7E0200007E")]
    [InlineData("7E046AD37E")]
    [InlineData("7E7D5E7E")]
    public async Task SendUnlockCodeAsync_InvalidResponses_ThrowResponseInvalid(string responseHex)
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : new[] { Convert.FromHexString(responseHex) },
        };
        using var session = await CreateReadySessionAsync(link, null, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));

        Assert.Equal("comm.hisiupdate.response_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_NoResponse_ThrowsTimeoutAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : Array.Empty<byte[]>(),
        };
        using var session = await CreateReadySessionAsync(link, null, token);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));

        Assert.Equal("comm.hisiupdate.timeout", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal(2, link.ReadCount);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_OversizedResponse_ThrowsResponseTooLong()
    {
        var token = TestContext.Current.CancellationToken;
        var options = FastOptions();
        options.MaximumResponseBytes = 8;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : new[] { Convert.FromHexString("7E026AD300000000") },
        };
        using var session = await CreateReadySessionAsync(link, options, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));

        Assert.Equal("comm.hisiupdate.response_too_long", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(2, link.Writes.Count);
    }

    [Fact]
    public async Task SendUnlockCodeAsync_WrongCodeLength_RejectsWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;

        await Assert.ThrowsAsync<ArgumentException>(() => session.SendUnlockCodeAsync(new byte[7], true, token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendUnlockCodeAsync(new byte[9], true, token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendUnlockCodeAsync(ReadOnlyMemory<byte>.Empty, true, token));

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
    }

    [Fact]
    public async Task WritePartitionAsync_SmallImage_SendsExactHeaderDataTailFrames()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var header = ReferenceHeader();
        using var image = new MemoryStream("abc"u8.ToArray());

        await session.WritePartitionAsync(header, image, 3, true, cancellationToken: token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(4, link.Writes.Count);
        Assert.Equal(
            "7E41000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F404142434445464748494A4B4C4D4E4F505152535455565758595A5B000000BA157E",
            Convert.ToHexString(link.Writes[1]));
        var data = DecodePartitionData(link.Writes[2]);
        Assert.Equal(0x17161514u, data.Combined);
        Assert.Equal(3, data.RawLength);
        Assert.Equal("abc"u8.ToArray(), DecompressBlock(data.Compressed, data.RawLength));
        Assert.Equal(
            "7E43000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F404142434445464748494A4B4C4D4E4F505152535455565758595A5B0000004F6C7E",
            Convert.ToHexString(link.Writes[3]));
        Assert.True(image.CanRead);
        Assert.Equal(3, image.Position);
    }

    [Fact]
    public async Task WritePartitionAsync_BlockBoundaryAndFinalPartialBlock_CompressesEachBlock()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var header = new byte[32];
        var payload = new byte[HisiUpdateConstants.PartitionBlockSize + 5];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 31) + (index >> 8));
        }

        using var image = new MemoryStream(payload);
        await session.WritePartitionAsync(header, image, payload.Length, true, cancellationToken: token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(5, link.Writes.Count);
        var first = DecodePartitionData(link.Writes[2]);
        Assert.Equal(0u, first.Combined);
        Assert.Equal(HisiUpdateConstants.PartitionBlockSize, first.RawLength);
        Assert.Equal(payload[..HisiUpdateConstants.PartitionBlockSize], DecompressBlock(first.Compressed, first.RawLength));
        var second = DecodePartitionData(link.Writes[3]);
        Assert.Equal((uint)HisiUpdateConstants.PartitionBlockSize, second.Combined);
        Assert.Equal(5, second.RawLength);
        Assert.Equal(payload[^5..], DecompressBlock(second.Compressed, second.RawLength));
        Assert.Equal(HisiUpdateCommands.CreatePartitionTailCommand(header), link.Writes[4]);
        Assert.Equal(payload.Length, image.Position);
    }

    [Fact]
    public async Task WritePartitionAsync_ExactBlockMultiple_SendsSingleFullBlock()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var header = new byte[32];
        var payload = new byte[HisiUpdateConstants.PartitionBlockSize];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index * 17);
        }

        using var image = new MemoryStream(payload);
        await session.WritePartitionAsync(header, image, payload.Length, true, cancellationToken: token);

        Assert.Equal(4, link.Writes.Count);
        var data = DecodePartitionData(link.Writes[2]);
        Assert.Equal(0u, data.Combined);
        Assert.Equal(HisiUpdateConstants.PartitionBlockSize, data.RawLength);
        Assert.Equal(payload, DecompressBlock(data.Compressed, data.RawLength));
        Assert.Equal(HisiUpdateCommands.CreatePartitionTailCommand(header), link.Writes[3]);
    }

    [Fact]
    public async Task WritePartitionAsync_TruncatedStream_ThrowsAndInvalidatesWithoutTail()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var header = new byte[32];
        using var image = new MemoryStream(new byte[HisiUpdateConstants.PartitionBlockSize]);
        var declaredLength = (long)HisiUpdateConstants.PartitionBlockSize + 1;

        var error = await Assert.ThrowsAsync<EndOfStreamException>(() =>
            session.WritePartitionAsync(header, image, declaredLength, true, cancellationToken: token));

        Assert.Equal("comm.hisiupdate.stream_truncated", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(3, link.Writes.Count);
        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.WritePartitionAsync(header, image, 1, true, cancellationToken: token));
        Assert.Equal("comm.hisiupdate.session_invalid", ErrorCodeTag.Resolve(invalid)?.ToString());
        Assert.Equal(3, link.Writes.Count);
    }

    [Fact]
    public async Task WritePartitionAsync_PreCancelledToken_RejectsWithoutIoAndKeepsReadyState()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;
        var header = new byte[32];
        using var image = new MemoryStream("abc"u8.ToArray());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.WritePartitionAsync(header, image, 3, true, cancellationToken: cancellation.Token));

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
        Assert.Equal(0, image.Position);
    }

    [Fact]
    public async Task WritePartitionAsync_CancellationAfterHeader_StopsBeforeDataAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame =>
            {
                if (frame[0] == HisiUpdateConstants.HandshakeOpcode)
                {
                    return new[] { HandshakeReply };
                }

                if (frame.Length > 1 && frame[1] == HisiUpdateConstants.PartitionHeaderOpcode)
                {
                    cancellation.Cancel();
                }

                return new[] { SuccessResponse };
            },
        };
        using var session = new HisiUpdateSession(link, FastOptions());
        await session.HandshakeAsync(true, token);
        var header = new byte[32];
        using var image = new MemoryStream("abc"u8.ToArray());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.WritePartitionAsync(header, image, 3, true, cancellationToken: cancellation.Token));

        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal(1, link.ReadCount);
    }

    [Fact]
    public async Task WritePartitionAsync_InvalidArguments_RejectWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;
        var header = new byte[32];
        using var image = new MemoryStream("abc"u8.ToArray());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            session.WritePartitionAsync(ReadOnlyMemory<byte>.Empty, image, 3, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.WritePartitionAsync(header, image, 0, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.WritePartitionAsync(header, image, (long)uint.MaxValue + 1, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            session.WritePartitionAsync(header, null!, 3, true, cancellationToken: token));

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
        Assert.Equal(0, image.Position);
    }

    [Fact]
    public async Task RebootAsync_Confirmed_SendsExactFramesAndAcceptsSuccess()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        using var session = await CreateReadySessionAsync(link, null, token);

        await session.RebootAsync(true, token);
        await session.ForceRebootAsync(true, token);

        Assert.Equal(HisiUpdateSessionState.Ready, session.State);
        Assert.Equal(3, link.Writes.Count);
        Assert.Equal("7E0A225F7E", Convert.ToHexString(link.Writes[1]));
        Assert.Equal("7E32E9E27E", Convert.ToHexString(link.Writes[2]));
        Assert.Equal(3, link.ReadCount);
    }

    [Fact]
    public async Task RebootAsync_NoResponse_ThrowsTimeoutAndInvalidates()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : Array.Empty<byte[]>(),
        };
        using var session = await CreateReadySessionAsync(link, null, token);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => session.RebootAsync(true, token));

        Assert.Equal("comm.hisiupdate.timeout", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        Assert.Equal(2, link.Writes.Count);
        Assert.Equal(2, link.ReadCount);
    }

    [Fact]
    public async Task ConfirmedEntry_OnCreatedSession_ThrowsNotReadyWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiUpdateSession(link, FastOptions());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));

        Assert.Equal("comm.hisiupdate.not_ready", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(HisiUpdateSessionState.Created, session.State);
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public async Task InvalidatedSession_AllConfirmedEntries_RejectWithoutIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == HisiUpdateConstants.HandshakeOpcode
                ? new[] { HandshakeReply }
                : new[] { Convert.FromHexString("7E0301027E") },
        };
        using var session = await CreateReadySessionAsync(link, null, token);
        await Assert.ThrowsAsync<InvalidDataException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));
        Assert.Equal(HisiUpdateSessionState.Invalidated, session.State);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;
        var header = new byte[32];
        using var image = new MemoryStream("abc"u8.ToArray());
        var failures = new Task[]
        {
            session.HandshakeAsync(true, token),
            session.SendUnlockCodeAsync(new byte[8], true, token),
            session.WritePartitionAsync(header, image, 3, true, cancellationToken: token),
            session.RebootAsync(true, token),
            session.ForceRebootAsync(true, token),
        };

        foreach (var failure in failures)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failure);
            Assert.Equal("comm.hisiupdate.session_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        }

        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
        Assert.Equal(0, image.Position);
    }

    [Fact]
    public void Constructor_InvalidOptionsOrNullTransport_ThrowsBeforeIo()
    {
        using var link = new ScriptedCommTransport();

        Assert.Throws<ArgumentNullException>(() => new HisiUpdateSession(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiUpdateSession(link, new HisiUpdateSessionOptions { HandshakeAttempts = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiUpdateSession(link, new HisiUpdateSessionOptions { MaximumResponseBytes = 4 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiUpdateSession(link, new HisiUpdateSessionOptions { CompressionLevel = 10 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiUpdateSession(link, new HisiUpdateSessionOptions { MinimumDataTimeoutMilliseconds = 9000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HisiUpdateSession(link, new HisiUpdateSessionOptions { MinimumTailTimeoutMilliseconds = 200000 }));

        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public async Task Dispose_Repeated_KeepsTransportAndRejectsOperations()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = Respond };
        var session = await CreateReadySessionAsync(link, null, token);
        var writes = link.Writes.Count;
        var reads = link.ReadCount;
        var header = new byte[32];
        using var image = new MemoryStream("abc"u8.ToArray());

        session.Dispose();
        session.Dispose();

        Assert.Equal(HisiUpdateSessionState.Disposed, session.State);
        Assert.True(link.IsConnected);
        Assert.Equal(0, link.DisposeCount);
        Assert.Equal(0, link.ResetCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.HandshakeAsync(true, token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.SendUnlockCodeAsync(new byte[8], true, token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.WritePartitionAsync(header, image, 3, true, cancellationToken: token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.RebootAsync(true, token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.ForceRebootAsync(true, token));
        Assert.Equal(writes, link.Writes.Count);
        Assert.Equal(reads, link.ReadCount);
    }

    private static IEnumerable<byte[]> Respond(byte[] frame) =>
        frame[0] == HisiUpdateConstants.HandshakeOpcode ? new[] { HandshakeReply } : new[] { SuccessResponse };

    private static HisiUpdateSessionOptions FastOptions() => new()
    {
        HandshakeSettleDelayMilliseconds = 0,
        HandshakeRetryDelayMilliseconds = 0,
        HandshakeResponseTimeoutMilliseconds = 100,
        CommandSettleDelayMilliseconds = 0,
        WriteTimeoutMilliseconds = 100,
    };

    private static async Task<HisiUpdateSession> CreateReadySessionAsync(ScriptedCommTransport link,
        HisiUpdateSessionOptions? options, CancellationToken cancellationToken)
    {
        var session = new HisiUpdateSession(link, options ?? FastOptions());
        await session.HandshakeAsync(true, cancellationToken);
        return session;
    }

    private static byte[] ReferenceHeader()
    {
        var header = new byte[94];
        for (var index = 0; index < header.Length; index++)
        {
            header[index] = (byte)index;
        }

        header[92] = 0xAA;
        header[93] = 0xBB;
        return header;
    }

    private static (uint Combined, int RawLength, byte[] Compressed) DecodePartitionData(byte[] frame)
    {
        var payload = HisiUpdateFrameCodec.DecodeFrame(frame);
        Assert.Equal(HisiUpdateConstants.PartitionDataOpcode, payload[0]);
        Assert.True(payload.Length > 9);
        var combined = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(1, 4));
        var rawLength = (int)BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5, 4));
        return (combined, rawLength, payload[9..]);
    }

    private static byte[] DecompressBlock(byte[] compressed, int rawLength) =>
        CompressionService.Decompress(compressed, CompressionFormat.Zlib, rawLength);
}