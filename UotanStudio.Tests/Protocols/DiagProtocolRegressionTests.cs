using UotanStudio.Comm.Protocols.Diag;
using UotanStudio.Comm.Protocols.Edl.Streaming;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class DiagProtocolRegressionTests
{
    private const string FileOpen = "4B130200 07000000 00000000";
    private const string FileClose = "4B130300 00000000";
    private const string DirectoryOpen = "4B130B00 44332281 00000000";
    private const string DirectoryClose = "4B130D00 00000000";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void SubsysDispatch_WideOpcode_UsesOneByteSubsystemAndLittleEndianOpcode()
    {
        Assert.Equal(Hex("4B3E3412 7D"), DiagSubsysPacket.EncodeRequest(0x3E, 0x1234, [0x7D]));
        var reply = DiagSubsysPacket.DecodeResponse(Hex("4B133412"));
        Assert.Equal((ushort)0x13, reply.SubsystemId);
        Assert.Equal((ushort)0x1234, reply.SubsystemCommand);
        Assert.Empty(reply.Body);
        Assert.Throws<ArgumentOutOfRangeException>(() => DiagSubsysPacket.EncodeRequest(256, 1, []));
        Assert.Throws<InvalidDataException>(() => DiagSubsysPacket.DecodeResponse(Hex("4C13020000")));
        Assert.Throws<InvalidDataException>(() => DiagSubsysPacket.DecodeResponse(Hex("4B1302")));
    }

    [Fact]
    public void HdlcCodec_EscapesFlagAndEscapeAndRoundTripsWithCrc()
    {
        var payload = Hex("267E7D00");

        var frame = DiagHdlcCodec.Encode(payload, withCrc: true);

        Assert.Contains(Hex("7D5E"), frame);
        Assert.Contains(Hex("7D5D"), frame);
        Assert.True(DiagHdlcCodec.TryDecode(frame, withCrc: true, verifyCrc: true, out var decoded));
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void HdlcCodec_CorruptedCrc_IsRejected()
    {
        var frame = DiagHdlcCodec.Encode(Hex("260100"), withCrc: true);
        frame[^2] ^= 0x01;

        Assert.False(DiagHdlcCodec.TryDecode(frame, withCrc: true, verifyCrc: true, out _));
    }

    [Fact]
    public async Task ExchangeAsync_DiscardsUnrelatedLogFrameAndReturnsMatchingReply()
    {
        using var wire = new ScriptedCommTransport();
        wire.Enqueue([.. Frame("990102"), .. Frame("27020000 AA 0000")]);
        using var session = new DiagSession(wire);

        var reply = await session.ExchangeAsync(Hex("260200"), Token);

        Assert.Equal(Hex("27020000AA0000"), reply);
    }

    [Fact]
    public async Task ReadNvItemAsync_StatusError_ReportsFailureWithoutWritingAgain()
    {
        using var wire = Script("27 3412 0000 0200");
        using var session = new DiagSession(wire);

        var error = await Assert.ThrowsAsync<DiagException>(() => session.ReadNvItemAsync(0x1234, Token));

        Assert.Contains("status 2", error.Message, StringComparison.Ordinal);
        AssertRequests(wire, "26 3412");
    }

    [Fact]
    public async Task ReadNvItemAsync_ValidResponse_ReturnsEchoedData()
    {
        using var wire = Script("27 3412 AABB 0000");
        using var session = new DiagSession(wire);

        var item = await session.ReadNvItemAsync(0x1234, Token);

        Assert.Equal((ushort)0x1234, item.Id);
        Assert.Equal(Hex("AABB"), item.Data);
        AssertRequests(wire, "26 3412");
    }

    [Fact]
    public async Task NvAndQcnWriteOperations_WithoutConfirmation_SendNothing()
    {
        using var wire = new ScriptedCommTransport();
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<ArgumentException>(() => session.WriteNvItemAsync(new DiagNvItem(1, [1]), false, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendSpcAsync("123456", false, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.RestoreQcnAsync("unused.qcn", false, cancellationToken: Token));

        Assert.Empty(wire.Writes);
    }

    [Fact]
    public void NvPacket_EncodeWriteRequest_ZeroPadsToClassicPayloadSize()
    {
        var packet = DiagNvPacket.EncodeWriteRequest(0x1234, Hex("AABB"));

        Assert.Equal(130, packet.Length);
        Assert.Equal(Hex("3412AABB"), packet[..4]);
        Assert.All(packet[4..], value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public void EncodeEfsString_Utf8Path_CountsTrailingNullWithoutLengthPrefix()
    {
        Assert.Equal(Hex("2F E4B8AD 00"), DiagSubsysPacket.EncodeEfsString("/中"));
        var path = "/" + new string('é', 127);
        Assert.Equal(256, DiagSubsysPacket.EncodeEfsString(path).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => DiagSubsysPacket.EncodeEfsString(path + "x"));
    }

    [Fact]
    public async Task ListEfsDirectoryAsync_MixedEntries_EchoesHandleAndOneBasedSequenceUntilEnd()
    {
        using var wire = Script(DirectoryOpen,
            "4B130C00 44332281 01000000 00000000 01000000 00400000 00000000 00000000 00000000 00000000 6400",
            "4B130C00 44332281 02000000 00000000 02000000 00800000 01000000 00000000 00000000 00000000 6600",
            "4B130C00 44332281 03000000 00000000 00000000 00000000 00000000 00000000 00000000 00000000 00",
            DirectoryClose);
        using var session = new DiagSession(wire);

        var entries = await session.ListEfsDirectoryAsync("/", Token);

        Assert.Collection(entries, entry => Assert.Equal(("d", true), entry), entry => Assert.Equal(("f", false), entry));
        AssertRequests(wire, "4B130B00 2F00", "4B130C00 44332281 01000000", "4B130C00 44332281 02000000",
            "4B130C00 44332281 03000000", "4B130D00 44332281");
    }

    [Theory]
    [InlineData("4B130C00 44332281 02000000 00000000 01000000 00400000 00000000 00000000 00000000 00000000 6400")]
    [InlineData("4B130C00 44332281 01000000 00000000 01000000 00400000 00000000 00000000 00000000 00000000 64")]
    [InlineData("4B130C00 44332281 01000000 00000040")]
    public async Task ListEfsDirectoryAsync_InvalidEntry_RejectsAndClosesOriginalHandle(string reply)
    {
        using var wire = Script(DirectoryOpen, reply, DirectoryClose);
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<DiagException>(() => session.ListEfsDirectoryAsync("/", Token));

        AssertRequests(wire, "4B130B00 2F00", "4B130C00 44332281 01000000", "4B130D00 44332281");
    }

    [Fact]
    public async Task ReadEfsFileAsync_ShortReadsAtLimit_AdvancesByActualCountAndProbesEof()
    {
        using var wire = Script(FileOpen, "4B130400 07000000 00000000 02000000 00000000 7E7D",
            "4B130400 07000000 02000000 01000000 00000000 FF",
            "4B130400 07000000 03000000 00000000 00000000", FileClose);
        using var session = new DiagSession(wire);

        Assert.Equal(Hex("7E7DFF"), await session.ReadEfsFileAsync("/f", 3, Token));

        AssertRequests(wire, "4B130200 00000000 00000000 2F6600", "4B130400 07000000 04000000 00000000",
            "4B130400 07000000 02000000 02000000", "4B130400 07000000 01000000 03000000", "4B130300 07000000");
    }

    [Theory]
    [InlineData("4B130400 08000000 00000000 00000000 00000000")]
    [InlineData("4B130400 07000000 01000000 00000000 00000000")]
    [InlineData("4B130400 07000000 00000000 02000000 00000000 01")]
    [InlineData("4B130400 07000000 00000000 FFFFFFFF 00000000")]
    public async Task ReadEfsFileAsync_BadEchoOrLength_RejectsAndCloses(string reply)
    {
        using var wire = Script(FileOpen, reply, FileClose);
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<DiagException>(() => session.ReadEfsFileAsync("/f", 1024, Token));

        AssertRequests(wire, "4B130200 00000000 00000000 2F6600", "4B130400 07000000 00040000 00000000",
            "4B130300 07000000");
    }

    [Fact]
    public async Task ReadEfsFileAsync_ExceedsZeroLimitAndCloseFails_PreservesLimitError()
    {
        using var wire = Script(FileOpen, "4B130400 07000000 00000000 01000000 00000000 AA", "4B130300 02000000");
        using var session = new DiagSession(wire);

        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadEfsFileAsync("/f", 0, Token));

        Assert.IsType<DiagException>(error.Data["Efs2CloseError"]);
        AssertRequests(wire, "4B130200 00000000 00000000 2F6600", "4B130400 07000000 01000000 00000000",
            "4B130300 07000000");
    }

    [Fact]
    public async Task WriteEfsFileAsync_PartialAck_ResendsOnlyRemainingBytes()
    {
        using var wire = Script(FileOpen, "4B130500 07000000 00000000 01000000 00000000",
            "4B130500 07000000 01000000 02000000 00000000", FileClose);
        using var session = new DiagSession(wire);

        await session.WriteEfsFileAsync("/f", Hex("010203"), true, Token);

        AssertRequests(wire, "4B130200 41020000 80810000 2F6600", "4B130500 07000000 00000000 010203",
            "4B130500 07000000 01000000 0203", "4B130300 07000000");
    }

    [Theory]
    [InlineData("4B130500 07000000 00000000 00000000 00000000")]
    [InlineData("4B130500 07000000 00000000 02000000 00000000")]
    [InlineData("4B130500 07000000 01000000 01000000 00000000")]
    public async Task WriteEfsFileAsync_InvalidAck_RejectsWithoutRetry(string reply)
    {
        using var wire = Script(FileOpen, reply, FileClose);
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<DiagException>(() => session.WriteEfsFileAsync("/f", Hex("01"), true, Token));

        AssertRequests(wire, "4B130200 41020000 80810000 2F6600", "4B130500 07000000 00000000 01", "4B130300 07000000");
    }

    [Fact]
    public async Task WriteEfsFileAsync_EmptyFile_ClosesWithoutWriteAndReportsCloseFailure()
    {
        using var wire = Script(FileOpen, "4B130300 01000000");
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<DiagException>(() => session.WriteEfsFileAsync("/f", default, true, Token));

        AssertRequests(wire, "4B130200 41020000 80810000 2F6600", "4B130300 07000000");
    }

    [Fact]
    public async Task ReadEfsFileAsync_CanceledDuringRead_StillClosesHandle()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var wire = new ScriptedCommTransport();
        wire.OnWrite = _ =>
        {
            if (wire.Writes.Count == 2)
            {
                source.Cancel();
                return [];
            }

            return [Frame(wire.Writes.Count == 1 ? FileOpen : FileClose)];
        };
        using var session = new DiagSession(wire);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReadEfsFileAsync("/f", 1, source.Token));

        AssertRequests(wire, "4B130200 00000000 00000000 2F6600", "4B130400 07000000 02000000 00000000",
            "4B130300 07000000");
    }

    [Fact]
    public async Task DeleteEfsFileAsync_AlternateSubsystem_UsesUnlinkWithTerminatedPath()
    {
        using var wire = Script("4B3E0800 00000000");
        using var session = new DiagSession(wire, null, 0x3E);

        await session.DeleteEfsFileAsync("/f", true, Token);

        AssertRequests(wire, "4B3E0800 2F6600");
    }

    [Theory]
    [InlineData("4B3E0800 00000000")]
    [InlineData("4B130900 00000000")]
    [InlineData("4B130800 00000040")]
    [InlineData("4B130800 0000")]
    [InlineData("47")]
    public async Task DeleteEfsFileAsync_MismatchOrDeviceError_DoesNotRetry(string reply)
    {
        using var wire = Script(reply);
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<DiagException>(() => session.DeleteEfsFileAsync("/f", true, Token));

        AssertRequests(wire, "4B130800 2F6600");
    }

    [Fact]
    public async Task SendEfs2Async_ReadOnlyOpen_ReturnsFullBodyAndAcceptsDescriptorZero()
    {
        using var wire = Script("4B130200 00000000 00000000", FileClose);
        using var session = new DiagSession(wire);

        Assert.Equal(new byte[8], await session.SendEfs2Async(2, Hex("00000000 00000000 2F6600"), Token));
        Assert.Equal(new byte[4], await session.SendEfs2Async(3, new byte[4], Token));
        AssertRequests(wire, "4B130200 00000000 00000000 2F6600", "4B130300 00000000");
    }

    [Fact]
    public async Task EfsOperations_InvalidOrUnconfirmedArguments_SendNothing()
    {
        using var wire = new ScriptedCommTransport();
        using var session = new DiagSession(wire);

        await Assert.ThrowsAsync<ArgumentException>(() => session.DeleteEfsFileAsync("/f", false, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.WriteEfsFileAsync("/f", default, false, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.DeleteEfsFileAsync("/f\0x", true, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => session.ListEfsDirectoryAsync("relative", Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadEfsFileAsync("/f", -1, Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.ReadEfsSyncStatusAsync(Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendEfs2Async(14, default, Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendEfs2Async(8, Hex("2F6600"), Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendEfs2Async(2, Hex("41020000 00000000 2F6600"), Token));

        Assert.Empty(wire.Writes);
    }

    private const string BuildIdReply =
        "7C 01000060 0E000013 100000 4D5053532E41542E342E332D30303339332E31312D534D373135305F47454E5F544553542D3154 00 00";
    private const string VersionReply =
        "00 46656220 31312032 3031 39 32313A33 333A3339 46656220 31312032 3031 39 32313A30 303A3030 736D3731 35302E67 2A 09 FF 6400 30 00 E6";
    private const string DirectoryEnd =
        "4B130C00 44332281 01000000 00000000 00000000 00000000 00000000 00000000 00000000 00000000 00";

    [Fact]
    public void IdentityPacket_VersionResponseCapturedOnDevice_ParsesEveryFieldAndThePlatform()
    {
        var info = DiagIdentityPacket.DecodeVersion(Hex(VersionReply));

        Assert.Equal("Feb 11 2019", info.CompileDate);
        Assert.Equal("21:33:39", info.CompileTime);
        Assert.Equal("Feb 11 2019", info.ReleaseDate);
        Assert.Equal("21:00:00", info.ReleaseTime);
        Assert.Equal("sm7150.g", info.VersionDirectory);
        Assert.Equal("SM7150", info.ChipPlatform);
        Assert.Equal("Feb 11 2019 21:33:39", info.CompiledAt);
        Assert.Equal((byte)0x2A, info.StationClassMark);
        Assert.Equal((byte)0x09, info.MobileCaiRevision);
        Assert.Equal((byte)0xFF, info.MobileModel);
        Assert.Equal((ushort)100, info.MobileFirmwareRevision);
    }

    [Theory]
    [InlineData("00 46656220 31312032")]
    [InlineData("7C 46656220 31312032 3031 39 32313A33 333A3339 46656220 31312032 3031 39 32313A30 303A3030 736D3731 35302E67")]
    public void IdentityPacket_VersionResponseTruncatedOrForeign_IsRejected(string payload)
    {
        Assert.Throws<InvalidDataException>(() => DiagIdentityPacket.DecodeVersion(Hex(payload)));
    }

    [Fact]
    public void IdentityPacket_BuildIdResponseCapturedOnDevice_SkipsOpaqueBytesAndReadsBothStrings()
    {
        var identity = DiagIdentityPacket.DecodeBuildId(Hex(BuildIdReply));

        Assert.Equal(0x60000001u, identity.MsmVersion);
        Assert.Equal(0x1300000Eu, identity.ModelNumber);
        Assert.Equal("MPSS.AT.4.3-00393.11-SM7150_GEN_TEST-1T", identity.BuildInfo);
        Assert.Equal(string.Empty, identity.ModelString);
    }

    [Fact]
    public void IdentityPacket_BuildIdResponseWithoutOpaqueBytes_ReadsBuildAndModelStrings()
    {
        var identity = DiagIdentityPacket.DecodeBuildId(Hex("7C 01000000 02000000 4D5053532E41542E342E3100 534D3835353000"));

        Assert.Equal("MPSS.AT.4.1", identity.BuildInfo);
        Assert.Equal("SM8550", identity.ModelString);
    }

    [Theory]
    [InlineData("7C 01000060")]
    [InlineData("7B 01000060 0E000013 4D50")]
    public void IdentityPacket_BuildIdResponseTruncatedOrForeign_IsRejected(string payload)
    {
        Assert.Throws<InvalidDataException>(() => DiagIdentityPacket.DecodeBuildId(Hex(payload)));
    }

    [Fact]
    public async Task ReadNvItemAsync_DeviceErrorResponse_FailsAtOnceWithTheRejectionCode()
    {
        using var wire = Script("4226");
        using var session = new DiagSession(wire);

        var error = await Assert.ThrowsAsync<DiagException>(() => session.ReadNvItemAsync(85, Token));

        Assert.Equal((byte)0x42, error.RejectionCode);
        Assert.False(error.TimedOut);
        Assert.Null(error.NvStatus);
        AssertRequests(wire, "26 5500");
    }

    [Fact]
    public async Task ReadNvItemAsync_NonZeroStatus_CarriesTheStatusWithoutARejectionCode()
    {
        using var wire = Script("26 2602 00 0500");
        using var session = new DiagSession(wire);

        var error = await Assert.ThrowsAsync<DiagException>(() => session.ReadNvItemAsync(550, Token));

        Assert.Equal((ushort)5, error.NvStatus);
        Assert.Null(error.RejectionCode);
        Assert.False(error.TimedOut);
    }

    [Fact]
    public async Task ExchangeAsync_SilentLink_ReportsTheDeadlineWithoutARejectionCode()
    {
        using var wire = new ScriptedCommTransport();
        using var session = new DiagSession(wire, timeoutMs: 40);

        var error = await Assert.ThrowsAsync<DiagException>(() => session.ExchangeAsync([DiagConstants.ExtBuildIdRequest], Token));

        Assert.True(error.TimedOut);
        Assert.Null(error.RejectionCode);
        AssertRequests(wire, "7C");
    }

    [Fact]
    public async Task ReadDeviceInfoAsync_ScriptedTarget_ProbesEveryMemberAndStopsEachProbeAtItsFirstHit()
    {
        using var wire = Script(BuildIdReply, VersionReply,
            "26 0700 64000000 0000",
            "26 2602 08 4A095124 30325781 0000",
            "26 9707 01020304050607 0000",
            DirectoryOpen, DirectoryEnd, DirectoryClose);
        using var session = new DiagSession(wire);

        var info = await session.ReadDeviceInfoAsync(Token);

        Assert.Equal("MPSS.AT.4.3-00393.11-SM7150_GEN_TEST-1T", info.Build?.BuildInfo);
        Assert.Equal("SM7150", info.Version?.ChipPlatform);
        Assert.True(info.NvReadable);
        Assert.Equal("490154203237518", info.Imei);
        Assert.Equal("07060504030201", info.Meid);
        Assert.True(info.Efs2Accessible);
        AssertRequests(wire, "7C", "00", "26 0700", "26 2602", "26 9707",
            "4B130B00 2F00", "4B130C00 44332281 01000000", "4B130D00 44332281");
    }

    [Fact]
    public async Task ReadDeviceInfoAsync_InactiveOrGarbageIdentityItems_LeaveTheIdentifiersUnread()
    {
        using var wire = Script(BuildIdReply, VersionReply,
            "26 0700 64000000 0000",
            "26 2602 2F6E762F6974656D5F66696C65730000 0000",
            "26 C901 00 0500",
            "26 9707 00 0500",
            "26 E215 00 0600",
            DirectoryOpen, DirectoryEnd, DirectoryClose);
        using var session = new DiagSession(wire);

        var info = await session.ReadDeviceInfoAsync(Token);

        Assert.True(info.NvReadable);
        Assert.Null(info.Imei);
        Assert.Null(info.Meid);
        Assert.True(info.Efs2Accessible);
        AssertRequests(wire, "7C", "00", "26 0700", "26 2602", "26 C901", "26 9707", "26 DE15",
            "4B130B00 2F00", "4B130C00 44332281 01000000", "4B130D00 44332281");
    }

    [Fact]
    public async Task ReadDeviceInfoAsync_TargetRefusesEveryProbe_ReportsNegativeResultsAndStillReadsIdentity()
    {
        using var wire = Script(BuildIdReply, VersionReply,
            "4226", "4226", "4226", "4226",
            "4226", "4226",
            "4226", "4226",
            "13 4B130B00 2F00");
        using var session = new DiagSession(wire);

        var info = await session.ReadDeviceInfoAsync(Token);

        Assert.Equal("SM7150", info.Version?.ChipPlatform);
        Assert.False(info.NvReadable);
        Assert.Null(info.Imei);
        Assert.Null(info.Meid);
        Assert.False(info.Efs2Accessible);
        AssertRequests(wire, "7C", "00", "26 0700", "26 0800", "26 0600", "26 0400", "26 2602", "26 C901", "26 9707",
            "26 DE15", "4B130B00 2F00");
    }

    [Fact]
    public async Task ReadDeviceInfoAsync_SilentLink_StopsAfterTheFirstDeadline()
    {
        using var wire = new ScriptedCommTransport();
        using var session = new DiagSession(wire, timeoutMs: 40);

        var info = await session.ReadDeviceInfoAsync(Token);

        Assert.Null(info.Build);
        Assert.Null(info.Version);
        Assert.Null(info.NvReadable);
        Assert.Null(info.Imei);
        Assert.Null(info.Meid);
        Assert.Null(info.Efs2Accessible);
        AssertRequests(wire, "7C");
    }

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", string.Empty));

    private static byte[] Frame(string text) => DiagHdlcCodec.Encode(Hex(text), withCrc: true);

    private static ScriptedCommTransport Script(params string[] replies)
    {
        var wire = new ScriptedCommTransport();
        foreach (var reply in replies)
        {
            wire.Enqueue(Frame(reply));
        }

        return wire;
    }

    private static void AssertRequests(ScriptedCommTransport wire, params string[] expected)
    {
        Assert.Equal(expected.Length, wire.Writes.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(Frame(expected[i]), wire.Writes[i]);
        }
    }
}