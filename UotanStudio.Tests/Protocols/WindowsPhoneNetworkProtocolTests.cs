using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Threading.Channels;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Hash.Crc32Ieee;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Wire-format and session checks for the Windows Phone IpOverUsb, Sirep and CoreCon protocols. Fixed byte
/// vectors come from the reference Python client; session tests drive an in-memory fake USB session and never
/// open a transport or contact a device.
/// <para>Windows Phone IpOverUsb、Sirep 与 CoreCon 协议的线格式与会话校验。固定字节向量来自参考 Python 客户端；
/// 会话测试使用内存假 USB 会话驱动，不打开传输也不接触设备。</para>
/// </summary>
public sealed class WindowsPhoneNetworkProtocolTests
{
    private const uint HostStreamOne = 0x80000001;
    private const uint PhoneStreamOne = 0x00000001;
    private const string InstallationPath = @"C:\Data\SharedData\PhoneTools\11.0\Install\{00112233-4455-6677-8899-AABBCCDDEEFF}.xap";

    private static readonly byte[] Socks4AcceptReply = [0x00, 0x5A, 0x00, 0x00, 0x7F, 0x00, 0x00, 0x01];

    [Fact]
    public void IpOverUsbTransfer_PackHandshakeRequest_MatchesFixedReferenceVector()
    {
        var payload = new byte[36];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)index;
        }

        var raw = IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(7, 0, payload)]);

        var expected = Convert.FromHexString(
            "3600000048B2818B002D0000000700000000000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F20212223");
        Assert.Equal(expected, raw);
    }

    [Fact]
    public void IpOverUsbTransfer_PackMultipleCommands_PacksHeaderAndCommandsBackToBack()
    {
        var raw = IpOverUsbTransfer.PackTransfer(0x2A,
        [
            new IpOverUsbCommand(1, HostStreamOne, []),
            new IpOverUsbCommand(2, HostStreamOne, [0x10, 0x20, 0x30]),
            new IpOverUsbCommand(6, 0x2A, []),
        ]);

        var expected = Convert.FromHexString(
            "27000000385A6E522A0900000001010000800C000000020100008010203009000000062A000000");
        Assert.Equal(expected, raw);
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackMultipleCommands_ReturnsSequenceTagsAndPayloads()
    {
        var raw = Convert.FromHexString(
            "27000000385A6E522A0900000001010000800C000000020100008010203009000000062A000000");

        var frame = IpOverUsbTransfer.UnpackTransfer(raw);

        Assert.Equal((byte)0x2A, frame.Sequence);
        Assert.Equal(3, frame.Commands.Length);
        Assert.Equal((byte)1, frame.Commands[0].Command);
        Assert.Equal(HostStreamOne, frame.Commands[0].Tag);
        Assert.Empty(frame.Commands[0].Payload);
        Assert.Equal((byte)2, frame.Commands[1].Command);
        Assert.Equal(HostStreamOne, frame.Commands[1].Tag);
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, frame.Commands[1].Payload);
        Assert.Equal((byte)6, frame.Commands[2].Command);
        Assert.Equal(0x2Au, frame.Commands[2].Tag);
        Assert.Empty(frame.Commands[2].Payload);
    }

    [Fact]
    public void IpOverUsbTransfer_LengthMultipleOf512_AppendsSingleZeroPadByte()
    {
        var payload = new byte[494];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index % 251);
        }

        var raw = IpOverUsbTransfer.PackTransfer(5, [new IpOverUsbCommand(2, HostStreamOne, payload)]);

        Assert.Equal(513, raw.Length);
        Assert.Equal(512u, BinaryPrimitives.ReadUInt32LittleEndian(raw));
        Assert.Equal(0x9A867FDCu, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)));
        Assert.Equal((byte)0, raw[512]);
        var frame = IpOverUsbTransfer.UnpackTransfer(raw);
        Assert.Equal((byte)5, frame.Sequence);
        Assert.Equal(payload, Assert.Single(frame.Commands).Payload);
    }

    [Fact]
    public void IpOverUsbTransfer_LengthOneBelowMultiple_DoesNotAppendPadByte()
    {
        var payload = new byte[493];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index % 251);
        }

        var raw = IpOverUsbTransfer.PackTransfer(5, [new IpOverUsbCommand(2, HostStreamOne, payload)]);

        Assert.Equal(511, raw.Length);
        Assert.Equal(511u, BinaryPrimitives.ReadUInt32LittleEndian(raw));
        Assert.Equal(0xBE2DC7DEu, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)));
        Assert.Equal(payload, Assert.Single(IpOverUsbTransfer.UnpackTransfer(raw).Commands).Payload);
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackWithCorruptedPayloadOrIncludedCrcField_RejectsBadCrc()
    {
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var valid = IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(2, HostStreamOne, payload)]);

        var corrupted = valid.ToArray();
        corrupted[20] ^= 0x01;
        var failure = Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(corrupted));
        Assert.Contains("CRC", failure.Message, StringComparison.Ordinal);

        var wrongRule = valid.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(wrongRule.AsSpan(4), Crc32Ieee.Compute(wrongRule));
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(wrongRule));
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackTruncatedTrailingOrBadPad_ThrowsInvalidDataException()
    {
        var paddedPayload = new byte[494];
        var padded = IpOverUsbTransfer.PackTransfer(5, [new IpOverUsbCommand(2, HostStreamOne, paddedPayload)]);
        Assert.Equal(513, padded.Length);

        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(padded.AsSpan(0, 512)));

        var nonzeroPad = padded.ToArray();
        nonzeroPad[512] = 0x01;
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(nonzeroPad));

        byte[] trailing = [.. padded, 0x00];
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(trailing));

        var shortTransfer = IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(7, 0, new byte[36])]);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(shortTransfer.AsSpan(0, shortTransfer.Length - 1)));
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackMalformedHeaderLengths_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(new byte[8]));

        var belowHeader = new byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(belowHeader, 8);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(belowHeader));

        var aboveLimit = new byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(aboveLimit, (uint)IpOverUsbConstants.MaxTransferLength + 1);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(aboveLimit));
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackCommandLengthBoundaries_ThrowsInvalidDataException()
    {
        var truncatedHeaderBody = new byte[5];
        var truncatedHeader = BuildTransferWithValidCrc(9 + truncatedHeaderBody.Length, truncatedHeaderBody);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(truncatedHeader));

        var belowCommandHeaderBody = new byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(belowCommandHeaderBody, 8);
        var belowCommandHeader = BuildTransferWithValidCrc(9 + belowCommandHeaderBody.Length, belowCommandHeaderBody);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(belowCommandHeader));

        var crossingBody = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(crossingBody, 13);
        crossingBody[4] = 2;
        var crossing = BuildTransferWithValidCrc(9 + crossingBody.Length, crossingBody);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(crossing));
    }

    [Fact]
    public void IpOverUsbTransfer_PackInvalidArguments_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => IpOverUsbTransfer.PackTransfer(0, null!));
        Assert.Throws<ArgumentException>(() => IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(1, 0, null!)]));

        var oversized = new byte[IpOverUsbConstants.MaxCommandPayloadLength + 1];
        Assert.Throws<ArgumentException>(() => IpOverUsbTransfer.PackTransfer(1, [new IpOverUsbCommand(2, 1, oversized)]));
    }

    [Fact]
    public void IpOverUsbHandshake_DefaultPayload_MatchesDocumentedLayout()
    {
        var partnerGuid = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var handshake = IpOverUsbHandshake.CreateDefault(partnerGuid);

        var payload = handshake.ToPayload();

        var expected = Convert.FromHexString(
            "33221100554477668899AABBCCDDEEFF0100000004000000FFFF000010000000803E0000");
        Assert.Equal(36, payload.Length);
        Assert.Equal(expected, payload);
        Assert.Equal(handshake, IpOverUsbHandshake.Parse(payload));
    }

    [Fact]
    public void IpOverUsbHandshake_ParseWrongLength_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => IpOverUsbHandshake.Parse(new byte[35]));
        Assert.Throws<InvalidDataException>(() => IpOverUsbHandshake.Parse(new byte[37]));
        Assert.Throws<InvalidDataException>(() => IpOverUsbHandshake.Parse([]));
    }

    [Theory]
    [InlineData(16000u, 65535u, 16000)]
    [InlineData(20000u, 65535u, 16000)]
    [InlineData(16000u, 1000u, 982)]
    [InlineData(8000u, 1000u, 982)]
    [InlineData(1000u, 100u, 82)]
    [InlineData(20000u, 70000u, 16000)]
    [InlineData(1000u, 65535u, 1000)]
    public void IpOverUsbHandshake_ComputeConnectionBufferSize_AppliesDocumentedFormula(
        uint connectionBufferSize, uint partnerTransferBufferSize, int expected)
    {
        var handshake = IpOverUsbHandshake.CreateDefault(Guid.NewGuid()) with
        {
            ConnectionBufferSize = connectionBufferSize,
            PartnerTransferBufferSize = partnerTransferBufferSize,
        };

        Assert.Equal(expected, handshake.ComputeConnectionBufferSize());
    }

    [Fact]
    public void IpOverUsbHandshake_ComputeConnectionBufferSizeWithoutRoom_ThrowsInvalidDataException()
    {
        var exactOverhead = IpOverUsbHandshake.CreateDefault(Guid.NewGuid()) with
        {
            PartnerTransferBufferSize = IpOverUsbConstants.TransferCommandOverhead,
        };
        Assert.Throws<InvalidDataException>(() => exactOverhead.ComputeConnectionBufferSize());

        var zeroConnection = IpOverUsbHandshake.CreateDefault(Guid.NewGuid()) with
        {
            ConnectionBufferSize = 0,
        };
        Assert.Throws<InvalidDataException>(() => zeroConnection.ComputeConnectionBufferSize());
    }

    [Fact]
    public void IpOverUsbConstants_FlipStreamId_TogglesBit31()
    {
        Assert.Equal(0x80000001u, IpOverUsbConstants.FlipStreamId(0x00000001u));
        Assert.Equal(0x00000001u, IpOverUsbConstants.FlipStreamId(0x80000001u));
        Assert.Equal(0u, IpOverUsbConstants.FlipStreamId(0x80000000u));
    }

    [Fact]
    public void SirepProtocol_BuildEciRequest_MatchesDocumentedFrame()
    {
        var body = SirepProtocol.BuildEciBody("wpdeploy");

        var packet = SirepProtocol.BuildPacket(SirepProtocol.RequestKind, SirepProtocol.EciOperation, 1, body);

        var expected = Convert.FromHexString(
            "5372703026000000527173744563693001000000770070006400650070006C006F0079000000");
        Assert.Equal(expected, packet);
        var parsed = SirepProtocol.ParsePacket(packet);
        Assert.Equal("Rqst", parsed.Kind);
        Assert.Equal("Eci0", parsed.Operation);
        Assert.Equal(1u, parsed.TransactionId);
        Assert.Equal(body, parsed.Payload);
    }

    [Fact]
    public void SirepProtocol_ParsePacketMalformedInput_ThrowsInvalidDataException()
    {
        var packet = SirepProtocol.BuildPacket("Rqst", "Eci0", 1, SirepProtocol.BuildEciBody("wpdeploy"));

        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(new byte[19]));

        var badMagic = packet.ToArray();
        badMagic[0] = 0x00;
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(badMagic));

        var lengthBelowHeader = packet.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(lengthBelowHeader.AsSpan(4), 19);
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(lengthBelowHeader));

        var lengthAboveLimit = packet.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(lengthAboveLimit.AsSpan(4), (uint)SirepProtocol.MaxPacketLength + 1);
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(lengthAboveLimit));

        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(packet.AsSpan(0, packet.Length - 1)));

        byte[] trailing = [.. packet, 0x00];
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(trailing));

        var badKind = packet.ToArray();
        badKind[8] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParsePacket(badKind));
    }

    [Fact]
    public void SirepProtocol_BuildPacketInvalidKindOperationOrOversizeBody_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => SirepProtocol.BuildPacket("Bad!", "Eci0", 1, []));
        Assert.Throws<ArgumentException>(() => SirepProtocol.BuildPacket("Rqst", "Eci", 1, []));
        Assert.Throws<ArgumentException>(() => SirepProtocol.BuildPacket("Rqst", "Eci\u00E90", 1, []));
        Assert.Throws<ArgumentException>(() => SirepProtocol.BuildPacket(
            "Rqst", "Eci0", 1, new byte[SirepProtocol.MaxBodyLength + 1]));
    }

    [Fact]
    public void SirepProtocol_WideStringOperations_EncodeUtf16LeWithTerminatingNul()
    {
        var path = @"C:\Data\SharedData\PhoneTools\11.0\CoreCon\bin\vsd_settings.txt";
        var pathBytes = Encoding.Unicode.GetBytes(path + "\0");

        Assert.Equal(Encoding.Unicode.GetBytes("wpdeploy\0"), SirepProtocol.EncodeWideString("wpdeploy"));
        Assert.Equal(Encoding.Unicode.GetBytes("wpdeploy\0"), SirepProtocol.BuildEciBody("wpdeploy"));
        Assert.Equal(pathBytes, SirepProtocol.BuildGfiBody(path));

        var gfl = SirepProtocol.BuildGflBody(path);
        Assert.Equal("Strt", Encoding.ASCII.GetString(gfl, 0, 4));
        Assert.Equal(pathBytes, gfl[4..]);
    }

    [Fact]
    public void SirepProtocol_ParseFileInfoReply_ReadsHResultAttributesAndSize()
    {
        var payload = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 0x20);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), 0x12345678);

        var info = SirepProtocol.ParseFileInfoReply(payload);

        Assert.Equal(0x20u, info.Attributes);
        Assert.Equal(0x12345678u, info.Size);

        BinaryPrimitives.WriteInt32LittleEndian(payload, unchecked((int)0x80070005));
        var failure = Assert.Throws<SirepException>(() => SirepProtocol.ParseFileInfoReply(payload));
        Assert.Equal("Gfi0", failure.Operation);
        Assert.Equal(unchecked((int)0x80070005), failure.HResult);
        Assert.Contains("Gfi0", failure.Message, StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParseFileInfoReply(new byte[39]));
    }

    [Fact]
    public void SirepProtocol_BuildPutFileBodies_FollowsFirstChunkMiddleChunkAndLastRules()
    {
        var path = @"C:\Data\a.txt";
        var pathBytes = Encoding.Unicode.GetBytes(path + "\0");
        var firstRoom = SirepProtocol.FirstPutPathAndDataBudget - pathBytes.Length;
        var dataLength = firstRoom + (SirepProtocol.PutDataChunkSize * 2) + 5;
        var data = new byte[dataLength];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 13) + 7);
        }

        var bodies = SirepProtocol.BuildPutFileBodies(path, data, overwrite: true);

        Assert.Equal(4, bodies.Count);
        var first = bodies[0];
        Assert.Equal("Frst", Encoding.ASCII.GetString(first, 0, 4));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(4)));
        Assert.Equal(pathBytes, first[8..(8 + pathBytes.Length)]);
        Assert.Equal(data[..firstRoom], first[(8 + pathBytes.Length)..]);
        Assert.Equal(SirepProtocol.MaxBodyLength, first.Length);
        for (var index = 1; index <= 2; index++)
        {
            var middle = bodies[index];
            Assert.Equal("Mddl", Encoding.ASCII.GetString(middle, 0, 4));
            Assert.Equal(SirepProtocol.PutDataChunkSize + 4, middle.Length);
            var expectedChunk = data.AsSpan(firstRoom + ((index - 1) * SirepProtocol.PutDataChunkSize), SirepProtocol.PutDataChunkSize).ToArray();
            Assert.Equal(expectedChunk, middle[4..]);
        }

        var last = bodies[3];
        Assert.Equal("Last", Encoding.ASCII.GetString(last, 0, 4));
        Assert.Equal(5, last.Length - 4);
        Assert.Equal(data[^5..], last[4..]);
        Assert.All(bodies, body => Assert.True(
            SirepProtocol.BuildPacket("Rqst", "Pfl0", 7, body).Length <= SirepProtocol.MaxPacketLength));
        Assert.Equal(SirepProtocol.MaxPacketLength, SirepProtocol.BuildPacket("Rqst", "Pfl0", 7, first).Length);
        Assert.Equal(SirepProtocol.MaxPacketLength, SirepProtocol.BuildPacket("Rqst", "Pfl0", 7, bodies[1]).Length);
        Assert.Equal(SirepProtocol.MaxPacketLength, SirepProtocol.BuildPacket("Rqst", "Pfl0", 7, bodies[2]).Length);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(bodies[0].AsSpan(4)));
    }

    [Fact]
    public void SirepProtocol_BuildPutFileBodies_EvenlyDivisibleDataEndsWithEmptyLastBody()
    {
        var path = @"C:\Data\b.txt";
        var pathBytes = Encoding.Unicode.GetBytes(path + "\0");
        var firstRoom = SirepProtocol.FirstPutPathAndDataBudget - pathBytes.Length;
        var data = new byte[firstRoom + SirepProtocol.PutDataChunkSize];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)index;
        }

        var bodies = SirepProtocol.BuildPutFileBodies(path, data, overwrite: false);

        Assert.Equal(3, bodies.Count);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bodies[0].AsSpan(4)));
        Assert.Equal("Mddl", Encoding.ASCII.GetString(bodies[1], 0, 4));
        Assert.Equal(SirepProtocol.PutDataChunkSize + 4, bodies[1].Length);
        Assert.Equal("Last", Encoding.ASCII.GetString(bodies[2], 0, 4));
        Assert.Equal(4, bodies[2].Length);
    }

    [Fact]
    public void SirepProtocol_BuildPutFileBodies_EmptyDataStillSendsFirstAndLastBodies()
    {
        var path = @"C:\Data\c.txt";
        var pathBytes = Encoding.Unicode.GetBytes(path + "\0");

        var bodies = SirepProtocol.BuildPutFileBodies(path, []);

        Assert.Equal(2, bodies.Count);
        Assert.Equal("Frst", Encoding.ASCII.GetString(bodies[0], 0, 4));
        Assert.Equal(8 + pathBytes.Length, bodies[0].Length);
        Assert.Equal("Last", Encoding.ASCII.GetString(bodies[1], 0, 4));
        Assert.Equal(4, bodies[1].Length);
    }

    [Fact]
    public void SirepProtocol_BuildPutFileBodies_PathTooLong_ThrowsArgumentException()
    {
        var tooLongPath = new string('a', SirepProtocol.FirstPutPathAndDataBudget + 1);
        Assert.Throws<ArgumentException>(() => SirepProtocol.BuildPutFileBodies(tooLongPath, []));
    }

    [Fact]
    public void SirepProtocol_ParseGetFileReply_ClassifiesDataLastAndStatusPayloads()
    {
        var dataPayload = BuildMarkerPayload("Dton", [0x01, 0x02, 0x03]);
        var dton = SirepProtocol.ParseGetFileReply(dataPayload);
        Assert.Equal(SirepFileChunkKind.Data, dton.Kind);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, dton.Data);

        var lastPayload = new byte[10];
        Encoding.ASCII.GetBytes("Last").CopyTo(lastPayload, 0);
        lastPayload[8] = 0xAA;
        lastPayload[9] = 0xBB;
        var last = SirepProtocol.ParseGetFileReply(lastPayload);
        Assert.Equal(SirepFileChunkKind.Last, last.Kind);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, last.Data);

        var complete = SirepProtocol.ParseGetFileReply(new byte[4]);
        Assert.Equal(SirepFileChunkKind.Complete, complete.Kind);
        Assert.Empty(complete.Data);

        var failed = new byte[8];
        Encoding.ASCII.GetBytes("Last").CopyTo(failed, 0);
        BinaryPrimitives.WriteInt32LittleEndian(failed.AsSpan(4), unchecked((int)0x80070002));
        var failure = Assert.Throws<SirepException>(() => SirepProtocol.ParseGetFileReply(failed));
        Assert.Equal("Gfl0", failure.Operation);
        Assert.Equal(unchecked((int)0x80070002), failure.HResult);

        var statusFailure = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(statusFailure, -1);
        var statusException = Assert.Throws<SirepException>(() => SirepProtocol.ParseGetFileReply(statusFailure));
        Assert.Equal(-1, statusException.HResult);
    }

    [Fact]
    public void SirepProtocol_ParseGetFileReplyShortPayloads_ThrowInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParseGetFileReply([]));
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParseGetFileReply(new byte[] { 0x01, 0x02 }));
        Assert.Throws<InvalidDataException>(() => SirepProtocol.ParseGetFileReply(BuildMarkerPayload("Last", [])));
    }

    [Fact]
    public void SirepProtocol_BuildSprBody_WritesFlagsThenWideExecutableAndArguments()
    {
        var executable = @"C:\Data\SharedData\PhoneTools\11.0\CoreCon\bin\ConManClient3.exe";
        var arguments = @"/transport:C:\x\tcpconnectiona3.dll";
        var expected = Concat(
            [0x10, 0x00, 0x00, 0x00],
            Encoding.Unicode.GetBytes(executable + "\0"),
            Encoding.Unicode.GetBytes(arguments + "\0"));

        Assert.Equal(expected, SirepProtocol.BuildSprBody(executable, arguments));
        Assert.Equal(expected, SirepProtocol.BuildSprBody(executable, arguments, 0x10));
    }

    [Fact]
    public void SirepProtocol_ValidateEciReply_RejectsNegativeHResultAndShortPayload()
    {
        SirepProtocol.ValidateEciReply(new byte[32]);

        var failed = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(failed, -9);
        var failure = Assert.Throws<SirepException>(() => SirepProtocol.ValidateEciReply(failed));
        Assert.Equal("Eci0", failure.Operation);
        Assert.Equal(-9, failure.HResult);

        Assert.Throws<InvalidDataException>(() => SirepProtocol.ValidateEciReply(new byte[3]));
    }

    [Fact]
    public async Task SirepClient_GetFileInfo_ExchangesRequestAndParsesReply()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var payload = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), 0x1000);
        var response = SirepProtocol.BuildPacket("Rspn", "Gfi0", 1, payload);
        var stream = new ScriptedDuplexStream(response, maxReadChunk: 7);
        var client = new SirepClient(stream, timeoutMs: 2000);

        var info = await client.GetFileInfoAsync(@"C:\Data\file.bin", cancellationToken);

        Assert.Equal(0x1234u, info.Attributes);
        Assert.Equal(0x1000u, info.Size);
        Assert.Equal(
            SirepProtocol.BuildPacket("Rqst", "Gfi0", 1, SirepProtocol.BuildGfiBody(@"C:\Data\file.bin")),
            stream.Written);
    }

    [Fact]
    public async Task SirepClient_GetFile_DownloadsChunksUntilLastReply()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = SirepProtocol.BuildPacket("Rspn", "Gfl0", 1, BuildMarkerPayload("Dton", [1, 2, 3]));
        var second = SirepProtocol.BuildPacket("Rspn", "Gfl0", 1, BuildMarkerPayload("Dton", [4, 5]));
        var lastPayload = new byte[10];
        Encoding.ASCII.GetBytes("Last").CopyTo(lastPayload, 0);
        lastPayload[8] = 6;
        lastPayload[9] = 7;
        var last = SirepProtocol.BuildPacket("Rspn", "Gfl0", 1, lastPayload);
        var stream = new ScriptedDuplexStream(Concat(first, second, last), maxReadChunk: 5);
        var client = new SirepClient(stream, timeoutMs: 2000);

        var data = await client.GetFileAsync(@"C:\Data\out.bin", cancellationToken);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, data);
        Assert.Equal(
            SirepProtocol.BuildPacket("Rqst", "Gfl0", 1, SirepProtocol.BuildGflBody(@"C:\Data\out.bin")),
            stream.Written);
    }

    [Fact]
    public async Task SirepClient_PutFile_SendsAllPfl0BodiesWithOneTransactionThenReadsStatus()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = @"C:\Data\upload.bin";
        var data = new byte[64];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)index;
        }

        var bodies = SirepProtocol.BuildPutFileBodies(path, data, overwrite: false);
        var expected = new List<byte[]>();
        foreach (var body in bodies)
        {
            expected.Add(SirepProtocol.BuildPacket("Rqst", "Pfl0", 1, body));
        }

        var response = SirepProtocol.BuildPacket("Rspn", "Pfl0", 1, new byte[4]);
        var stream = new ScriptedDuplexStream(response, maxReadChunk: 4);
        var client = new SirepClient(stream, timeoutMs: 2000);

        await client.PutFileAsync(path, data, overwrite: false, cancellationToken);

        Assert.Equal(Concat([.. expected]), stream.Written);
    }

    [Fact]
    public async Task SirepClient_OperationFailures_ThrowSirepExceptionWithOperationAndHResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failedPayload = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(failedPayload, unchecked((int)0x80070005));
        var putStream = new ScriptedDuplexStream(
            SirepProtocol.BuildPacket("Rspn", "Pfl0", 1, failedPayload));
        var putClient = new SirepClient(putStream, timeoutMs: 2000);
        var putFailure = await Assert.ThrowsAsync<SirepException>(() =>
            putClient.PutFileAsync(@"C:\Data\x.bin", new byte[] { 1 }, true, cancellationToken));
        Assert.Equal("Pfl0", putFailure.Operation);
        Assert.Equal(unchecked((int)0x80070005), putFailure.HResult);

        var eciStream = new ScriptedDuplexStream(
            SirepProtocol.BuildPacket("Rspn", "Eci0", 1, failedPayload));
        var eciClient = new SirepClient(eciStream, timeoutMs: 2000);
        var eciFailure = await Assert.ThrowsAsync<SirepException>(() =>
            eciClient.ConnectAsync("client", cancellationToken));
        Assert.Equal("Eci0", eciFailure.Operation);
        Assert.Equal(unchecked((int)0x80070005), eciFailure.HResult);

        var launchStream = new ScriptedDuplexStream(
            SirepProtocol.BuildPacket("Rspn", "Spr0", 1, failedPayload));
        var launchClient = new SirepClient(launchStream, timeoutMs: 2000);
        var launchFailure = await Assert.ThrowsAsync<SirepException>(() =>
            launchClient.LaunchAsync(@"C:\Data\a.exe", "", cancellationToken));
        Assert.Equal("Spr0", launchFailure.Operation);
    }

    [Fact]
    public async Task SirepClient_ConnectAndLaunch_BuildExpectedRequests()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectStream = new ScriptedDuplexStream(
            SirepProtocol.BuildPacket("Rspn", "Eci0", 1, new byte[32]));
        var connectClient = new SirepClient(connectStream, timeoutMs: 2000);
        await connectClient.ConnectAsync("wpdeploy", cancellationToken);
        Assert.Equal(
            SirepProtocol.BuildPacket("Rqst", "Eci0", 1, SirepProtocol.BuildEciBody("wpdeploy")),
            connectStream.Written);

        var launchStream = new ScriptedDuplexStream(SirepProtocol.BuildPacket("Rspn", "Spr0", 1, new byte[4]));
        var launchClient = new SirepClient(launchStream, timeoutMs: 2000);
        await launchClient.LaunchAsync(@"C:\Data\app.exe", "--flag", cancellationToken);
        Assert.Equal(
            SirepProtocol.BuildPacket("Rqst", "Spr0", 1, SirepProtocol.BuildSprBody(@"C:\Data\app.exe", "--flag")),
            launchStream.Written);
    }

    [Fact]
    public async Task SirepClient_RequestTimeout_MapsToTimeoutException()
    {
        var stream = new HangingReadStream();
        var client = new SirepClient(stream, timeoutMs: 100);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            client.ConnectAsync("wpdeploy", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CoreConProtocol_BuildMessage_WritesDocumentedHeaderLayout()
    {
        var empty = CoreConProtocol.BuildMessage(CoreConProtocol.GetSystemInfoCommand, []);
        var expectedEmpty = new byte[28];
        expectedEmpty[0] = 0xFF;
        expectedEmpty[1] = 0x56;
        expectedEmpty[2] = 0x53;
        expectedEmpty[3] = 0x44;
        expectedEmpty[4] = 0x01;
        Assert.Equal(expectedEmpty, empty);
        Assert.Equal(empty, CoreConProtocol.BuildGetSystemInfoMessage());

        var body = new byte[] { 0xAA, 0xBB, 0xCC };
        var message = CoreConProtocol.BuildMessage(22, body, unchecked((int)0x80070005));
        Assert.Equal(31, message.Length);
        Assert.Equal(0x445356FFu, BinaryPrimitives.ReadUInt32LittleEndian(message));
        Assert.Equal(22u, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(12)));
        Assert.Equal(unchecked((int)0x80070005), BinaryPrimitives.ReadInt32LittleEndian(message.AsSpan(16)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(20)));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(24)));
        Assert.Equal(body, message[28..]);
    }

    [Fact]
    public void CoreConProtocol_ParseHeader_RejectsShortOrBadMagicAndReadsFields()
    {
        var message = CoreConProtocol.BuildMessage(25, new byte[] { 1 }, unchecked((int)0x80004005));
        var header = CoreConProtocol.ParseHeader(message);
        Assert.Equal(new CoreConHeader(25, unchecked((int)0x80004005), 1), header);

        var badMagic = message.ToArray();
        badMagic[0] = 0x00;
        Assert.Throws<InvalidDataException>(() => CoreConProtocol.ParseHeader(badMagic));
        Assert.Throws<InvalidDataException>(() => CoreConProtocol.ParseHeader(new byte[27]));
    }

    [Fact]
    public void CoreConProtocol_ParseReply_ResolvesBodyLengthAndRejectsTruncatedOrTrailingBytes()
    {
        var body = new byte[] { 1, 2, 3, 4 };
        var bodyLengthReply = CoreConProtocol.BuildMessage(1, body);
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32LittleEndian(bodyLengthReply.AsSpan(24)));
        var parsed = CoreConProtocol.ParseReply(bodyLengthReply);
        Assert.Equal(1u, parsed.Header.Command);
        Assert.Equal(body, parsed.Body);

        var totalLengthReply = bodyLengthReply.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(totalLengthReply.AsSpan(24), (uint)(CoreConProtocol.HeaderLength + body.Length));
        Assert.Equal(body, CoreConProtocol.ParseReply(totalLengthReply).Body);

        Assert.Throws<InvalidDataException>(() =>
            CoreConProtocol.ParseReply(bodyLengthReply.AsSpan(0, bodyLengthReply.Length - 1)));
        byte[] trailing = [.. bodyLengthReply, 0x00];
        Assert.Throws<InvalidDataException>(() => CoreConProtocol.ParseReply(trailing));

        var emptyWithTotal = CoreConProtocol.BuildMessage(1, []);
        BinaryPrimitives.WriteUInt32LittleEndian(emptyWithTotal.AsSpan(24), (uint)CoreConProtocol.HeaderLength);
        Assert.Empty(CoreConProtocol.ParseReply(emptyWithTotal).Body);
    }

    [Fact]
    public void CoreConProtocol_ParseSystemInfoReply_ReadsMajorMinorBuildAndArchitecture()
    {
        var body = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(body, 10);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), 15137);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12), 0x1234);

        var info = CoreConProtocol.ParseSystemInfoReply(body);

        Assert.Equal(new CoreConSystemInfo(10, 0, 15137, 0x1234), info);
        Assert.Throws<InvalidDataException>(() => CoreConProtocol.ParseSystemInfoReply(new byte[15]));
    }

    [Fact]
    public void CoreConProtocol_BuildInstallPayload_MatchesReferenceGuidFlagsTypeAndPathLayout()
    {
        var productId = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var instanceId = new Guid("10213243-5465-7687-98a9-bacbdcedfe0f");
        var pathBytes = Encoding.Unicode.GetBytes(InstallationPath + "\0");
        var productBytes = Convert.FromHexString("33221100554477668899AABBCCDDEEFF");
        var instanceBytes = Convert.FromHexString("433221106554877698A9BACBDCEDFE0F");

        var payload = CoreConProtocol.BuildInstallPayload(productId, instanceId, InstallationPath);

        Assert.Equal(44 + pathBytes.Length, payload.Length);
        Assert.Equal(productBytes, payload[..16]);
        Assert.Equal(instanceBytes, payload[16..32]);
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(32)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(36)));
        Assert.Equal((uint)pathBytes.Length, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(40)));
        Assert.Equal(pathBytes, payload[44..]);
    }

    [Fact]
    public void CoreConProtocol_BuildXapInstallPayload_UsesProductGuidAsInstanceAndSideloadDefaults()
    {
        var productId = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var payload = CoreConProtocol.BuildXapInstallPayload(productId, InstallationPath);

        Assert.Equal(payload[..16], payload[16..32]);
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(32)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(36)));

        var custom = CoreConProtocol.BuildXapInstallPayload(productId, InstallationPath, 0x40);
        Assert.Equal(0x40u, BinaryPrimitives.ReadUInt32LittleEndian(custom.AsSpan(32)));
        Assert.Throws<ArgumentNullException>(() => CoreConProtocol.BuildInstallPayload(productId, productId, null!));
    }

    [Fact]
    public void CoreConProtocol_BuildXapInstallMessage_SelectsInstallOrUpdateCommand()
    {
        var productId = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var payload = CoreConProtocol.BuildXapInstallPayload(productId, InstallationPath);

        var install = CoreConProtocol.BuildXapInstallMessage(productId, InstallationPath, update: false);
        var update = CoreConProtocol.BuildXapInstallMessage(productId, InstallationPath, update: true);

        Assert.Equal(22u, CoreConProtocol.InstallCommand);
        Assert.Equal(25u, CoreConProtocol.UpdateCommand);
        Assert.Equal(0x20u, CoreConProtocol.SideloadFlag);
        Assert.Equal(0u, CoreConProtocol.XapPackageType);
        Assert.Equal(6791, CoreConProtocol.DefaultPort);
        Assert.Equal(22u, BinaryPrimitives.ReadUInt32LittleEndian(install.AsSpan(4)));
        Assert.Equal(25u, BinaryPrimitives.ReadUInt32LittleEndian(update.AsSpan(4)));
        Assert.Equal(payload, install[28..]);
        Assert.Equal(payload, update[28..]);
        Assert.Equal((uint)payload.Length, BinaryPrimitives.ReadUInt32LittleEndian(install.AsSpan(24)));
        Assert.Equal((uint)payload.Length, BinaryPrimitives.ReadUInt32LittleEndian(update.AsSpan(24)));
    }

    [Fact]
    public void CoreConProtocol_ThrowIfFailed_ThrowsOnlyOnNegativeHResult()
    {
        CoreConProtocol.ThrowIfFailed(CoreConProtocol.InstallCommand, 0);
        CoreConProtocol.ThrowIfFailed(CoreConProtocol.InstallCommand, 5);

        var failure = Assert.Throws<CoreConException>(() =>
            CoreConProtocol.ThrowIfFailed(CoreConProtocol.InstallCommand, unchecked((int)0x80070005)));
        Assert.Equal(22u, failure.Command);
        Assert.Equal(unchecked((int)0x80070005), failure.HResult);
        Assert.Contains("0x80070005", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CoreConProtocol_HandshakeHelpers_EncodeTransportAndClientHandshakes()
    {
        Assert.Equal(new byte[] { 0x42, 0x00, 0x00, 0x00, 0x00 }, CoreConProtocol.BuildTransportHandshake(0x42));
        Assert.Equal(new byte[] { 0x01 }, CoreConProtocol.BuildClientHandshakeReply(0x01));
        Assert.Throws<InvalidDataException>(() => CoreConProtocol.BuildClientHandshakeReply(0x02));
    }

    [Fact]
    public async Task IpOverUsbSession_Start_RepliesToPhoneHandshakeAndNegotiatesConnectionBufferSize()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var phoneGuid = new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0");
        using var fake = CreatePhoneFake();
        fake.Enqueue(new byte[] { 1, 2, 3, 4, 5 });
        fake.Enqueue(BuildPhoneHandshakeTransfer(phoneGuid, connectionBufferSize: 12000, partnerTransferBufferSize: 1000));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);

        await session.StartAsync(cancellationToken);

        Assert.Equal(982, session.ConnectionBufferSize);
        var frames = await fake.WaitForFramesAsync(
            list => list.Any(frame => frame.Sequence == 0 && frame.Commands.Any(command => command.Command == 7 && command.Tag == 1)),
            cancellationToken);
        var reply = frames.SelectMany(frame => frame.Commands)
            .Single(command => command.Command == 7 && command.Tag == 1);
        var handshake = IpOverUsbHandshake.Parse(reply.Payload);
        Assert.Equal(1u, handshake.Version);
        Assert.Equal(4u, handshake.PartnerTransferBuffers);
        Assert.Equal(65535u, handshake.PartnerTransferBufferSize);
        Assert.Equal(16u, handshake.ConnectionBuffers);
        Assert.Equal(16000u, handshake.ConnectionBufferSize);
    }

    [Fact]
    public async Task IpOverUsbSession_StartWithoutHandshake_SendsRequestThenTimesOut()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = new FakeUsbDeviceSession(static (_, _) => false);
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 300);

        await Assert.ThrowsAsync<TimeoutException>(() => session.StartAsync(cancellationToken));

        var request = Assert.Single(fake.Frames);
        Assert.Equal((byte)0, request.Sequence);
        var command = Assert.Single(request.Commands);
        Assert.Equal(7, command.Command);
        Assert.Equal(0u, command.Tag);
        Assert.Equal(1u, IpOverUsbHandshake.Parse(command.Payload).Version);
    }

    [Fact]
    public async Task IpOverUsbSession_OpenStream_SendsOpenAndSocks4ConnectWithLoopbackAddress()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = CreatePhoneFake();
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);
        await session.StartAsync(cancellationToken);

        await using var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        var frames = await fake.WaitForFramesAsync(
            list => list.SelectMany(frame => frame.Commands)
                .Any(command => command.Command == IpOverUsbConstants.CmdDataDelivered && command.Tag == HostStreamOne),
            cancellationToken);
        var commands = frames.SelectMany(frame => frame.Commands).ToArray();
        var open = commands.Single(command => command.Command == IpOverUsbConstants.CmdOpenStream);
        Assert.Equal(HostStreamOne, open.Tag);
        Assert.Empty(open.Payload);
        var connect = commands.Single(command => command.Command == IpOverUsbConstants.CmdData && command.Payload.Length == 9);
        Assert.Equal(HostStreamOne, connect.Tag);
        Assert.Equal(new byte[] { 0x04, 0x01, 0x74, 0x79, 0x7F, 0x00, 0x00, 0x01, 0x00 }, connect.Payload);
        Assert.Contains(commands, command => command.Command == IpOverUsbConstants.CmdDataDelivered && command.Tag == HostStreamOne);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task IpOverUsbSession_ReceivedDataAndRemoteClose_FeedsStreamAcknowledgesAndEndsWrites()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = CreatePhoneFake();
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);
        await session.StartAsync(cancellationToken);
        await using var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        fake.Enqueue(IpOverUsbTransfer.PackTransfer(2,
            [new IpOverUsbCommand(IpOverUsbConstants.CmdData, PhoneStreamOne, [1, 2, 3, 4])]));
        var buffer = new byte[4];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer);

        await fake.WaitForFramesAsync(
            list => list.SelectMany(frame => frame.Commands)
                .Count(command => command.Command == IpOverUsbConstants.CmdDataDelivered && command.Tag == HostStreamOne) >= 2,
            cancellationToken);

        fake.Enqueue(IpOverUsbTransfer.PackTransfer(3,
            [new IpOverUsbCommand(IpOverUsbConstants.CmdWriterShutdown, PhoneStreamOne, [])]));
        var end = new byte[1];
        var read = await stream.ReadAsync(end, cancellationToken);
        Assert.Equal(0, read);
        Assert.Throws<IOException>(() => { _ = stream.WriteAsync(new byte[] { 9 }, cancellationToken); });
    }

    [Fact]
    public async Task IpOverUsbSession_StreamWrite_SplitsDataAtNegotiatedConnectionBufferSize()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = CreatePhoneFake();
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid(), connectionBufferSize: 12000, partnerTransferBufferSize: 1000));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);
        await session.StartAsync(cancellationToken);
        await using var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        var data = new byte[2000];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(index % 251);
        }

        await stream.WriteAsync(data, cancellationToken);

        Assert.Equal(982, session.ConnectionBufferSize);
        var payloads = fake.Frames.SelectMany(frame => frame.Commands)
            .Where(command => command.Command == IpOverUsbConstants.CmdData && command.Tag == HostStreamOne)
            .Select(command => command.Payload)
            .ToArray();
        Assert.Equal(4, payloads.Length);
        Assert.Equal(9, payloads[0].Length);
        Assert.Equal(982, payloads[1].Length);
        Assert.Equal(982, payloads[2].Length);
        Assert.Equal(36, payloads[3].Length);
        Assert.Equal(data, Concat(payloads[1..]));
    }

    [Fact]
    public async Task IpOverUsbStream_DisposeAsync_SendsReliableCloseCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = CreatePhoneFake();
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);
        await session.StartAsync(cancellationToken);
        var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        await stream.DisposeAsync();

        var close = fake.Frames.SelectMany(frame => frame.Commands)
            .Single(command => command.Command == IpOverUsbConstants.CmdCloseStream);
        Assert.Equal(HostStreamOne, close.Tag);
        var end = new byte[1];
        await Assert.ThrowsAsync<ObjectDisposedException>(() => stream.ReadAsync(end, cancellationToken).AsTask());
    }

    [Fact]
    public async Task IpOverUsbSession_Dispose_SendsCloseForOpenStreamsThenEndsThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = CreatePhoneFake();
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);
        await session.StartAsync(cancellationToken);
        var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        await session.DisposeAsync();

        var closes = fake.Frames.SelectMany(frame => frame.Commands)
            .Where(command => command.Command == IpOverUsbConstants.CmdCloseStream)
            .ToArray();
        var close = Assert.Single(closes);
        Assert.Equal(HostStreamOne, close.Tag);
        var end = new byte[1];
        Assert.Equal(0, await stream.ReadAsync(end, cancellationToken));

        await stream.DisposeAsync();
        Assert.Single(fake.Frames.SelectMany(frame => frame.Commands),
            command => command.Command == IpOverUsbConstants.CmdCloseStream);
    }

    [Fact]
    public async Task IpOverUsbSession_ReliableSendRetransmitsSameSequenceUntilAcknowledged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var openAttempts = 0;
        using var fake = new FakeUsbDeviceSession((frame, device) =>
        {
            if (frame.Sequence == 0)
            {
                return false;
            }

            foreach (var command in frame.Commands)
            {
                if (command.Command == IpOverUsbConstants.CmdOpenStream)
                {
                    return Interlocked.Increment(ref openAttempts) >= 3;
                }

                if (command.Command == IpOverUsbConstants.CmdData
                    && command.Payload.Length == 9
                    && command.Payload[0] == 0x04
                    && command.Payload[1] == 0x01)
                {
                    device.Enqueue(IpOverUsbTransfer.PackTransfer(1,
                    [
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, command.Tag ^ 0x80000000, Socks4AcceptReply),
                    ]));
                }
            }

            return true;
        });
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 1000);
        await session.StartAsync(cancellationToken);

        await using var stream = await session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken);

        Assert.Equal(3, Volatile.Read(ref openAttempts));
        var openFrames = fake.Frames
            .Where(frame => frame.Commands.Any(command => command.Command == IpOverUsbConstants.CmdOpenStream))
            .ToArray();
        Assert.Equal(3, openFrames.Length);
        Assert.All(openFrames, frame => Assert.Equal((byte)1, frame.Sequence));
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task IpOverUsbSession_ReliableSendWithoutAck_RetriesFiveTimesThenTimesOut()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fake = new FakeUsbDeviceSession(static (_, _) => false);
        fake.Enqueue(BuildPhoneHandshakeTransfer(Guid.NewGuid()));
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 500);
        await session.StartAsync(cancellationToken);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            session.OpenStreamAsync(29817, IPAddress.Loopback, cancellationToken));

        var openFrames = fake.Frames
            .Where(frame => frame.Commands.Any(command => command.Command == IpOverUsbConstants.CmdOpenStream))
            .ToArray();
        Assert.Equal(5, openFrames.Length);
        Assert.All(openFrames, frame => Assert.Equal((byte)1, frame.Sequence));
    }

    private static byte[] BuildTransferWithValidCrc(int declaredLength, ReadOnlySpan<byte> body)
    {
        var raw = new byte[declaredLength];
        BinaryPrimitives.WriteUInt32LittleEndian(raw, (uint)declaredLength);
        body.CopyTo(raw.AsSpan(IpOverUsbConstants.TransferHeaderSize));
        var crc = Crc32Ieee.Compute(raw);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4), crc);
        return raw;
    }

    private static byte[] BuildMarkerPayload(string marker, byte[] data)
    {
        var payload = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(marker).CopyTo(payload, 0);
        data.CopyTo(payload, 4);
        return payload;
    }

    private static byte[] BuildPhoneHandshakeTransfer(Guid phoneGuid, uint connectionBufferSize = 16000,
        uint partnerTransferBufferSize = 65535)
    {
        var handshake = IpOverUsbHandshake.CreateDefault(phoneGuid) with
        {
            ConnectionBufferSize = connectionBufferSize,
            PartnerTransferBufferSize = partnerTransferBufferSize,
        };
        return IpOverUsbTransfer.PackTransfer(0,
            [new IpOverUsbCommand(IpOverUsbConstants.CmdHandshake, IpOverUsbConstants.HandshakeTagRequest, handshake.ToPayload())]);
    }

    private static FakeUsbDeviceSession CreatePhoneFake()
    {
        return new FakeUsbDeviceSession(static (frame, device) =>
        {
            if (frame.Sequence == 0)
            {
                return false;
            }

            foreach (var command in frame.Commands)
            {
                if (command.Command == IpOverUsbConstants.CmdData
                    && command.Payload.Length == 9
                    && command.Payload[0] == 0x04
                    && command.Payload[1] == 0x01)
                {
                    device.Enqueue(IpOverUsbTransfer.PackTransfer(1,
                    [
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, command.Tag ^ 0x80000000, Socks4AcceptReply),
                    ]));
                }
            }

            return true;
        });
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var total = 0;
        foreach (var part in parts)
        {
            total += part.Length;
        }

        var result = new byte[total];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }

    private sealed class ScriptedDuplexStream : Stream
    {
        private readonly Lock _gate = new();
        private readonly byte[] _response;
        private readonly int _maxReadChunk;
        private readonly List<byte> _written = [];
        private int _responseOffset;

        public ScriptedDuplexStream(byte[] response, int maxReadChunk = int.MaxValue)
        {
            _response = response;
            _maxReadChunk = maxReadChunk;
        }

        public byte[] Written
        {
            get
            {
                lock (_gate)
                {
                    return [.. _written];
                }
            }
        }

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                var remaining = _response.Length - _responseOffset;
                if (remaining <= 0)
                {
                    return ValueTask.FromResult(0);
                }

                var count = Math.Min(Math.Min(buffer.Length, remaining), _maxReadChunk);
                _response.AsSpan(_responseOffset, count).CopyTo(buffer.Span);
                _responseOffset += count;
                return ValueTask.FromResult(count);
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                _written.AddRange(buffer.ToArray());
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class HangingReadStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }

    private sealed class FakeUsbDeviceSession : IUsbDeviceSession
    {
        private readonly Lock _gate = new();
        private readonly Channel<byte[]> _inbound = Channel.CreateUnbounded<byte[]>();
        private readonly List<IpOverUsbTransferFrame> _frames = [];
        private readonly Func<IpOverUsbTransferFrame, FakeUsbDeviceSession, bool> _handler;
        private readonly UsbDeviceInfo _deviceInfo = new() { VendorId = 0x045E, ProductId = 0xF0CA };
        private TaskCompletionSource _frameSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeUsbDeviceSession(Func<IpOverUsbTransferFrame, FakeUsbDeviceSession, bool>? handler = null)
        {
            _handler = handler ?? (static (_, _) => true);
        }

        public IReadOnlyList<IpOverUsbTransferFrame> Frames
        {
            get
            {
                lock (_gate)
                {
                    return [.. _frames];
                }
            }
        }

        public int DefaultTimeoutMs => 2000;

        public UsbDeviceInfo DeviceInfo => _deviceInfo;

        public byte EndpointIn => 0x84;

        public byte EndpointOut => 0x05;

        public bool ResetReenumeratesDevice => false;

        public void Enqueue(byte[] raw)
        {
            _ = _inbound.Writer.TryWrite(raw);
        }

        public async Task<IReadOnlyList<IpOverUsbTransferFrame>> WaitForFramesAsync(
            Func<IReadOnlyList<IpOverUsbTransferFrame>, bool> condition, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(2000);
            while (true)
            {
                Task signal;
                lock (_gate)
                {
                    if (condition(_frames))
                    {
                        return [.. _frames];
                    }

                    signal = _frameSignal.Task;
                }

                try
                {
                    await signal.WaitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("The fake USB device did not observe the expected frames within 2000 ms.");
                }
            }
        }

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
        {
            _ = length;
            return ReadCoreAsync(timeoutMs, cancellationToken);
        }

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
        {
            _ = timeoutMs;
            cancellationToken.ThrowIfCancellationRequested();
            var frame = IpOverUsbTransfer.UnpackTransfer(data.AsSpan(0, length));
            TaskCompletionSource signal;
            lock (_gate)
            {
                _frames.Add(frame);
                signal = _frameSignal;
                _frameSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            signal.TrySetResult();
            if (frame.Sequence != 0 && _handler(frame, this))
            {
                Enqueue(IpOverUsbTransfer.PackTransfer(0,
                    [new IpOverUsbCommand(IpOverUsbConstants.CmdAck, frame.Sequence, [])]));
            }

            return Task.FromResult((long)length);
        }

        public void Dispose()
        {
            _ = _inbound.Writer.TryComplete();
        }

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(Span<byte> buffer, int timeoutMs) => throw new NotSupportedException();

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long Write(byte[] data, int length) => throw new NotSupportedException();

        public long Write(byte[] data, int length, int timeoutMs) => throw new NotSupportedException();

        public long Write(byte[] data, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public void WriteZlp(int timeoutMs) => throw new NotSupportedException();

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting) => throw new NotSupportedException();

        public void SetConfiguration(byte configuration) => throw new NotSupportedException();

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void Reset()
        {
        }

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ResetAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        private async Task<byte[]> ReadCoreAsync(int timeoutMs, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);
            try
            {
                return await _inbound.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return [];
            }
        }
    }
}