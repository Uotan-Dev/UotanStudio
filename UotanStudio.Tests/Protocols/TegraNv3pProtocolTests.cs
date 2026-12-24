using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class TegraNv3pProtocolTests
{
    [Theory]
    [InlineData(TegraNv3pCommand.GetPlatformInfo, 0x01u)]
    [InlineData(TegraNv3pCommand.GetBct, 0x02u)]
    [InlineData(TegraNv3pCommand.DownloadBct, 0x04u)]
    [InlineData(TegraNv3pCommand.DownloadBootloader, 0x06u)]
    [InlineData(TegraNv3pCommand.Status, 0x0au)]
    public void Nv3pCommand_WireValue_MatchesTheVendorHeader(TegraNv3pCommand command, uint expected)
    {
        Assert.Equal(expected, (uint)command);
    }

    [Theory]
    [InlineData(TegraNv3pPacketType.Command, 0x1u)]
    [InlineData(TegraNv3pPacketType.Data, 0x2u)]
    [InlineData(TegraNv3pPacketType.Encrypted, 0x3u)]
    [InlineData(TegraNv3pPacketType.Ack, 0x4u)]
    [InlineData(TegraNv3pPacketType.Nack, 0x5u)]
    public void Nv3pPacketType_WireValue_MatchesTheVendorHeader(TegraNv3pPacketType packetType, uint expected)
    {
        Assert.Equal(expected, (uint)packetType);
    }

    [Fact]
    public void PacketSizes_MatchTheVendorHeader()
    {
        Assert.Equal(12, TegraNv3pConstants.BasicPacketSize);
        Assert.Equal(8, TegraNv3pConstants.CommandPacketSize);
        Assert.Equal(4, TegraNv3pConstants.DataPacketSize);
        Assert.Equal(4, TegraNv3pConstants.EncryptedPacketSize);
        Assert.Equal(4, TegraNv3pConstants.FooterPacketSize);
        Assert.Equal(0, TegraNv3pConstants.AckPacketSize);
        Assert.Equal(4, TegraNv3pConstants.NackPacketSize);
        Assert.Equal(32, TegraNv3pConstants.StatusStringLength);
        Assert.Equal(1u, TegraNv3pConstants.ProtocolVersion);
    }

    [Fact]
    public void ComputeChecksum_SumOfBytes_IsTheByteWiseTotal()
    {
        var buffer = new byte[] { 0x01, 0x02, 0x03, 0xFF };

        var checksum = TegraNv3pConstants.ComputeChecksum(buffer);

        Assert.Equal(0x0000_0105u, checksum);
        Assert.Equal(0u, TegraNv3pConstants.ComputeChecksum(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void ComputeChecksum_HeaderPlusDeclaredChecksum_ReachesTheZeroTotalTheDeviceVerifies()
    {
        var body = new byte[] { 0x10, 0x20, 0x30 };
        var declared = TegraNv3pConstants.ComputeChecksum(body);
        var packet = new byte[body.Length + 4];
        body.CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(body.Length), declared);

        var total = TegraNv3pConstants.ComputeChecksum(packet);
        var declaredBytes = TegraNv3pConstants.ComputeChecksum(packet.AsSpan(body.Length, 4));

        Assert.Equal(declared + declaredBytes, total);
        Assert.NotEqual(0u, declared);
    }

    [Fact]
    public void PlatformInfo_Generation_IsDerivedFromTheLowChipIdByte()
    {
        var info = CreatePlatformInfo(chipId: 0x35, operatingMode: 0x3);

        Assert.Equal(TegraChip.Tegra114, info.Generation);
        Assert.True(info.IsFlashable);
    }

    [Theory]
    [InlineData(0x1u, true)]
    [InlineData(0x3u, true)]
    [InlineData(0x4u, true)]
    [InlineData(0x5u, true)]
    [InlineData(0x6u, true)]
    [InlineData(0x2u, false)]
    [InlineData(0x0u, false)]
    [InlineData(0x7u, false)]
    public void IsFlashableOperatingMode_OnlyTheFiveDownloadModes_AreAccepted(uint mode, bool expected)
    {
        Assert.Equal(expected, TegraConstants.IsFlashableOperatingMode(mode));
    }

    [Fact]
    public void ProtocolException_DeviceStatus_IsPreservedVerbatim()
    {
        var exception = new TegraProtocolException("bad data", 0xDEAD_BEEFu, "nand failure");

        Assert.Equal(0xDEAD_BEEFu, exception.StatusCode);
        Assert.Equal("nand failure", exception.DeviceMessage);
        Assert.Contains("0xDEADBEEF", exception.Message);
        Assert.Contains("nand failure", exception.Message);
        Assert.IsAssignableFrom<IOException>(exception);
    }

    [Fact]
    public void ProtocolException_WithoutStatus_KeepsThePlainMessage()
    {
        var exception = new TegraProtocolException("link refused");

        Assert.Null(exception.StatusCode);
        Assert.Null(exception.DeviceMessage);
        Assert.Equal("link refused", exception.Message);
    }

    [Theory]
    [InlineData(TegraNv3pConstants.NackSuccess, 0x1u)]
    [InlineData(TegraNv3pConstants.NackBadCommand, 0x2u)]
    [InlineData(TegraNv3pConstants.NackBadData, 0x3u)]
    public void NackCodes_MatchTheVendorHeader(uint code, uint expected)
    {
        Assert.Equal(expected, code);
    }

    [Fact]
    public async Task GetStatus_NonSuccessCode_IsReturnedWithoutAcknowledgement()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(BuildStatusPacket(3, 2, "bad data", 0x55));
        using var session = new TegraNv3pSession(transport);

        var status = await session.GetStatusAsync(cancellationToken);

        Assert.Equal(2u, status.Code);
        Assert.Equal("bad data", status.Message);
        Assert.Equal(0x55u, status.Flags);
        Assert.False(status.IsOk);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task GetStatus_SuccessCode_AcknowledgesWithTheReceivedSequence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(BuildStatusPacket(7, 0, "ok", 0));
        using var session = new TegraNv3pSession(transport);

        var status = await session.GetStatusAsync(cancellationToken);

        Assert.True(status.IsOk);
        var acknowledgement = Assert.Single(transport.Writes);
        Assert.Equal(BuildPacket(TegraNv3pPacketType.Ack, 7, []), acknowledgement);
    }

    [Fact]
    public async Task GetPlatformInfo_BadDataChecksum_SendsBadDataNack()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(BuildPacket(TegraNv3pPacketType.Ack, 0, []));
        var corrupted = BuildDataPacket(1, new byte[TegraNv3pSession.PlatformInfoLength]);
        corrupted[^1] ^= 0xFF;
        transport.Enqueue(corrupted);
        using var session = new TegraNv3pSession(transport);

        await Assert.ThrowsAsync<TegraProtocolException>(() => session.GetPlatformInfoAsync(cancellationToken));

        Assert.Equal(2, transport.Writes.Count);
        Assert.Equal(BuildCommandPacket(0, TegraNv3pCommand.GetPlatformInfo, []), transport.Writes[0]);
        Assert.Equal(BuildPacket(TegraNv3pPacketType.Nack, 1, [3, 0, 0, 0]), transport.Writes[1]);
    }

    [Fact]
    public async Task DownloadBootloader_WritesVendorCommandStatusAndDataSequence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        var payload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        transport.Enqueue(BuildPacket(TegraNv3pPacketType.Ack, 0, []));
        transport.Enqueue(BuildStatusPacket(9, 0, "ok", 0));
        transport.Enqueue(BuildPacket(TegraNv3pPacketType.Ack, 1, []));
        using var session = new TegraNv3pSession(transport);

        await session.DownloadBootloaderAsync(payload, 0x1234_5678u, 0x9ABC_DEF0u, null, cancellationToken);

        Assert.Equal(5, transport.Writes.Count);
        var arguments = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(arguments, (ulong)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(arguments.AsSpan(8), 0x1234_5678u);
        BinaryPrimitives.WriteUInt32LittleEndian(arguments.AsSpan(12), 0x9ABC_DEF0u);
        Assert.Equal(BuildCommandPacket(0, TegraNv3pCommand.DownloadBootloader, arguments), transport.Writes[0]);
        Assert.Equal(BuildPacket(TegraNv3pPacketType.Ack, 9, []), transport.Writes[1]);
        var dataHeader = new byte[TegraNv3pConstants.BasicPacketSize + TegraNv3pConstants.DataPacketSize];
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader, TegraNv3pConstants.ProtocolVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(4), (uint)TegraNv3pPacketType.Data);
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(8), 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(12), (uint)payload.Length);
        Assert.Equal(dataHeader, transport.Writes[2]);
        Assert.Equal(payload, transport.Writes[3]);
        var footer = new byte[TegraNv3pConstants.FooterPacketSize];
        BinaryPrimitives.WriteUInt32LittleEndian(
            footer,
            unchecked(~(Sum(dataHeader) + Sum(payload)) + 1));
        Assert.Equal(footer, transport.Writes[4]);
    }

    [Fact]
    public async Task Flasher_OdmSecurePkcWithBootloader_RejectsBeforeBctAndBootloaderWrites()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "uotan-tegra-pkc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var miniloaderPath = Path.Combine(root, "tegra114-miniloader.bin");
            var bctPath = Path.Combine(root, "tegra114-bct.bin");
            var bootloaderPath = Path.Combine(root, "bootloader.bin");
            await File.WriteAllBytesAsync(miniloaderPath, new byte[] { 1, 2, 3, 4 }, cancellationToken);
            await File.WriteAllBytesAsync(bctPath, new byte[] { 5, 6, 7, 8 }, cancellationToken);
            await File.WriteAllBytesAsync(bootloaderPath, new byte[] { 9, 10 }, cancellationToken);
            var options = new TegraFlashOptions
            {
                FlashConfirmation = TegraFlashOptions.RequiredConfirmation,
                Chip = TegraChip.Tegra114,
                MiniloaderPath = miniloaderPath,
                BctPath = bctPath,
                BootloaderBinaryPath = bootloaderPath,
                BootloaderLoadAddress = 0x8000_0000u,
                CompletionMode = TegraCompletionMode.Reboot
            };
            var plan = TegraFlashPlan.Create(options);
            var rcmTransport = new ScriptedCommTransport();
            rcmTransport.Enqueue(UInt32(0x0035_0001u));
            rcmTransport.Enqueue(UInt32(0));
            rcmTransport.Enqueue(UInt32(0));
            rcmTransport.Enqueue(UInt32(0));
            rcmTransport.Enqueue(UInt32(0));
            var nv3pTransport = new ScriptedCommTransport();
            nv3pTransport.Enqueue(BuildPacket(TegraNv3pPacketType.Ack, 0, []));
            var platformInfo = new byte[TegraNv3pSession.PlatformInfoLength];
            BinaryPrimitives.WriteUInt16LittleEndian(platformInfo.AsSpan(16), 0x35);
            BinaryPrimitives.WriteUInt32LittleEndian(platformInfo.AsSpan(32), (uint)TegraOperatingMode.OdmSecurePkc);
            nv3pTransport.Enqueue(BuildDataPacket(1, platformInfo));
            nv3pTransport.Enqueue(BuildStatusPacket(9, 0, "ok", 0));
            var flasher = new TegraFlasher(
                plan,
                options,
                _ => Task.FromResult<ICommTransport>(nv3pTransport));

            var exception = await Assert.ThrowsAsync<NotSupportedException>(() =>
                flasher.ExecuteAsync(rcmTransport, null, cancellationToken));

            Assert.Contains("PKC", exception.Message, StringComparison.Ordinal);
            Assert.Equal(5, rcmTransport.Writes.Count);
            Assert.Equal(3, nv3pTransport.Writes.Count);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] UInt32(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] BuildPacket(TegraNv3pPacketType packetType, uint sequence, byte[] body)
    {
        var packet = new byte[TegraNv3pConstants.BasicPacketSize + body.Length + TegraNv3pConstants.FooterPacketSize];
        BinaryPrimitives.WriteUInt32LittleEndian(packet, TegraNv3pConstants.ProtocolVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(sizeof(uint)), (uint)packetType);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(2 * sizeof(uint)), sequence);
        body.CopyTo(packet.AsSpan(TegraNv3pConstants.BasicPacketSize));
        var footerOffset = TegraNv3pConstants.BasicPacketSize + body.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(
            packet.AsSpan(footerOffset),
            unchecked(~Sum(packet.AsSpan(0, footerOffset)) + 1));
        return packet;
    }

    private static byte[] BuildCommandPacket(uint sequence, TegraNv3pCommand command, byte[] arguments)
    {
        var body = new byte[TegraNv3pConstants.CommandPacketSize + arguments.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)arguments.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(sizeof(uint)), (uint)command);
        arguments.CopyTo(body.AsSpan(TegraNv3pConstants.CommandPacketSize));
        return BuildPacket(TegraNv3pPacketType.Command, sequence, body);
    }

    private static byte[] BuildStatusPacket(uint sequence, uint code, string message, uint flags)
    {
        var body = new byte[TegraNv3pConstants.CommandPacketSize + TegraNv3pSession.StatusLength];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)TegraNv3pSession.StatusLength);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(sizeof(uint)), (uint)TegraNv3pCommand.Status);
        Encoding.ASCII.GetBytes(message).CopyTo(body.AsSpan(TegraNv3pConstants.CommandPacketSize));
        var codeOffset = TegraNv3pConstants.CommandPacketSize + TegraNv3pConstants.StatusStringLength;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(codeOffset), code);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(codeOffset + sizeof(uint)), flags);
        return BuildPacket(TegraNv3pPacketType.Command, sequence, body);
    }

    private static byte[] BuildDataPacket(uint sequence, byte[] data)
    {
        var body = new byte[TegraNv3pConstants.DataPacketSize + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)data.Length);
        data.CopyTo(body.AsSpan(TegraNv3pConstants.DataPacketSize));
        return BuildPacket(TegraNv3pPacketType.Data, sequence, body);
    }

    private static uint Sum(ReadOnlySpan<byte> bytes)
    {
        var sum = 0u;
        foreach (var value in bytes)
        {
            sum = unchecked(sum + value);
        }

        return sum;
    }

    private static TegraPlatformInfo CreatePlatformInfo(ushort chipId, uint operatingMode) => new()
    {
        UniqueIdLow = 0x1111_1111_1111_1111ul,
        UniqueIdHigh = 0x2222_2222_2222_2222ul,
        Chip = new TegraChipId(chipId, 1, 2),
        Sku = 0x87,
        Version = 0x0035_0001u,
        BootDevice = 0x2,
        OperatingMode = operatingMode,
        DeviceConfigurationStrap = 0,
        DeviceConfigurationFuse = 0,
        SdramConfigurationStrap = 0,
        Board = new TegraBoardId(0x0000_0177u, 0x0000_0011u, 0x0000_0002u, 0x0000_0001u)
    };
}