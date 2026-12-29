using UotanStudio.Comm.Protocols.Hisi;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Digests;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HisiVcomTests
{
    private const HisiImageTarget Target = HisiImageTarget.HiKey960Xloader;
    private static readonly byte[] Digest = Convert.FromHexString("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD");

    [Fact]
    public async Task DownloadImageAsync_TrustedImage_SendsExactFramesAfterPreparingOnce()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0xAA]] };
        var preparations = 0;
        var bytes = "abc"u8.ToArray();
        using var image = new MemoryStream(bytes);
        using var session = new HisiSession(link, ct =>
        {
            Assert.Equal(token, ct);
            Assert.Empty(link.Writes);
            Assert.Equal(3, image.Position);
            bytes[0] = 0;
            preparations++;
        });

        await session.DownloadImageAsync(Target, image, 3, Digest, true, cancellationToken: token);

        Assert.True(image.CanRead);
        Assert.Equal(3, link.ReadCount);
        Assert.Collection(link.Writes,
            head => Assert.Equal(Convert.FromHexString("FE00FF0100000003000200003812"), head),
            data => Assert.Equal(Convert.FromHexString("DA01FE6162632826"), data),
            tail => Assert.Equal(Convert.FromHexString("ED02FDBAB0"), tail));
        await DownloadAsync(session, token);
        Assert.Equal(1, preparations);
        Assert.Equal(6, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_PartialFinalBlock_DoesNotPadOrRepeatData()
    {
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0xAA]] };
        using var session = new HisiSession(link);
        var bytes = new byte[1025];
        bytes[^1] = 0xFF;
        using var image = new MemoryStream(bytes);
        byte[] expectedFirst = [0xDA, 1, 0xFE, .. new byte[1024], 0x24, 0x70];

        await session.DownloadImageAsync(Target, image, bytes.Length, Sha256.ComputeHash(bytes), true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Collection(link.Writes,
            head => Assert.Equal(Convert.FromHexString("FE00FF0100000401000200007A30"), head),
            first => Assert.Equal(expectedFirst, first),
            second => Assert.Equal(Convert.FromHexString("DA02FDFFD5A5"), second),
            tail => Assert.Equal(Convert.FromHexString("ED03FC99A0"), tail));
    }

    [Fact]
    public async Task DownloadImageAsync_MaximumImage_WrapsSequenceAndSendsNoEmptyBlock()
    {
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0xAA]] };
        using var session = new HisiSession(link);
        var bytes = new byte[1024 * 1024];
        using var image = new MemoryStream(bytes);

        await session.DownloadImageAsync(Target, image, bytes.Length, Sha256.ComputeHash(bytes), true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1026, link.Writes.Count);
        Assert.Equal(Convert.FromHexString("FE00FF010010000000020000E1BB"), link.Writes[0]);
        Assert.Equal(Convert.FromHexString("DAFF00"), link.Writes[255][..3]);
        Assert.Equal(Convert.FromHexString("DA00FF"), link.Writes[256][..3]);
        Assert.Equal(Convert.FromHexString("DA01FE"), link.Writes[257][..3]);
        Assert.Equal(1029, link.Writes[1024].Length);
        Assert.Equal(Convert.FromHexString("ED01FEDF80"), link.Writes[^1]);
    }

    [Fact]
    public async Task DownloadImageAsync_InvalidRequests_NeverPrepareOrTouchDevice()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        var preparations = 0;
        using var session = new HisiSession(link, _ => preparations++);
        using var image = new MemoryStream("abc"u8.ToArray());

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.DownloadImageAsync(Target, image, 3, Digest, false, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadImageAsync(default, image, 3, Digest, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadImageAsync(Target, image, 0, Digest, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadImageAsync(Target, image, 1048577, Digest, true, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadImageAsync(Target, image, 3, Digest, true, 0, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadImageAsync(Target, image, 3, Digest, true, 60001, token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.DownloadImageAsync(Target, image, 3, Digest[..31], true, cancellationToken: token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.DownloadImageAsync(Target, image, 3, Digest, true, cancellationToken: new CancellationToken(true)));

        Assert.Equal(0, image.Position);
        Assert.Equal(0, preparations);
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_TruncationTrailingBytesOrWrongDigest_RejectsBeforePreparationAndAllowsCorrection()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport { OnWrite = _ => [[0xAA]] };
        var preparations = 0;
        using var session = new HisiSession(link, _ => preparations++);
        using var truncated = new MemoryStream("ab"u8.ToArray());
        using var extra = new MemoryStream("abcd"u8.ToArray());
        using var altered = new MemoryStream("abd"u8.ToArray());

        await Assert.ThrowsAsync<EndOfStreamException>(() => session.DownloadImageAsync(Target, truncated, 3, Digest, true, cancellationToken: token));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.DownloadImageAsync(Target, extra, 3, Digest, true, cancellationToken: token));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.DownloadImageAsync(Target, altered, 3, Digest, true, cancellationToken: token));

        Assert.Equal(0, preparations);
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
        await DownloadAsync(session, token);
        Assert.Equal(1, preparations);
        Assert.Equal(3, link.Writes.Count);
    }

    [Theory]
    [InlineData(0xFE, "55", 1)]
    [InlineData(0xDA, "AAAA", 2)]
    [InlineData(0xED, "00", 3)]
    public async Task DownloadImageAsync_InvalidAck_StopsImmediatelyAndFaultsSession(int kind, string response, int count)
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = frame => frame[0] == kind ? [Convert.FromHexString(response)] : [[0xAA]]
        };
        using var session = new HisiSession(link);

        await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(session, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadAsync(session, token));

        Assert.Equal(count, link.Writes.Count);
        Assert.Equal(count, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_NoAck_TimesOutWithoutRetry()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSession(link);

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => DownloadAsync(session, token));
        Assert.Equal("comm.hisi.timeout", ErrorCodeTag.Resolve(timeout)?.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadAsync(session, token));

        Assert.Single(link.Writes);
        Assert.Equal(1, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_PreparationFails_FaultsWithoutWritingOrRetrying()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSession(link, _ => throw new IOException("CDC setup failed."));

        await Assert.ThrowsAsync<IOException>(() => DownloadAsync(session, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadAsync(session, token));

        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_CancellationAfterWrite_StopsBeforeReadAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ =>
            {
                cancellation.Cancel();
                return [[0xAA]];
            }
        };
        using var session = new HisiSession(link);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DownloadAsync(session, cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadAsync(session, token));

        Assert.Single(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_RefusedDataWrite_DoesNotReadOrSendTail()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport
        {
            OnWrite = _ => [[0xAA]],
            RejectWrite = (data, offset, _) => data[offset] == 0xDA
        };
        using var session = new HisiSession(link);

        var error = await Assert.ThrowsAsync<IOException>(() => DownloadAsync(session, token));
        Assert.Equal("comm.hisi.write_failed", ErrorCodeTag.Resolve(error)?.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadAsync(session, token));

        Assert.Single(link.Writes);
        Assert.Equal(1, link.ReadCount);
    }

    [Fact]
    public async Task DownloadImageAsync_ReentrantDownload_RejectsSecondTransferWithoutInterleaving()
    {
        var token = TestContext.Current.CancellationToken;
        using var link = new ScriptedCommTransport();
        using var session = new HisiSession(link);
        Task? nested = null;
        link.OnWrite = _ =>
        {
            if (link.Writes.Count == 1)
            {
                nested = DownloadAsync(session, token);
            }

            return [[0xAA]];
        };

        await DownloadAsync(session, token);

        Assert.NotNull(nested);
        await Assert.ThrowsAsync<InvalidOperationException>(() => nested);
        Assert.Equal(3, link.Writes.Count);
        Assert.Equal(3, link.ReadCount);
    }

    [Fact]
    public async Task Dispose_Repeated_LeavesTransportToLeaseAndPreventsDownload()
    {
        using var link = new ScriptedCommTransport();
        var session = new HisiSession(link);

        session.Dispose();
        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => DownloadAsync(session, TestContext.Current.CancellationToken));
        Assert.True(link.IsConnected);
        Assert.Equal(0, link.DisposeCount);
        Assert.Equal(0, link.ResetCount);
        Assert.Empty(link.Writes);
        Assert.Equal(0, link.ReadCount);
    }

    private static async Task DownloadAsync(HisiSession session, CancellationToken cancellationToken)
    {
        using var image = new MemoryStream("abc"u8.ToArray());
        await session.DownloadImageAsync(Target, image, 3, Digest, true, cancellationToken: cancellationToken);
    }
}