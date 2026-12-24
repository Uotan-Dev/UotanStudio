using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Amlogic;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AmlogicProtocolTests
{
    [Theory]
    [InlineData(0, 7, 0, 16, AmlogicBootStage.BootRom)]
    [InlineData(2, 4, 0, 0, AmlogicBootStage.Spl)]
    [InlineData(2, 4, 0, 16, AmlogicBootStage.V2Burning)]
    [InlineData(2, 0, 1, 0, AmlogicBootStage.V2Burning)]
    [InlineData(1, 0, 0, 0, AmlogicBootStage.Unknown)]
    public void Identify_ClassifiesTheMeasuredStageTuples(int major, int minor, int stageMajor, int stageMinor,
        AmlogicBootStage expected)
    {
        var identify = new AmlogicIdentify(major, minor, stageMajor, stageMinor, false);

        Assert.Equal(expected, identify.Stage);
        Assert.Equal($"{major}-{minor}-{stageMajor}-{stageMinor}", identify.VersionText);
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0x07, 0x00, 0x10, 0x01, 0x00, 0x00, 0x00 }, true)]
    [InlineData(new byte[] { 0x00, 0x07, 0x00, 0x10, 0x01, 0x01, 0x00, 0x00 }, true)]
    [InlineData(new byte[] { 0x00, 0x07, 0x00, 0x10, 0x00, 0x01, 0x02, 0x03 }, false)]
    [InlineData(new byte[] { 0x00, 0x07, 0x00, 0x10 }, false)]
    public void Identify_ReadsThePasswordFlagFromByteFour(byte[] answer, bool requiresPassword)
    {
        var identify = AmlogicFrames.ParseIdentify(answer);

        Assert.Equal(requiresPassword, identify.RequiresPassword);
    }

    [Fact]
    public void Identify_ParsesTheVersionTupleAndStage()
    {
        var answer = new byte[] { 0x02, 0x04, 0x00, 0x10, 0x00, 0x01, 0x02, 0x03 };

        var identify = AmlogicFrames.ParseIdentify(answer);

        Assert.Equal(2, identify.Major);
        Assert.Equal(4, identify.Minor);
        Assert.Equal(16, identify.StageMinor);
        Assert.Equal(AmlogicBootStage.V2Burning, identify.Stage);
    }

    [Fact]
    public void Identify_RejectsAnAnswerShorterThanTheTuple()
    {
        Assert.Throws<AmlogicProtocolException>(() => AmlogicFrames.ParseIdentify(new byte[3]));
    }

    [Theory]
    [InlineData(new byte[] { 0x01, 0x00 }, 0xFFFE)]
    [InlineData(new byte[] { 0xFF, 0xFF }, 0x0000)]
    [InlineData(new byte[] { 0x00 }, 0xFFFF)]
    [InlineData(new byte[] { 0x34, 0x12, 0x01 }, 0xEDCA)]
    public void PieceSum_IsTheOnesComplementOfLittleEndianWords(byte[] data, int expected)
    {
        Assert.Equal((ushort)expected, AmlogicChecksums.PieceSum(data));
    }

    [Fact]
    public void MediaSum_SumsLittleEndianWordsAndTrailingBytes()
    {
        Assert.Equal(3u, AmlogicChecksums.MediaSum(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0 }));
        Assert.Equal(3u, AmlogicChecksums.MediaSum(new byte[] { 1, 0, 0, 0, 2 }));
        Assert.Equal(0x00020001u, AmlogicChecksums.MediaSum(new byte[] { 1, 0, 0, 0, 0, 0, 2 }));
    }

    [Fact]
    public void WriteLargeMemHeader_PlacesAddressSizeChecksumAndSequence()
    {
        var header = new byte[16];

        AmlogicFrames.WriteLargeMemHeader(header, 0xD9000000, 0x10000, 0x1234, 7);

        Assert.Equal(0xD9000000u, BinaryPrimitives.ReadUInt32LittleEndian(header));
        Assert.Equal(0x10000u, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)));
        Assert.Equal(0x1234u, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)));
        Assert.Equal(7u, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12)));
    }

    [Fact]
    public void WriteMediaPacket_PutsSequenceAtEightAndChecksumAtTwelve()
    {
        var packet = new byte[32];

        AmlogicFrames.WriteMediaPacket(packet, retry: 2, length: 0x1000, sequence: 0x20, checksum: 0xDEADBEEF);

        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(packet));
        Assert.Equal(0x1000u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4)));
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8)));
        Assert.Equal(0xDEADBEEFu, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(12)));
        Assert.Equal(0x00EF, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(16)));
        Assert.Equal(0x0200, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(18)));
    }

    [Fact]
    public void BuildRunInAddress_SetsTheKeepPowerOnFlag()
    {
        var payload = AmlogicFrames.BuildRunInAddress(0xD9000000);

        Assert.Equal(4, payload.Length);
        Assert.Equal(0xD9000010u, BinaryPrimitives.ReadUInt32LittleEndian(payload));
    }

    [Fact]
    public void SplitAddress_SplitsIntoValueAndIndexHalves()
    {
        AmlogicFrames.SplitAddress(0xD9000010, out var value, out var index);

        Assert.Equal(0xD900, value);
        Assert.Equal(0x0010, index);
    }

    [Fact]
    public void BuildCommandBuffer_CarriesTheSelectorInItsTail()
    {
        var buffer = AmlogicFrames.BuildCommandBuffer("disk_initial 0", 0, 1);

        Assert.Equal(68, buffer.Length);
        Assert.Equal("disk_initial 0", Encoding.ASCII.GetString(buffer, 0, 14));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(64)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(66)));
    }

    [Fact]
    public void BuildCommandBuffer_TruncatesTextToTheSixtyFourByteWindow()
    {
        var text = new string((char)0x41, 80);

        var buffer = AmlogicFrames.BuildCommandBuffer(text, 0, 2);
        var payloadBytes = 0;
        for (var index = 0; index < 64; index++)
        {
            if (buffer[index] == 0x41)
            {
                payloadBytes++;
            }
        }

        Assert.Equal(64, payloadBytes);
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(66)));
    }

    [Fact]
    public void BuildAmlcFinalPacket_WritesTheAmlsTrailer()
    {
        var chunk = new byte[512];
        Random.Shared.NextBytes(chunk);

        var packet = AmlogicFrames.BuildAmlcFinalPacket(0x11, 0x22334455, chunk);

        Assert.Equal(512, packet.Length);
        Assert.Equal("AMLS", Encoding.ASCII.GetString(packet, 0, 4));
        Assert.Equal(0x11u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4)));
        Assert.Equal(0x22334455u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(12)));
        Assert.Equal(chunk.AsSpan(16).ToArray(), packet.AsSpan(16).ToArray());
    }

    [Fact]
    public void BuildAmlcFinalPacket_ZeroFillsBeyondAShortLastChunk()
    {
        var chunk = new byte[32];
        Random.Shared.NextBytes(chunk);

        var packet = AmlogicFrames.BuildAmlcFinalPacket(1, 2, chunk);

        Assert.Equal(chunk.AsSpan(16).ToArray(), packet.AsSpan(16, 16).ToArray());
        Assert.All(packet.AsSpan(32).ToArray(), static value => Assert.Equal(0, value));
    }

    [Fact]
    public void BuildHandshakeOkay_IsASixteenByteZeroPaddedOkay()
    {
        var okay = AmlogicFrames.BuildHandshakeOkay();

        Assert.Equal(16, okay.Length);
        Assert.Equal("OKAY", Encoding.ASCII.GetString(okay, 0, 4));
        Assert.All(okay.AsSpan(4).ToArray(), static value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(new byte[] { 0x73, 0x75, 0x63, 0x63, 0x65, 0x73, 0x73, 0x00, 0x00 }, "success")]
    [InlineData(new byte[] { 0x66, 0x61, 0x69, 0x6C, 0x65, 0x64, 0x3A, 0x78 }, "failed:x")]
    public void DecodeText_TrimsTheNulPadding(byte[] raw, string expected)
    {
        Assert.Equal(expected, AmlogicFrames.DecodeText(raw));
    }

    [Theory]
    [InlineData("OK!!", true, false)]
    [InlineData("Continue:32", false, true)]
    [InlineData("Continue:34", false, true)]
    [InlineData("success", false, false)]
    public void ReplyMarkers_AreRecognised(string reply, bool mediaComplete, bool busy)
    {
        Assert.Equal(mediaComplete, AmlogicFrames.IsMediaComplete(reply));
        Assert.Equal(busy, AmlogicFrames.IsContinue(reply));
    }

    [Theory]
    [InlineData("Continue:32", true, false)]
    [InlineData("Continue:34", false, true)]
    [InlineData("OK!!", false, false)]
    [InlineData("success", false, false)]
    public void ReplyMarkers_KeepTheMediaAndBulkBusyRepliesApart(string reply, bool mediaBusy, bool bulkBusy)
    {
        Assert.Equal(mediaBusy, AmlogicFrames.IsMediaBusy(reply));
        Assert.Equal(bulkBusy, AmlogicFrames.IsBulkBusy(reply));
        Assert.Equal(mediaBusy || bulkBusy, AmlogicFrames.IsContinue(reply));
    }

    [Theory]
    [InlineData(0x20, true)]
    [InlineData(0x11, true)]
    [InlineData(0x05, true)]
    [InlineData(0x30, true)]
    [InlineData(0x12, false)]
    [InlineData(0x02, true)]
    [InlineData(0x32, false)]
    [InlineData(0x33, false)]
    [InlineData(0x35, false)]
    [InlineData(0x34, false)]
    [InlineData(0x50, false)]
    public void StagePolicy_MatchesTheMeasuredSplRequestMatrix(byte requestValue, bool allowed)
    {
        var request = (AmlogicRequest)requestValue;

        Assert.Equal(allowed, AmlogicStagePolicy.Allows(AmlogicBootStage.Spl, request));
        if (!allowed)
        {
            Assert.Throws<AmlogicProtocolException>(() => AmlogicStagePolicy.Require(AmlogicBootStage.Spl, request));
        }
    }

    [Theory]
    [InlineData(0x30)]
    [InlineData(0x31)]
    [InlineData(0x32)]
    [InlineData(0x34)]
    [InlineData(0x35)]
    public void StagePolicy_RejectsCommandRequestsAtTheBootRom(byte requestValue)
    {
        Assert.False(AmlogicStagePolicy.Allows(AmlogicBootStage.BootRom, (AmlogicRequest)requestValue));
    }

    [Fact]
    public void StagePolicy_AllowsEveryRequestOnAV2BurningUBoot()
    {
        foreach (var request in Enum.GetValues<AmlogicRequest>())
        {
            Assert.True(AmlogicStagePolicy.Allows(AmlogicBootStage.V2Burning, request));
        }
    }

    [Fact]
    public void StagePolicy_AllowsOnlyIdentifyOnAnUnknownStage()
    {
        Assert.True(AmlogicStagePolicy.Allows(AmlogicBootStage.Unknown, AmlogicRequest.IdentifyHost));
        Assert.False(AmlogicStagePolicy.Allows(AmlogicBootStage.Unknown, AmlogicRequest.WriteLargeMem));
    }
}