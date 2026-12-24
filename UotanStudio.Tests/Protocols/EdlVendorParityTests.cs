using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Edl;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Locks the Firehose XML spellings the reference Qualcomm tools and bootstrap implementations send.
/// <para>锁定参考高通工具与引导实现所发送的 Firehose XML 拼写。</para>
/// </summary>
public sealed class EdlVendorParityTests
{
    private static byte[] Ack(bool rawMode = false) => Encoding.UTF8.GetBytes(rawMode
        ? "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<data>\n<response value=\"ACK\" rawmode=\"true\" />\n</data>\n"
        : "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<data>\n<response value=\"ACK\" />\n</data>\n");

    [Theory]
    [InlineData(false, "size_in_bytes")]
    [InlineData(true, "SizeInBytes")]
    public void BuildPeek_BothSizeSpellings_UseAddress64Attribute(bool uppercaseSize, string sizeAttribute)
    {
        var xml = FirehoseXmlBuilder.BuildPeek(4, "0x00780198", uppercaseSize);

        Assert.Contains($"<peek {sizeAttribute}=\"4\" address64=\"0x00780198\" />", xml, StringComparison.Ordinal);
        Assert.DoesNotContain(" address=\"", xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProgramAsync_NandManifestFields_EmitsNandAttributes()
    {
        var command = await ProgramCommandAsync(FirehoseStorageType.Nand, TestContext.Current.CancellationToken);

        Assert.Contains(" label=\"boot\"", command, StringComparison.Ordinal);
        Assert.Contains(" PAGES_PER_BLOCK=\"64\"", command, StringComparison.Ordinal);
        Assert.Contains(" last_sector=\"4095\"", command, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProgramAsync_Emmc_DoesNotEmitNandAttributes()
    {
        var command = await ProgramCommandAsync(FirehoseStorageType.Emmc, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(" label=\"boot\"", command, StringComparison.Ordinal);
        Assert.DoesNotContain("PAGES_PER_BLOCK", command, StringComparison.Ordinal);
        Assert.DoesNotContain("last_sector", command, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FirehoseStorageType.Nand, true)]
    [InlineData(FirehoseStorageType.Emmc, false)]
    public async Task EraseOwnedAsync_ManifestPagesPerBlock_IsEmittedOnlyOnNand(
        FirehoseStorageType storageType, bool expectsPagesPerBlock)
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Ack());
        using var firehose = new FirehoseProtocol(transport, new FirehoseConfiguration
        {
            StorageType = storageType,
            SectorSize = 4096,
            AutoDetectSectorSize = false
        });
        var response = await firehose.EraseOwnedAsync(new FirehoseSectorAddress(0, false), 1, 0,
            TestContext.Current.CancellationToken, pagesPerBlock: 64);

        Assert.True(response.IsAck);
        var command = Encoding.UTF8.GetString(transport.Writes[0]);
        Assert.Equal(expectsPagesPerBlock,
            command.Contains(" PAGES_PER_BLOCK=\"64\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadDebugDataAsync_ExecuteResponseWithExtraBody_ConsumesWholePacketAndReturnsPayload()
    {
        var transport = new ScriptedSaharaTransport();
        byte[] payload = [0xDE, 0xAD, 0xBE, 0xEF];
        transport.EnqueueRead(
            Hello(SaharaMode.Command),
            SaharaCommandWord(0x0B, 8),
            ExecuteResponse(0x06, (uint)payload.Length, paddingBytes: 8),
            payload);
        var sahara = new SaharaProtocol(transport);

        var mode = await sahara.EnterCommandModeAsync(TestContext.Current.CancellationToken);
        var data = await sahara.ReadDebugDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SaharaMode.Command, mode);
        Assert.Equal(payload, data);
    }

    [Fact]
    public async Task Handshake_IdentityExecuteResponseWithExtraBody_ConsumesWholePacketAndReadsIdentity()
    {
        const ulong serial = 0x1122334455667788UL;
        const ulong hardware = 0x0000000E00E60E01UL;
        const ulong sblVersion = 0x0A0B0C0D0E0F1011UL;
        byte[] hash = [1, 2, 3, 4];
        var transport = new ScriptedSaharaTransport();
        transport.EnqueueRead(
            Hello(SaharaMode.ImageTxPending),
            SaharaCommandWord(0x0B, 8),
            ExecuteResponse(0x01, 8, paddingBytes: 8),
            LittleEndian64(serial),
            ExecuteResponse(0x02, 8, paddingBytes: 4),
            LittleEndian64(hardware),
            ExecuteResponse(0x03, (uint)hash.Length),
            hash,
            ExecuteResponse(0x07, 8),
            LittleEndian64(sblVersion),
            Hello(SaharaMode.ImageTxPending),
            ReadData(0, 8),
            EndOfImage(0),
            DoneResponse(1));
        using var programmer = new MemoryStream(new byte[8]);
        var sahara = new SaharaProtocol(transport) { QueryIdentityBeforeUpload = true };

        var mode = await sahara.HandshakeAsync(programmer,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SaharaMode.ImageTxPending, mode);
        var identity = Assert.IsType<SaharaDeviceIdentity>(sahara.DeviceIdentity);
        Assert.Equal(serial, identity.SerialNumber);
        Assert.Equal(hardware, identity.HardwareId);
        Assert.Equal("01020304", identity.OemPublicKeyHashHex);
        Assert.Equal(sblVersion, identity.SblVersion);
        Assert.Equal(2u, identity.ProtocolVersion ?? 0u);
    }

    private static byte[] SaharaCommandWord(uint command, uint length)
    {
        var packet = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(packet, command);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), length);
        return packet;
    }

    private static byte[] Hello(SaharaMode mode)
    {
        var packet = SaharaCommandWord(0x01, 48);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16), 0x400);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(20), (uint)mode);
        return packet;
    }

    private static byte[] ExecuteResponse(uint command, uint dataLength, int paddingBytes = 0)
    {
        var packet = SaharaCommandWord(0x0E, (uint)(16 + paddingBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), command);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), dataLength);
        Array.Fill(packet, (byte)0xA5, 16, paddingBytes);
        return packet;
    }

    private static byte[] ReadData(uint offset, uint length)
    {
        var packet = SaharaCommandWord(0x03, 20);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), (uint)SaharaImageId.Firehose);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), offset);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16), length);
        return packet;
    }

    private static byte[] EndOfImage(uint status)
    {
        var packet = SaharaCommandWord(0x04, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), (uint)SaharaImageId.Firehose);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), status);
        return packet;
    }

    private static byte[] DoneResponse(uint status)
    {
        var packet = SaharaCommandWord(0x06, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), status);
        return packet;
    }

    private static byte[] LittleEndian64(ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }

    private static async Task<string> ProgramCommandAsync(FirehoseStorageType storageType,
        CancellationToken cancellationToken)
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Ack(rawMode: true), Ack());
        using var firehose = new FirehoseProtocol(transport, new FirehoseConfiguration
        {
            StorageType = storageType,
            SectorSize = 4096,
            AutoDetectSectorSize = false
        });
        using var payload = new MemoryStream(new byte[4096]);
        var response = await firehose.ProgramCoreAsync(payload, new FirehoseSectorAddress(0, false), 1,
            "boot.img", 0, cancellationToken, chunkProgress: null, label: "boot", pagesPerBlock: 64,
            lastSector: 4095);

        Assert.True(response.IsAck);
        return Encoding.UTF8.GetString(transport.Writes[0]);
    }
}