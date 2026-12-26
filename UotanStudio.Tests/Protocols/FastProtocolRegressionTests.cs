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

    private static FastbootResponse Flash(FastbootSession session, MemoryStream source) =>
        session.FlashPartition("boot", source, 4, resolveSlot: false, options: FlashPartitionOptions.NoPreflight, cancellationToken: TestContext.Current.CancellationToken);

    private static ScriptedCommTransport Script(params string[] replies)
    {
        var link = new ScriptedCommTransport();
        link.Enqueue("OKAY0x1000");
        foreach (var reply in replies)
        {
            link.Enqueue(reply);
        }

        return link;
    }

    private static void AssertWire(ScriptedCommTransport link, params string[] expected) =>
        Assert.Equal(expected, link.Writes.Select(packet => Encoding.ASCII.GetString(packet)));
}