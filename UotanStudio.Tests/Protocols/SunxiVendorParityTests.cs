using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Sunxi;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Pins the Allwinner eFEX wire layout and constants against the vendor references: the xfel bulk request
/// header, the libefex inner FEL request and FES transfer header, the AWUS response, the AWUSBFEX identity
/// response, the data tags, erase flags and tool modes, and the FEL-to-FES component slot arithmetic.
/// <para>对照厂商参考固定全志 eFEX 线格式与常量：xfel 批量请求头、libefex 内层 FEL 请求与 FES 传输头、
/// AWUS 响应、AWUSBFEX 身份应答、数据标签、擦除标志与工具模式，以及 FEL 到 FES 的组件槽位算术。</para>
/// </summary>
public sealed class SunxiVendorParityTests
{
    [Fact]
    public void RequestHeader_MatchesTheXfelBulkRequestLayout()
    {
        var write = new byte[32];
        SunxiEfexFrames.WriteRequestHeader(write, SunxiEfexFrames.WriteRequest, 0x1234);

        Assert.Equal("AWUC", Encoding.ASCII.GetString(write, 0, 4));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(write.AsSpan(4)));
        Assert.Equal(0x1234u, BinaryPrimitives.ReadUInt32LittleEndian(write.AsSpan(8)));
        Assert.Equal(new byte[] { 0, 0, 0, 0x0C }, write[12..16].ToArray());
        Assert.Equal(0x12, write[16]);
        Assert.Equal(0, write[17]);
        Assert.Equal(0x1234u, BinaryPrimitives.ReadUInt32LittleEndian(write.AsSpan(18)));
        Assert.All(write[22..], value => Assert.Equal(0, value));

