using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class TegraNv3pSessionTests
{
    private const string Status = "010000000100000007000000280000000A000000"
        + "4F4B000000000000000000000000000000000000000000000000000000000000"
        + "000000007856341217FEFFFF";
    private const string StatusAck = "010000000400000007000000F4FFFFFF";
    private const string GetBct = "0100000001000000000000000000000002000000FCFFFFFF";
    private const string BctReplies = "010000000400000000000000FBFFFFFF"
        + "0100000002000000050000000400000000200000D4FFFFFF" + Status;

    [Fact]
    public async Task GetStatusAsync_PaddedTransferThenSplitFrames_PreservesOnlyPacketBytes()
    {
        using var transport = new ScriptedCommTransport();
        var packet = Convert.FromHexString(Status);
        var padded = new byte[8192];
        packet.CopyTo(padded, 0);
        transport.Enqueue(padded);
        transport.Enqueue(packet[..3]);
        transport.Enqueue(packet[3..19]);
        transport.Enqueue(packet[19..62]);
        transport.Enqueue([.. packet[62..], .. packet[..1]]);
        transport.Enqueue(packet[1..]);
        using var session = new TegraNv3pSession(transport);

        var first = await session.GetStatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, transport.ReadCount);
        var second = await session.GetStatusAsync(TestContext.Current.CancellationToken);
        var third = await session.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new TegraNv3pDeviceStatus("OK", 0, 0x12345678), first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
        Assert.Equal(6, transport.ReadCount);
        Assert.Equal(3, transport.Writes.Count);
        Assert.All(transport.Writes, write => Assert.Equal(Convert.FromHexString(StatusAck), write));
        Assert.Equal(0u, session.Sequence);
    }

    [Fact]
    public async Task GetBctAsync_CoalescedRepliesAndPayloadAcrossBuffer_AcknowledgesVerifiedFrames()
    {
        using var transport = new ScriptedCommTransport();
        transport.Enqueue([.. Convert.FromHexString(BctReplies), 0x01, 0x55]);
        var expected = new byte[8192];
        expected[^1] = 0xA5;
        transport.Enqueue([.. Convert.FromHexString("01000000020000000600000000200000"),
            .. expected, 0x32, 0xFF, 0xFF, 0xFF]);
        using var session = new TegraNv3pSession(transport);

        var bct = await session.GetBctAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, bct);
        Assert.Equal(3, transport.ReadCount);
        Assert.Equal(1u, session.Sequence);
        Assert.Collection(transport.Writes,
            write => Assert.Equal(Convert.FromHexString(GetBct), write),
            write => Assert.Equal(Convert.FromHexString("010000000400000005000000F6FFFFFF"), write),
            write => Assert.Equal(Convert.FromHexString(StatusAck), write),
            write => Assert.Equal(Convert.FromHexString("010000000400000006000000F5FFFFFF"), write));
    }

    [Theory]
    [InlineData("00000000")]
    [InlineData("01200000")]
    [InlineData("FFFFFFFF")]
    public async Task GetBctAsync_InvalidPayloadLength_NacksBeforeReadingPayload(string length)
    {
        using var transport = new ScriptedCommTransport();
        transport.Enqueue(Convert.FromHexString(BctReplies + "010000000200000006000000" + length));
        using var session = new TegraNv3pSession(transport);

        var error = await Assert.ThrowsAsync<TegraProtocolException>(() =>
            session.GetBctAsync(TestContext.Current.CancellationToken));

        Assert.Contains("1..8192", error.Message);
        Assert.Equal(1, transport.ReadCount);
        Assert.Equal(Convert.FromHexString("01000000050000000600000003000000F1FFFFFF"), transport.Writes[^1]);
    }

    [Theory]
    [InlineData(63, "status checksum")]
    [InlineData(64, "failed its checksum")]
    public async Task GetStatusAsync_TruncatedOrCorruptFooter_DoesNotAcknowledge(int length, string diagnostic)
    {
        using var transport = new ScriptedCommTransport();
        var packet = Convert.FromHexString(Status);
        packet[^1] ^= 1;
        transport.Enqueue(packet[..length]);
        using var session = new TegraNv3pSession(transport);

        var error = await Assert.ThrowsAsync<TegraProtocolException>(() =>
            session.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Contains(diagnostic, error.Message);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task GetBctAsync_FragmentedNack_PreservesDeviceCodeAndStopsCommand()
    {
        using var transport = new ScriptedCommTransport();
        transport.Enqueue(Convert.FromHexString("0100000005000000000000000200"));
        transport.Enqueue(Convert.FromHexString("0000F8FFFFFF"));
        using var session = new TegraNv3pSession(transport);

        var error = await Assert.ThrowsAsync<TegraProtocolException>(() =>
            session.GetBctAsync(TestContext.Current.CancellationToken));

        Assert.Equal(2u, error.StatusCode);
        Assert.Equal(Convert.FromHexString(GetBct), Assert.Single(transport.Writes));
        Assert.Equal(2, transport.ReadCount);
    }
}