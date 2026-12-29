using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class SpacemiTPartitionReaderTests
{
    [Theory]
    [InlineData("OKAY0x0000000100000001", null)]
    [InlineData("OKAY0x0000000140000000", 4294967297L)]
    public void Read_BeyondK1AddressSpace_StopsAfterSizeProbe(string sizeReply, long? limit)
    {
        var link = Script(sizeReply);
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => Read(session, Stream.Null, limit));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Contains("32-bit", error.Message, StringComparison.Ordinal);
        AssertWire(link, "getvar:partition-size:rootfs");
    }

    [Theory]
    [InlineData(4294967295L)]
    [InlineData(4294967296L)]
    public void Read_AddressablePrefixOfLargePartition_AttemptsFirstRound(long limit)
    {
        var link = Script("OKAY0x0000000140000000", "FAILmedia offline");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => Read(session, Stream.Null, limit));

        Assert.Contains("media offline", error.Message, StringComparison.Ordinal);
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs");
    }

    [Fact]
    public void Read_NegativeLimit_RejectsBeforeProbe()
    {
        var link = new ScriptedCommTransport();
        using var session = new FastbootSession(link, 500);

        Assert.Throws<ArgumentOutOfRangeException>(() => Read(session, Stream.Null, -1));

        Assert.Empty(link.Writes);
    }

    [Fact]
    public void Read_ZeroLimit_NeverStagesData()
    {
        var link = Script("OKAY0x0000000140000000");
        using var session = new FastbootSession(link, 500);

        Assert.Equal(0L, Read(session, Stream.Null, 0));

        AssertWire(link, "getvar:partition-size:rootfs");
    }

    [Fact]
    public void Read_PrefixEndsInsideSecondRound_DrainsUploadAndReportsOnlyOutputBytes()
    {
        var link = Script("OKAY0x0000000140000000", "OKAY00000004", "DATA00000004", "ABCD", "OKAY",
            "OKAY0x00000004", "DATA00000004", "EFGH", "OKAY", "OKAYnext");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();
        var progress = new ProgressSink();

        var count = Read(session, output, 6, progress);

        Assert.Equal(6L, count);
        Assert.Equal("ABCDEF"u8.ToArray(), output.ToArray());
        Assert.Equal(new long[] { 4, 6 }, progress.Values);
        Assert.Equal("next", session.ExecuteCommand("getvar:product", TestContext.Current.CancellationToken).Info);
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload", "oem read:rootfs 0x4", "upload", "getvar:product");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(10L)]
    public void Read_DeviceSizeReached_DoesNotProbePastEnd(long? limit)
    {
        var link = Script("OKAY0x04", "OKAY00000004", "DATA00000004", "ABCD", "OKAY");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();

        Assert.Equal(4L, Read(session, output, limit));

        Assert.Equal("ABCD"u8.ToArray(), output.ToArray());
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload");
    }

    [Theory]
    [InlineData("OKAY0x08", "OKAY00000000")]
    [InlineData("OKAY0x08", "OKAY0xGG")]
    [InlineData("OKAY0x08", "OKAY00000005")]
    [InlineData("OKAY0x20000000", "OKAY10000001")]
    public void Read_InvalidSecondStage_RejectsWithoutAnotherUpload(string sizeReply, string stageReply)
    {
        var link = Script(sizeReply, "OKAY00000004", "DATA00000004", "ABCD", "OKAY", stageReply);
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();

        var error = Assert.Throws<FastbootException>(() => Read(session, output, null));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Equal("ABCD"u8.ToArray(), output.ToArray());
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload", "oem read:rootfs 0x4");
    }

    [Fact]
    public void Read_MaximumStageSize_AcceptsUploadCommandBeforeDeviceRefusal()
    {
        var link = Script("OKAY0x10000000", "OKAY10000000", "FAILupload unavailable");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => Read(session, Stream.Null, 1));

        Assert.Contains("upload unavailable", error.Message, StringComparison.Ordinal);
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload");
    }

    [Theory]
    [InlineData("DATA00000000")]
    [InlineData("DATA00000003")]
    [InlineData("DATA00000005")]
    public void Read_DataLengthDiffersFromStage_ResetsBeforeWritingEvenForShortPrefix(string dataReply)
    {
        var link = Script("OKAY0x08", "OKAY00000004", dataReply);
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();

        var error = Assert.Throws<FastbootException>(() => Read(session, output, 2));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Equal(1, link.ResetCount);
        Assert.Equal(0L, output.Length);
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload");
    }

    [Fact]
    public void Read_UploadEndedEarly_FailsWithoutAdvancingOffset()
    {
        var link = Script("OKAY0x08", "OKAY00000004", "DATA00000004", "AB");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();

        Assert.Throws<EndOfStreamException>(() => Read(session, output, null));

        Assert.Equal("AB"u8.ToArray(), output.ToArray());
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload");
    }

    [Fact]
    public void Read_TerminalFail_DoesNotStageNextRound()
    {
        var link = Script("OKAY0x08", "OKAY00000004", "DATA00000004", "ABCD", "FAILread error");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => Read(session, Stream.Null, null));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Contains("read error", error.Message, StringComparison.Ordinal);
        AssertWire(link, "getvar:partition-size:rootfs", "oem read:rootfs", "upload");
    }

    private static long Read(FastbootSession session, Stream output, long? limit, IProgress<long>? progress = null) =>
        SpacemiTPartitionReader.Read(session, "rootfs", output, limit, progress, TestContext.Current.CancellationToken);

    private static ScriptedCommTransport Script(params string[] replies)
    {
        var link = new ScriptedCommTransport();
        foreach (var reply in replies)
        {
            link.Enqueue(reply);
        }

        return link;
    }

    private static void AssertWire(ScriptedCommTransport link, params string[] expected) =>
        Assert.Equal(expected, link.Writes.Select(packet => Encoding.ASCII.GetString(packet)));

    private sealed class ProgressSink : IProgress<long>
    {
        public List<long> Values { get; } = [];

        public void Report(long value) => Values.Add(value);
    }
}