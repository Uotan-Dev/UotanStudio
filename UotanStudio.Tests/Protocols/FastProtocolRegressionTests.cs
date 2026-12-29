using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class FastProtocolRegressionTests
{
    [Theory]
    [InlineData("DATA00000004")]
    [InlineData("DATA00000004\0\r\n")]
    public void FlashPartition_ConfirmedPayload_FlashesOnlyAfterTerminalOkay(string data)
    {
        var link = Script("INFOready\0", data, "INFOreceived\0", "OKAY", "OKAYflashed");
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        var result = Flash(session, source);

        Assert.True(result.IsSuccess);
        Assert.Equal("flashed", result.Info);
        AssertWire(link, "getvar:max-download-size", "download:00000004", "ABCD", "flash:boot");
        Assert.Equal(0, link.ResetCount);
    }

    [Theory]
    [InlineData("flash")]
    [InlineData("boot")]
    [InlineData("update-super")]
    public void DownloadData_EarlyOkay_BlocksEveryDependentCommand(string operation)
    {
        var link = Script("OKAY", "OKAY");
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        var error = Assert.Throws<FastbootException>(() => operation switch
        {
            "flash" => Flash(session, source),
            "boot" => session.Boot(source, 4, cancellationToken: TestContext.Current.CancellationToken),
            "update-super" => session.UpdateSuper("super", source, cancellationToken: TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        });

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Equal(0L, source.Position);
        AssertWire(link, "getvar:max-download-size", "download:00000004");
        Assert.Equal(1, link.ResetCount);
    }

    [Theory]
    [InlineData("DATA00000000")]
    [InlineData("DATA00000003")]
    [InlineData("DATA00000005")]
    [InlineData("DATA4\0")]
    [InlineData("DATA 0000004")]
    [InlineData("DATA0000000G")]
    [InlineData("DATA000000040")]
    [InlineData("DATA00000004\0extra")]
    public void FlashPartition_InvalidDataReply_ResetsWithoutSendingPayloadOrPadding(string data)
    {
        var link = Script(data);
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        var error = Assert.Throws<FastbootException>(() => Flash(session, source));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Equal(0L, source.Position);
        AssertWire(link, "getvar:max-download-size", "download:00000004");
        Assert.Equal(1, link.ResetCount);
    }

    [Theory]
    [InlineData("DATA00000004", FastbootResponseState.Fail, 1)]
    [InlineData("NOPE", FastbootResponseState.Unknown, 1)]
    [InlineData("FAILrejected", FastbootResponseState.Fail, 0)]
    public void Boot_UnconfirmedPayload_NeverBoots(string reply, FastbootResponseState state, int resets)
    {
        var link = Script("DATA00000004", reply);
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        var error = Assert.Throws<FastbootException>(() => session.Boot(source, 4, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(state, error.State);
        AssertWire(link, "getvar:max-download-size", "download:00000004", "ABCD");
        Assert.Equal(resets, link.ResetCount);
    }

    [Fact]
    public void DownloadData_DeviceRefusal_PreservesReasonWithoutResetting()
    {
        var link = Script("FAILdenied");
        using var session = new FastbootSession(link, 500);

        var result = session.DownloadData("ABCD"u8.ToArray(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(FastbootResponseState.Fail, result.State);
        Assert.Equal("denied", result.Info);
        Assert.Equal(0, link.ResetCount);
        AssertWire(link, "getvar:max-download-size", "download:00000004");
    }

    [Fact]
    public void DownloadData_InterruptedTerminalFrame_DiscardsPartialReplyBeforeNextExchange()
    {
        var link = Script("DATA00000004", "OK");
        using var session = new FastbootSession(link, 500);

        var result = session.DownloadData("ABCD"u8.ToArray(), timeout: TimeSpan.FromMilliseconds(100), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(FastbootResponseState.Timeout, result.State);
        Assert.Equal(1, link.ResetCount);
        link.Enqueue("OKAY0x2000");
        Assert.Equal(8192L, session.GetMaxDownloadSize());
        AssertWire(link, "getvar:max-download-size", "download:00000004", "ABCD", "getvar:max-download-size");
    }

    [Fact]
    public void FlashPartition_TruncatedSource_DrainsOnlyMissingBytesAndDoesNotFlash()
    {
        var link = Script("DATA00000004", "OKAYdrained", "OKAYfresh");
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("AB"u8.ToArray());

        Assert.Throws<EndOfStreamException>(() => Flash(session, source));

        Assert.Equal("fresh", session.ExecuteCommand("getvar:product", cancellationToken: TestContext.Current.CancellationToken).Info);
        AssertWire(link, "getvar:max-download-size", "download:00000004", "AB", "\0\0", "getvar:product");
        Assert.Equal(0, link.ResetCount);
    }

    [Fact]
    public void FlashPartition_WriteFailure_ResetsWithoutGuessingHowMuchWasSent()
    {
        var link = Script("DATA00000004");
        link.RejectWrite = (buffer, offset, count) => buffer.AsSpan(offset, count).SequenceEqual("ABCD"u8);
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        Assert.Throws<IOException>(() => Flash(session, source));

        Assert.Equal(1, link.ResetCount);
        AssertWire(link, "getvar:max-download-size", "download:00000004");
    }

    [Fact]
    public void Boot_CancelledBeforeTerminalRead_DoesNotBootOrReuseNegotiatedLimit()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var link = Script("DATA00000004");
        link.OnWrite = packet =>
        {
            if (packet.AsSpan().SequenceEqual("ABCD"u8))
            {
                cancellation.Cancel();
            }

            return [];
        };
        using var session = new FastbootSession(link, 500);
        using var source = new MemoryStream("ABCD"u8.ToArray());

        Assert.Throws<OperationCanceledException>(() => session.Boot(source, 4, cancellationToken: cancellation.Token));

        Assert.Equal(1, link.ResetCount);
        link.Enqueue("OKAY0x2000");
        Assert.Equal(8192L, session.GetMaxDownloadSize());
        AssertWire(link, "getvar:max-download-size", "download:00000004", "ABCD", "getvar:max-download-size");
    }

    [Fact]
    public void FetchToStream_OffsetAndUnknownLength_ChunksOnlyRemainingBytes()
    {
        var link = Replies("OKAY0xA", "OKAY0x4", "DATA00000004", "ABC", "D", "OKAY", "DATA00000002", "EF", "OKAY");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();
        var progress = new SyncProgress<long>();

        var reply = session.FetchToStream("vendor_boot_a", output, 4, -1, progress, TestContext.Current.CancellationToken);

        Assert.True(reply.IsSuccess);
        Assert.Equal("ABCDEF"u8.ToArray(), output.ToArray());
        Assert.Equal(new long[] { 4, 6 }, progress.Reports);
        AssertWire(link, "getvar:partition-size:vendor_boot_a", "getvar:max-fetch-size",
            "fetch:vendor_boot_a:0x00000004:0x00000004", "fetch:vendor_boot_a:0x00000008:0x00000002");
    }

    [Fact]
    public void FetchToStream_ZeroLengthOrAtEnd_DoesNotRequestPayload()
    {
        var link = Replies("OKAY0x10", "OKAY0x0");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();
        var token = TestContext.Current.CancellationToken;

        Assert.True(session.FetchToStream("vendor_boot", output, 2, 0, cancellationToken: token).IsSuccess);
        Assert.Empty(link.Writes);
        Assert.True(session.FetchToStream("vendor_boot_a", output, 16, cancellationToken: token).IsSuccess);
        Assert.True(session.FetchToStream("vendor_boot_b", output, cancellationToken: token).IsSuccess);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.FetchToStream("vendor_boot_a", output, 17, cancellationToken: token));
        Assert.Equal(0L, output.Length);
        AssertWire(link, "getvar:partition-size:vendor_boot_a", "getvar:partition-size:vendor_boot_b");
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, -2)]
    [InlineData(long.MaxValue, 1)]
    public void FetchToStream_InvalidRange_RejectsBeforeDeviceAccess(long offset, long size)
    {
        var link = Replies();
        using var session = new FastbootSession(link, 500);

        Assert.Throws<ArgumentOutOfRangeException>(() => session.FetchToStream("vendor_boot", Stream.Null, offset, size,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(link.Writes);
    }

    [Fact]
    public void FetchToStream_UnreportedCapacity_SendsOnlyOffset()
    {
        var link = Replies("FAILUnknown variable", "OKAY4", "DATA00000002", "OK", "OKAY");
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();

        var result = session.FetchToStream("vendor_boot_a", output, 3, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("OK"u8.ToArray(), output.ToArray());
        AssertWire(link, "getvar:partition-size:vendor_boot_a", "getvar:max-fetch-size", "fetch:vendor_boot_a:0x00000003");
    }

    [Theory]
    [InlineData("DATA00000000")]
    [InlineData("DATA00000001")]
    [InlineData("DATA00000003")]
    public void FetchToStream_MismatchedChunk_RejectsBeforeWriteAndProgress(string length)
    {
        var link = Replies("OKAY4", "DATA00000004", "ABCD", "OKAY", length);
        using var session = new FastbootSession(link, 500);
        using var output = new MemoryStream();
        var progress = new SyncProgress<long>();

        var error = Assert.Throws<FastbootException>(() => session.FetchToStream("vendor_boot_a", output, 0, 6, progress, TestContext.Current.CancellationToken));

        Assert.Equal(FastbootResponseState.Fail, error.State);
        Assert.Equal("ABCD"u8.ToArray(), output.ToArray());
        Assert.Equal(4L, Assert.Single(progress.Reports));
        Assert.Equal(1, link.ResetCount);
        AssertWire(link, "getvar:max-fetch-size", "fetch:vendor_boot_a:0x00000000:0x00000004", "fetch:vendor_boot_a:0x00000004:0x00000002");
    }

    [Theory]
    [InlineData("OKAY", "DATA")]
    [InlineData("FAILread failed", "saved")]
    public void Fetch_FinalStatus_PublishesOnlyConfirmedPayload(string status, string expected)
    {
        using var temp = new TempDirectory();
        var path = temp.Write("vendor.img", "saved");
        var link = Replies("OKAY4", "DATA00000004", "DATA", status);
        using var session = new FastbootSession(link, 500);

        var result = session.Fetch("vendor_boot_a", path, 1, 4, TestContext.Current.CancellationToken);

        Assert.Equal(status == "OKAY", result.IsSuccess);
        Assert.Equal(expected, File.ReadAllText(path));
        Assert.Equal(0, link.ResetCount);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(temp.Path)));
        AssertWire(link, "getvar:max-fetch-size", "fetch:vendor_boot_a:0x00000001:0x00000004");
    }

    [Fact]
    public void Fetch_CancelAfterFirstChunk_PreservesOriginalAndRemovesTemporaryFile()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("vendor.img", "saved");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var link = Replies("OKAY4", "DATA00000004", "ABCD", "OKAY");
        link.OnWrite = packet =>
        {
            if (packet.AsSpan().SequenceEqual("fetch:vendor_boot_a:0x00000004:0x00000001"u8))
            {
                cancel.Cancel();
            }

            return [];
        };
        using var session = new FastbootSession(link, 500);

        Assert.Throws<OperationCanceledException>(() => session.Fetch("vendor_boot_a", path, 0, 5, cancel.Token));
        Assert.Equal("saved", File.ReadAllText(path));
        Assert.Equal(1, link.ResetCount);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(temp.Path)));
        AssertWire(link, "getvar:max-fetch-size", "fetch:vendor_boot_a:0x00000000:0x00000004", "fetch:vendor_boot_a:0x00000004:0x00000001");
    }

    [Theory]
    [InlineData("FAILInvalid partition")]
    [InlineData("FAILPartition not found")]
    [InlineData("OKAY")]
    public void WipeUserData_MissingCache_ErasesOtherPartitionsWithoutFormatting(string cacheReply)
    {
        var link = Replies("OKAYext4", cacheReply, "OKAYraw", "OKAY", "OKAY");
        using var session = new FastbootSession(link, 500);

        session.WipeUserData();

        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata",
            "erase:userdata", "erase:metadata");
    }

    [Theory]
    [InlineData("FAILUnable to retrieve partition type")]
    [InlineData("NOPE")]
    public void WipeUserData_UnconfirmedCache_StopsBeforeFirstErase(string cacheReply)
    {
        var link = Replies("OKAYext4", cacheReply);
        using var session = new FastbootSession(link, 500);

        Assert.Throws<FastbootException>(session.WipeUserData);
        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache");
    }

    [Fact]
    public void WipeUserData_FailedErase_DoesNotProceedToMetadata()
    {
        var link = Replies("OKAYext4", "OKAYext4", "OKAYraw", "OKAY", "FAILbusy");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(session.WipeUserData);

        Assert.Contains("busy", error.Message);
        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata",
            "erase:userdata", "erase:cache");
    }

    [Fact]
    public void WipeAndFormatUserData_UnsupportedType_NeverFallsBackToErase()
    {
        var link = Replies("OKAYraw", "OKAY", "OKAY");
        using var session = new FastbootSession(link, 500);

        Assert.Throws<NotSupportedException>(() => session.WipeAndFormatUserData((_, _, _) => throw new InvalidOperationException(),
            TestContext.Current.CancellationToken));
        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WipeAndFormatUserData_RawOrSparse_UsesDeviceGeometryAndFlashesOriginalBytes(bool sparse)
    {
        using var temp = new TempDirectory();
        var bytes = FormatPayload(sparse);
        var path = temp.WriteBytes("empty.img", bytes);
        var link = Replies("OKAYext4", "FAILInvalid partition", "OKAY", "OKAY0x2000", "OKAY0x2000", "OKAYyes",
            "OKAY", sparse ? "DATA00001034" : "DATA00002000", "OKAY", "OKAY");
        using var session = new FastbootSession(link, 500);

        session.WipeAndFormatUserData((partition, type, capacity) =>
        {
            Assert.Equal("userdata", partition);
            Assert.Equal("ext4", type);
            Assert.Equal(8192L, capacity);
            return path;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(10, link.Writes.Count);
        Assert.Equal(new[] { "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata",
            "getvar:partition-size:userdata", "getvar:max-download-size", "getvar:is-userspace", "erase:userdata",
            sparse ? "download:00001034" : "download:00002000" }, link.Writes.Take(8).Select(packet => Encoding.ASCII.GetString(packet)));
        Assert.Equal(bytes, link.Writes[8]);
        Assert.Equal("flash:userdata"u8.ToArray(), link.Writes[9]);
    }

    [Theory]
    [InlineData("OKAYext4", "OKAY0x3000")]
    [InlineData("OKAYf2fs", "OKAY0x2000")]
    public void WipeAndFormatUserData_IncompatibleLastImage_NoPartitionIsErased(string type, string size)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("empty.img", FormatPayload(false));
        var link = Replies("OKAYext4", "OKAY", type, "OKAY0x2000", "OKAY0x2000", "OKAYyes", size, "OKAYyes");
        using var session = new FastbootSession(link, 500);

        Assert.Throws<InvalidDataException>(() => session.WipeAndFormatUserData((_, _, _) => path, TestContext.Current.CancellationToken));
        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata",
            "getvar:partition-size:userdata", "getvar:max-download-size", "getvar:is-userspace",
            "getvar:partition-size:metadata", "getvar:is-userspace");
        using var reopened = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(8192L, reopened.Length);
    }

    [Fact]
    public void WipeAndFormatUserData_InsufficientDownloadLimit_RejectsBeforeErase()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("empty.img", FormatPayload(false));
        var link = Replies("OKAYext4", "OKAY", "OKAY", "OKAY0x2000", "OKAY0x1fff");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => session.WipeAndFormatUserData((_, _, _) => path, TestContext.Current.CancellationToken));
        Assert.Contains("max-download-size", error.Message);
        AssertWire(link, "getvar:partition-type:userdata", "getvar:partition-type:cache", "getvar:partition-type:metadata",
            "getvar:partition-size:userdata", "getvar:max-download-size");
    }

    [Fact]
    public void WipeAndFormatUserData_F2fsFlashRefused_PropagatesDeviceFailure()
    {
        using var temp = new TempDirectory();
        var bytes = new byte[8192];
        new byte[] { 0x10, 0x20, 0xf5, 0xf2 }.CopyTo(bytes, 1024);
        bytes[1040] = 12;
        bytes[1060] = 2;
        var path = temp.WriteBytes("empty.img", bytes);
        var link = Replies("OKAYf2fs", "OKAY", "OKAY", "OKAY0x2000", "OKAY0x2000", "OKAYyes",
            "OKAY", "DATA00002000", "OKAY", "FAILwrite rejected");
        using var session = new FastbootSession(link, 500);

        var error = Assert.Throws<FastbootException>(() => session.WipeAndFormatUserData((_, _, _) => path, TestContext.Current.CancellationToken));

        Assert.Contains("write rejected", error.Message);
        Assert.Equal("erase:userdata"u8.ToArray(), link.Writes[6]);
        Assert.Equal("download:00002000"u8.ToArray(), link.Writes[7]);
        Assert.Equal(bytes, link.Writes[8]);
        Assert.Equal("flash:userdata"u8.ToArray(), link.Writes[9]);
    }

    private static byte[] FormatPayload(bool sparse)
    {
        var raw = new byte[8192];
        raw[1028] = 2;
        raw[1048] = 2;
        raw[1080] = 0x53;
        raw[1081] = 0xef;
        if (!sparse)
        {
            return raw;
        }

        return
        [
            0x3a, 0xff, 0x26, 0xed, 1, 0, 0, 0, 28, 0, 12, 0, 0, 0x10, 0, 0,
            2, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0,
            0xc1, 0xca, 0, 0, 1, 0, 0, 0, 12, 0x10, 0, 0, .. raw[..4096],
            0xc3, 0xca, 0, 0, 1, 0, 0, 0, 12, 0, 0, 0
        ];
    }

    private static FastbootResponse Flash(FastbootSession session, MemoryStream source) =>
        session.FlashPartition("boot", source, 4, resolveSlot: false, options: FlashPartitionOptions.NoPreflight, cancellationToken: TestContext.Current.CancellationToken);

    private static ScriptedCommTransport Script(params string[] replies) => Replies(["OKAY0x1000", .. replies]);

    private static ScriptedCommTransport Replies(params string[] replies)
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
}