        var read = new byte[32];
        SunxiEfexFrames.WriteRequestHeader(read, SunxiEfexFrames.ReadRequest, 8);
        Assert.Equal(0x11, read[16]);
        Assert.Equal(8u, BinaryPrimitives.ReadUInt32LittleEndian(read.AsSpan(18)));
    }

    [Fact]
    public void FelRequest_MatchesTheVendorInnerRequestLayout()
    {
        var request = new byte[16];
        SunxiEfexFrames.WriteFelRequest(request, SunxiEfexCommand.FelRead, 0x40000000, 0x00AB0000);

        Assert.Equal(0x0103, BinaryPrimitives.ReadUInt16LittleEndian(request));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(2)));
        Assert.Equal(0x40000000u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4)));
        Assert.Equal(0x00AB0000u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(12)));
    }

    [Fact]
    public void FesTransferHeader_MatchesTheVendorInlineWindowLayout()
    {
        var payload = SunxiEfexFrames.BuildFesTransferPayload(0x10, 0x200,
            (uint)SunxiFesDataTag.Mbr | SunxiEfexConstants.TransferFinishTag);

        Assert.Equal(0x10u, BinaryPrimitives.ReadUInt32LittleEndian(payload));
        Assert.Equal(0x200u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(4)));
        Assert.Equal(0x17F01u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(8)));

        var header = new byte[20];
        SunxiEfexFrames.WriteFesTransfer(header, SunxiEfexCommand.FesDown, payload);
        Assert.Equal(0x0206, BinaryPrimitives.ReadUInt16LittleEndian(header));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2)));
        Assert.Equal(payload, header[4..16].ToArray());
        Assert.Equal("AWUC", Encoding.ASCII.GetString(header, 16, 4));
    }

    [Fact]
    public void BulkResponse_ReadsTagResidueAndStatusAtVendorOffsets()
    {
        var response = new byte[13];
        "AWUS"u8.CopyTo(response);
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 0x11223344);
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(8), 0x55667788);
        response[12] = 0x07;

        var parsed = SunxiEfexFrames.ReadResponse(response);

        Assert.Equal(0x11223344u, parsed.Tag);
        Assert.Equal(0x55667788u, parsed.Residue);
        Assert.Equal(0x07, parsed.Status);
    }

    [Fact]
    public void IdentityPayload_ReadsTheVendorDeviceResponseLayout()
    {
        var identity = new byte[32];
        SunxiEfexConstants.IdentityMagic.CopyTo(identity);
        BinaryPrimitives.WriteUInt32LittleEndian(identity.AsSpan(8), 0x00185900);
        BinaryPrimitives.WriteUInt32LittleEndian(identity.AsSpan(12), 0x00001234);
        BinaryPrimitives.WriteUInt16LittleEndian(identity.AsSpan(16), (ushort)SunxiDeviceMode.Fes);
        identity[18] = 0x21;
        identity[19] = 0x43;
        BinaryPrimitives.WriteUInt32LittleEndian(identity.AsSpan(20), 0x00008000);

        var parsed = SunxiEfexFrames.ReadIdentity(identity);

        Assert.Equal(0x00185900u, parsed.Id);
        Assert.Equal(0x00001234u, parsed.Firmware);
        Assert.Equal(SunxiDeviceMode.Fes, parsed.Mode);
        Assert.Equal(0x21, parsed.DataFlag);
        Assert.Equal(0x43, parsed.DataLength);
        Assert.Equal(0x00008000u, parsed.DataStartAddress);
        Assert.Equal("D1/D1S/F133/R528/T113", parsed.ChipName);
    }

    [Fact]
    public void VerifyReply_ReadsTheValidFlagAndBothCrcWords()
    {
        var response = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(response, SunxiEfexConstants.CrcValidFlag);
        BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(4), 0x00112233);
        BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(8), 0x00112233);

        var parsed = SunxiEfexFrames.ReadVerifyResult(response);

        Assert.True(parsed.IsCrcValid);
        Assert.True(parsed.IsValueMatch);
        Assert.Equal(0x00112233, parsed.FesCrc);
        Assert.Equal(0x00112233, parsed.MediaCrc);
    }

    [Theory]
    [InlineData(SunxiEfexCommand.VerifyDevice, 0x0001)]
    [InlineData(SunxiEfexCommand.FelWrite, 0x0101)]
    [InlineData(SunxiEfexCommand.FelExec, 0x0102)]
    [InlineData(SunxiEfexCommand.FelRead, 0x0103)]
    [InlineData(SunxiEfexCommand.FesDown, 0x0206)]
    [InlineData(SunxiEfexCommand.FesUp, 0x0207)]
    [InlineData(SunxiEfexCommand.QueryStorage, 0x0209)]
    [InlineData(SunxiEfexCommand.FlashSetOn, 0x020A)]
    [InlineData(SunxiEfexCommand.FlashSetOff, 0x020B)]
    [InlineData(SunxiEfexCommand.VerifyValue, 0x020C)]
    [InlineData(SunxiEfexCommand.VerifyStatus, 0x020D)]
    [InlineData(SunxiEfexCommand.FlashSizeProbe, 0x020E)]
    [InlineData(SunxiEfexCommand.ToolMode, 0x020F)]
    [InlineData(SunxiEfexCommand.VerifyUbootBlk, 0x0214)]
    [InlineData(SunxiEfexCommand.QuerySecure, 0x0230)]
    [InlineData(SunxiEfexCommand.GetChipId, 0x0232)]
    [InlineData(SunxiEfexCommand.FesNand, 0x0301)]
    [InlineData(SunxiEfexCommand.FesSpinand, 0x0302)]
    [InlineData(SunxiEfexCommand.FesNor, 0x0303)]
    public void CommandNumbers_MatchTheVendorProtocolHeader(SunxiEfexCommand command, int expected)
    {
        Assert.Equal(expected, (int)command);
    }

    [Theory]
    [InlineData(SunxiFesDataTag.Dram, 0x7F00)]
    [InlineData(SunxiFesDataTag.Mbr, 0x7F01)]
    [InlineData(SunxiFesDataTag.Boot1, 0x7F02)]
    [InlineData(SunxiFesDataTag.Boot0, 0x7F03)]
    [InlineData(SunxiFesDataTag.Erase, 0x7F04)]
    [InlineData(SunxiFesDataTag.Preboot, 0x7F08)]
    [InlineData(SunxiFesDataTag.FullImageSize, 0x7F10)]
    [InlineData(SunxiFesDataTag.Ext4Ubifs, 0x7FF0)]
    [InlineData(SunxiFesDataTag.Flash, 0x8000)]
    [InlineData(SunxiFesDataTag.EmmcBoot0, 0x8001)]
    [InlineData(SunxiFesDataTag.EmmcBoot1, 0x8002)]
    [InlineData(SunxiFesDataTag.NandBoot0, 0x8010)]
    [InlineData(SunxiFesDataTag.NandBoot1, 0x8020)]
    [InlineData(SunxiFesDataTag.NorBoot0, 0x8011)]
    [InlineData(SunxiFesDataTag.NorBoot1, 0x8021)]
    [InlineData(SunxiFesDataTag.NandBoot0Size, 0x10001)]
    [InlineData(SunxiFesDataTag.NandBoot1Size, 0x10002)]
    [InlineData(SunxiFesDataTag.NorBoot0Size, 0x10005)]
    [InlineData(SunxiFesDataTag.NorBoot1Size, 0x10006)]
    public void DataTags_MatchTheVendorDataTagHeader(SunxiFesDataTag tag, int expected)
    {
        Assert.Equal((uint)expected, (uint)tag);
    }

    [Theory]
    [InlineData(SunxiEraseFlag.None, 0x0)]
    [InlineData(SunxiEraseFlag.Partition, 0x1)]
    [InlineData(SunxiEraseFlag.KeepData, 0x2)]
    [InlineData(SunxiEraseFlag.PartitionErase, 0x11)]
    [InlineData(SunxiEraseFlag.Full, 0x12)]
    public void EraseFlags_MatchTheVendorEraseScopeValues(SunxiEraseFlag flag, int expected)
    {
        Assert.Equal((uint)expected, (uint)flag);
    }

    [Theory]
    [InlineData(SunxiToolMode.Normal, 0x1)]
    [InlineData(SunxiToolMode.Reboot, 0x2)]
    [InlineData(SunxiToolMode.PowerOff, 0x3)]
    [InlineData(SunxiToolMode.ReUpdate, 0x4)]
    [InlineData(SunxiToolMode.Boot, 0x5)]
    public void ToolModes_MatchTheVendorToolModeValues(SunxiToolMode mode, int expected)
    {
        Assert.Equal((uint)expected, (uint)mode);
    }

    [Fact]
    public void WireConstants_MatchTheVendorProtocolHeader()
    {
        Assert.Equal((ushort)0x1F3A, SunxiEfexConstants.VendorId);
        Assert.Equal((ushort)0xEFE8, SunxiEfexConstants.ProductId);
        Assert.Equal(32, SunxiEfexConstants.RequestHeaderSize);
        Assert.Equal(13, SunxiEfexConstants.ResponseSize);
        Assert.Equal(16, SunxiEfexConstants.FelRequestSize);
        Assert.Equal(20, SunxiEfexConstants.FesTransferSize);
        Assert.Equal(8, SunxiEfexConstants.StatusSize);
        Assert.Equal(32, SunxiEfexConstants.IdentitySize);
        Assert.Equal(64 * 1024, SunxiEfexConstants.MaximumTransfer);
        Assert.Equal((byte)0x0C, SunxiEfexConstants.CommandLength);
        Assert.Equal(0x10000u, SunxiEfexConstants.TransferFinishTag);
        Assert.Equal(0x6A617603u, SunxiEfexConstants.CrcValidFlag);
        Assert.Equal(0x7FFFu, SunxiEfexConstants.DataTagMask);
        Assert.Equal(512, SunxiEfexConstants.SectorSize);
        Assert.Equal("AWUC", Encoding.ASCII.GetString(SunxiEfexConstants.RequestMagic));
        Assert.Equal("AWUS", Encoding.ASCII.GetString(SunxiEfexConstants.ResponseMagic));
        Assert.Equal("AWUSBFEX", Encoding.ASCII.GetString(SunxiEfexConstants.IdentityMagic));
    }

    [Fact]
    public void HandoffConstants_MatchTheVendorBootComponentSlots()
    {
        Assert.Equal(136, SunxiFesHandoff.DramParameterLength);
        Assert.Equal(224, SunxiFesHandoff.WorkModeOffset);
        Assert.Equal(0x10, SunxiFesHandoff.UsbProductWorkMode);
        Assert.Equal(2 * 1024 * 1024, SunxiFesHandoff.UbootSlotLength);
        Assert.Equal(1024 * 1024, SunxiFesHandoff.DeviceTreeSlotLength);
        Assert.Equal(512 * 1024, SunxiFesHandoff.SysConfigSlotLength);
        Assert.Equal(512 * 1024, SunxiFesHandoff.BoardConfigSlotLength);
    }
}