using System.Buffers.Binary;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Hash.Crc16CcittFalse;
using UotanStudio.Hash.Crc16Xmodem;
using UotanStudio.Hash.Crc32Ieee;
using UotanStudio.Hash.RockchipCrc32;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class RkdlVendorParityTests
{
    private const int SectorSize = RkdlConstants.SectorSize;

    [Fact]
    public void UpdateDiskSize_GrowLastPartition_ExtendsEndingLbaAndRecomputesTableCrc()
    {
        const uint oldSectors = 100;
        const uint newSectors = 200;
        var (master, backup) = CreateMasterTable(oldSectors, endingLba: oldSectors - 34, attributes: 0x1000000000000005UL);

        RkdlGpt.UpdateDiskSize(master, backup, newSectors);

        var header = SectorSize;
        Assert.Equal((ulong)newSectors - 1, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(header + 32)));
        Assert.Equal((ulong)newSectors - 34, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(header + 48)));
        var entry = 2 * SectorSize;
        Assert.Equal((ulong)newSectors - 34, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(entry + 40)));
        Assert.Equal(0x1000000000000005UL, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(entry + 48)));
        Assert.Equal(Crc32Ieee.Compute(master.AsSpan(2 * SectorSize, 128 * 128)),
            BinaryPrimitives.ReadUInt32LittleEndian(master.AsSpan(header + 88)));
        Assert.Equal(HeaderCrc(master, header), BinaryPrimitives.ReadUInt32LittleEndian(master.AsSpan(header + 16)));
        var backupHeader = 32 * SectorSize;
        Assert.Equal((ulong)newSectors - 1, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(backupHeader + 24)));
        Assert.Equal(1UL, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(backupHeader + 32)));
        Assert.Equal((ulong)newSectors - 33, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(backupHeader + 72)));
        Assert.Equal(HeaderCrc(backup, backupHeader), BinaryPrimitives.ReadUInt32LittleEndian(backup.AsSpan(backupHeader + 16)));
        Assert.Equal((ulong)newSectors - 34, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(40)));
    }

    [Fact]
    public void UpdateDiskSize_AttributesEqualToOldUsableEnd_DoesNotGrowOrCorruptAttributes()
    {
        const uint oldSectors = 100;
        const uint newSectors = 200;
        var (master, backup) = CreateMasterTable(oldSectors, endingLba: 60, attributes: oldSectors - 34);
        var initialEntriesCrc = BinaryPrimitives.ReadUInt32LittleEndian(master.AsSpan(SectorSize + 88));

        RkdlGpt.UpdateDiskSize(master, backup, newSectors);

        var entry = 2 * SectorSize;
        Assert.Equal(60UL, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(entry + 40)));
        Assert.Equal((ulong)oldSectors - 34, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(entry + 48)));
        Assert.Equal(initialEntriesCrc, BinaryPrimitives.ReadUInt32LittleEndian(master.AsSpan(SectorSize + 88)));
        Assert.Equal((ulong)newSectors - 1, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(SectorSize + 32)));
        Assert.Equal((ulong)newSectors - 34, BinaryPrimitives.ReadUInt64LittleEndian(master.AsSpan(SectorSize + 48)));
    }

    [Fact]
    public void BuildBackupGpt_MasterTable_MirrorsMyAlternateAndEntryLba()
    {
        var (master, _) = CreateMasterTable(100, endingLba: 60, attributes: 0);

        var backup = RkdlGpt.BuildBackupGpt(master);

        Assert.Equal(RkdlGpt.BackupSectors * SectorSize, backup.Length);
        Assert.Equal(master.AsSpan(2 * SectorSize, 32 * SectorSize).ToArray(), backup.AsSpan(0, 32 * SectorSize).ToArray());
        var header = 32 * SectorSize;
        Assert.Equal(99UL, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(header + 24)));
        Assert.Equal(1UL, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(header + 32)));
        Assert.Equal(67UL, BinaryPrimitives.ReadUInt64LittleEndian(backup.AsSpan(header + 72)));
        Assert.Equal(HeaderCrc(backup, header), BinaryPrimitives.ReadUInt32LittleEndian(backup.AsSpan(header + 16)));
    }

    [Fact]
    public void EraseBlocks_BlockRangeBeyondReportedBlocks_IsRefusedBeforeEraseCbw()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 256, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var error = Assert.Throws<RkdlException>(() => session.EraseBlocks(16, 1, force: true));

        Assert.Equal(RkdlError.InvalidParameter, error.ErrorCode);
        Assert.Single(fake.Cbws);
        Assert.Equal((byte)RkdlCommand.ReadFlashInfo, fake.Cbws[0][15]);
    }

    [Fact]
    public void EraseBlocks_ZeroBlockGeometry_IsRefusedBeforeEraseCbw()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 0, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var error = Assert.Throws<RkdlException>(() => session.EraseBlocks(0, 1));

        Assert.Equal(RkdlError.FlashInfoFailed, error.ErrorCode);
        Assert.Single(fake.Cbws);
    }

    [Fact]
    public void EraseBlocks_ValidBlockRange_SendsEraseForceWithBlockAddressAndLun()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 256, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var badBlocks = session.EraseBlocks(15, 1, force: true, lun: 3, ucFlashCs: 2);

        Assert.Equal(0, badBlocks);
        var erase = fake.Cbws[^1];
        Assert.Equal((byte)RkdlCommand.EraseForce, erase[15]);
        Assert.Equal(RkdlFrame.DirectionOut, erase[12]);
        Assert.Equal(RkdlFrame.CbwcbLengthLong, erase[14]);
        Assert.Equal(3, erase[16]);
        Assert.Equal(2, erase[13]);
        Assert.Equal(15u, BinaryPrimitives.ReadUInt32BigEndian(erase.AsSpan(17, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(erase.AsSpan(22, 2)));
    }

    [Fact]
    public void TestDeviceReady_AfterSeveralMismatchedCsws_DrainsUntilTaggedCsw()
    {
        var fake = new VendorParityUsbSession(bcdUsb: 0x0201) { MismatchedCswsBeforeMatch = 5 };
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        Assert.True(session.TestDeviceReady());
        Assert.Equal(6, fake.CswReads);
    }

    [Fact]
    public void TestDeviceReady_NoMatchingCswInSixteenKilobytes_FailsAfterBoundedDrain()
    {
        var fake = new VendorParityUsbSession(bcdUsb: 0x0201) { MismatchedCswsBeforeMatch = int.MaxValue };
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        Assert.Throws<RkdlException>(() => session.TestDeviceReady());
        Assert.Equal(1262, fake.CswReads);
    }

    [Fact]
    public async Task DownloadBootLoader471_TenBytes_AppendsBigEndianCrc16Ccitt()
    {
        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var fake = new VendorParityUsbSession(bcdUsb: 0x0200);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var written = await session.DownloadBootLoader471(payload, TestContext.Current.CancellationToken);

        var crc = Crc16CcittFalse.Compute(payload);
        var expected = payload.Concat(new[] { (byte)(crc >> 8), (byte)crc }).ToArray();
        Assert.Equal(12, written);
        var setup = Assert.Single(fake.ControlSetups);
        Assert.Equal(0x40, setup.RequestType);
        Assert.Equal((byte)0x0C, setup.Request);
        Assert.Equal(0, setup.Value);
        Assert.Equal((ushort)0x0471, setup.Index);
        Assert.Equal((ushort)12, setup.Length);
        Assert.Equal(expected, Assert.Single(fake.ControlPayloads));
    }

    [Fact]
    public async Task DownloadBootLoader471_Length4095_PadsZeroByteBeforeCrc()
    {
        var payload = new byte[4095];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 17) + 3);
        }

        var fake = new VendorParityUsbSession(bcdUsb: 0x0200);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var written = await session.DownloadBootLoader471(payload, TestContext.Current.CancellationToken);

        var crcInput = new byte[4096];
        payload.CopyTo(crcInput, 0);
        var crc = Crc16CcittFalse.Compute(crcInput);
        Assert.Equal(4098, written);
        Assert.Equal(2, fake.ControlSetups.Count);
        Assert.Equal((ushort)4096, fake.ControlSetups[0].Length);
        Assert.Equal((ushort)2, fake.ControlSetups[1].Length);
        Assert.Equal(crcInput, fake.ControlPayloads[0]);
        Assert.Equal(new[] { (byte)(crc >> 8), (byte)crc }, fake.ControlPayloads[1]);
    }

    [Fact]
    public async Task DownloadBootLoader471_Length4094_AppendsOneBytePadControlTransfer()
    {
        var payload = new byte[4094];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 29) + 5);
        }

        var fake = new VendorParityUsbSession(bcdUsb: 0x0200);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        var written = await session.DownloadBootLoader471(payload, TestContext.Current.CancellationToken);

        var crc = Crc16CcittFalse.Compute(payload);
        var expected = payload.Concat(new[] { (byte)(crc >> 8), (byte)crc }).ToArray();
        Assert.Equal(4096, written);
        Assert.Equal(2, fake.ControlSetups.Count);
        Assert.Equal((ushort)4096, fake.ControlSetups[0].Length);
        Assert.Equal((ushort)1, fake.ControlSetups[1].Length);
        Assert.Equal(expected, fake.ControlPayloads[0]);
        Assert.Equal(new byte[] { 0 }, fake.ControlPayloads[1]);
    }

    [Fact]
    public void ReadCommands_WriteVendorInitializeCbwDirectionAndLength()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 256, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        session.ReadFlashId();
        session.ReadFlashInfo();
        session.ReadChipInfo();
        session.ReadCapability();
        Assert.Equal(2u, session.ReadStorageMask());
        Assert.True(session.TestDeviceReady());
        session.ChangeStorage(1);
        session.ResetDevice(RkdlResetSubCode.PowerOff);

        Assert.Equal(8, fake.Cbws.Count);
        AssertCbw(fake.Cbws[0], (byte)RkdlCommand.ReadFlashId, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 5);
        AssertCbw(fake.Cbws[1], (byte)RkdlCommand.ReadFlashInfo, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 11);
        AssertCbw(fake.Cbws[2], (byte)RkdlCommand.ReadChipInfo, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 16);
        AssertCbw(fake.Cbws[3], (byte)RkdlCommand.ReadCapability, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 8);
        AssertCbw(fake.Cbws[4], (byte)RkdlCommand.ReadStorage, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 4);
        AssertCbw(fake.Cbws[5], (byte)RkdlCommand.TestUnitReady, RkdlFrame.DirectionIn, RkdlFrame.CbwcbLengthShort, 0);
        AssertCbw(fake.Cbws[6], (byte)RkdlCommand.ChangeStorage, RkdlFrame.DirectionOut, RkdlFrame.CbwcbLengthShort, 0);
        Assert.Equal(1, fake.Cbws[6][16]);
        AssertCbw(fake.Cbws[7], (byte)RkdlCommand.DeviceReset, RkdlFrame.DirectionOut, RkdlFrame.CbwcbLengthShort, 0);
        Assert.Equal(2, fake.Cbws[7][16]);
    }

    [Fact]
    public void WriteLba_ThreeBytes_PadsToSectorAndUsesImageSubCode()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 256, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));

        session.WriteLBA(10, new MemoryStream([1, 2, 3]), 3, cancellationToken: TestContext.Current.CancellationToken);

        var cbw = fake.Cbws[^1];
        Assert.Equal((byte)RkdlCommand.WriteLba, cbw[15]);
        Assert.Equal(RkdlFrame.DirectionOut, cbw[12]);
        Assert.Equal(RkdlFrame.CbwcbLengthLong, cbw[14]);
        Assert.Equal(RkdlRwMethod.Image, cbw[16]);
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32BigEndian(cbw.AsSpan(17, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(cbw.AsSpan(22, 2)));
        Assert.Equal(512u, BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(8, 4)));
        var payload = Assert.Single(fake.Payloads);
        Assert.Equal(512, payload.Length);
        Assert.Equal(new byte[] { 1, 2, 3 }, payload[..3]);
        Assert.All(payload[3..], value => Assert.Equal(0, value));
    }

    [Fact]
    public void ReadLba_ThreeBytes_ReadsWholeSectorAndTrimsToRequestedLength()
    {
        var fake = new VendorParityUsbSession(flashSectorCount: 4096, blockSizeSectors: 256, pageSizeSectors: 4);
        using var session = new RkdlSession(new UsbDeviceTransport(fake));
        using var output = new MemoryStream();

        var read = session.ReadLBA(10, output, 3, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, read);
        Assert.Equal(3, output.Length);
        var cbw = fake.Cbws[^1];
        Assert.Equal((byte)RkdlCommand.ReadLba, cbw[15]);
        Assert.Equal(RkdlFrame.DirectionIn, cbw[12]);
        Assert.Equal(RkdlFrame.CbwcbLengthLong, cbw[14]);
        Assert.Equal(RkdlRwMethod.Image, cbw[16]);
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32BigEndian(cbw.AsSpan(17, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(cbw.AsSpan(22, 2)));
        Assert.Equal(512u, BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(8, 4)));
    }

    [Fact]
    public void Rk28IdBlock_Build_MatchesVendorHeaderLayoutAndChecksums()
    {
        var loaderData = new byte[512];
        for (var index = 0; index < loaderData.Length; index++)
        {
            loaderData[index] = (byte)((index * 3) + 1);
        }

        var loaderCode = new byte[512];
        for (var index = 0; index < loaderCode.Length; index++)
        {
            loaderCode[index] = (byte)(255 - index);
        }

        var block = Rk28IdBlock.Build(loaderData, loaderCode, 1, 1, rc4Flag: false);

        Assert.Equal(6 * SectorSize, block.Length);
        var sector0 = DecryptSector(block, 0).AsSpan();
        Assert.Equal(0x0FF0AA55u, BinaryPrimitives.ReadUInt32LittleEndian(sector0));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(sector0[8..]));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(sector0[12..]));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(sector0[14..]));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(sector0[506..]));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(sector0[508..]));
        var sector1 = block.AsSpan(SectorSize, SectorSize);
        Assert.Equal(0x000C, BinaryPrimitives.ReadUInt16LittleEndian(sector1));
        Assert.Equal(0xFFFF, BinaryPrimitives.ReadUInt16LittleEndian(sector1[2..]));
        Assert.Equal(0x38324B52u, BinaryPrimitives.ReadUInt32LittleEndian(sector1[10..]));
        var sector2 = DecryptSector(block, 2).AsSpan();
        Assert.Equal(new byte[] { 0x56, 0x43, 0 }, sector2.Slice(491, 3).ToArray());
        Assert.Equal(new byte[] { 0x43, 0x52, 0x43, 0 }, sector2.Slice(506, 4).ToArray());
        Assert.Equal(Crc16Xmodem.Compute(sector0), BinaryPrimitives.ReadUInt16LittleEndian(sector2[494..]));
        Assert.Equal(Crc16Xmodem.Compute(block.AsSpan(SectorSize, SectorSize)), BinaryPrimitives.ReadUInt16LittleEndian(sector2[496..]));
        Assert.Equal(RockchipCrc32.Compute(block.AsSpan(4 * SectorSize, 2 * SectorSize)),
            BinaryPrimitives.ReadUInt32LittleEndian(sector2[498..]));
        Assert.Equal(Crc16Xmodem.Compute(DecryptSector(block, 3)), BinaryPrimitives.ReadUInt16LittleEndian(sector2[510..]));
        Assert.Equal(loaderData, block.AsSpan(4 * SectorSize, SectorSize).ToArray());
        Assert.Equal(loaderCode, block.AsSpan(5 * SectorSize, SectorSize).ToArray());
    }

    [Fact]
    public void Rk28IdBlock_BuildNewIdBlock_PlacesHeadDataAndCodeAtSectorBoundaries()
    {
        var head = Enumerable.Repeat((byte)0x11, SectorSize).ToArray();
        var data = Enumerable.Repeat((byte)0x22, SectorSize).ToArray();
        var code = Enumerable.Repeat((byte)0x33, SectorSize).ToArray();

        var block = Rk28IdBlock.BuildNewIdBlock(head, data, code, 1, 1, 1, rc4Flag: false);

        Assert.Equal(3 * SectorSize, block.Length);
        Assert.Equal(head, block.AsSpan(0, SectorSize).ToArray());
        Assert.Equal(data, block.AsSpan(SectorSize, SectorSize).ToArray());
        Assert.Equal(code, block.AsSpan(2 * SectorSize, SectorSize).ToArray());
    }

    [Fact]
    public void Rk28IdBlock_BuildNewIdBlock_Rc4Flag_EncryptsEverySegment()
    {
        var headPlain = Enumerable.Repeat((byte)0x11, SectorSize).ToArray();
        var dataPlain = Enumerable.Repeat((byte)0x22, SectorSize).ToArray();
        var codePlain = Enumerable.Repeat((byte)0x33, SectorSize).ToArray();

        var block = Rk28IdBlock.BuildNewIdBlock((byte[])headPlain.Clone(), (byte[])dataPlain.Clone(),
            (byte[])codePlain.Clone(), 1, 1, 1, rc4Flag: true);

        var head = block.AsSpan(0, SectorSize).ToArray();
        var data = block.AsSpan(SectorSize, SectorSize).ToArray();
        var code = block.AsSpan(2 * SectorSize, SectorSize).ToArray();
        Assert.False(headPlain.AsSpan().SequenceEqual(head));
        Assert.False(dataPlain.AsSpan().SequenceEqual(data));
        Assert.False(codePlain.AsSpan().SequenceEqual(code));
        RkdlRc4.Encrypt(head);
        RkdlRc4.Encrypt(data);
        RkdlRc4.Encrypt(code);
        Assert.Equal(headPlain, head);
        Assert.Equal(dataPlain, data);
        Assert.Equal(codePlain, code);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 4)]
    [InlineData(2048, 4)]
    [InlineData(2049, 8)]
    [InlineData(4096, 8)]
    public void SectorsFor_AlignsTo2048BytesBeforeConvertingToSectors(int bytes, int expected)
    {
        Assert.Equal(expected, Rk28IdBlock.SectorsFor(bytes));
    }

    private static byte[] DecryptSector(byte[] block, int index)
    {
        var sector = block.AsSpan(index * SectorSize, SectorSize).ToArray();
        RkdlRc4.Encrypt(sector);
        return sector;
    }

    private static (byte[] Master, byte[] Backup) CreateMasterTable(uint sectors, ulong endingLba, ulong attributes)
    {
        var master = new byte[RkdlGpt.PrimarySectors * SectorSize];
        var header = SectorSize;
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header), RkdlGpt.HeaderSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 8), 0x00010000u);
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 12), RkdlGpt.HeaderLength);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header + 24), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header + 32), (ulong)sectors - 1);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header + 40), 34);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header + 48), (ulong)sectors - 34);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(header + 72), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 80), 128);
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 84), 128);
        var entry = 2 * SectorSize;
        for (var index = 0; index < 16; index++)
        {
            master[entry + index] = (byte)(0xA0 + index);
            master[entry + 16 + index] = (byte)(0xB0 + index);
        }

        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(entry + 32), 34);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(entry + 40), endingLba);
        BinaryPrimitives.WriteUInt64LittleEndian(master.AsSpan(entry + 48), attributes);
        "boot"u8.CopyTo(master.AsSpan(entry + 56));
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 88),
            Crc32Ieee.Compute(master.AsSpan(2 * SectorSize, 128 * 128)));
        BinaryPrimitives.WriteUInt32LittleEndian(master.AsSpan(header + 16), HeaderCrc(master, header));
        return (master, new byte[RkdlGpt.BackupSectors * SectorSize]);
    }

    private static uint HeaderCrc(byte[] image, int headerOffset)
    {
        var header = image.AsSpan(headerOffset, RkdlGpt.HeaderLength).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 0);
        return Crc32Ieee.Compute(header);
    }

    private static void AssertCbw(byte[] cbw, byte opcode, byte flags, byte cbwcbLength, uint transferLength)
    {
        Assert.Equal(opcode, cbw[15]);
        Assert.Equal(flags, cbw[12]);
        Assert.Equal(cbwcbLength, cbw[14]);
        Assert.Equal(transferLength, BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(8, 4)));
    }

    private sealed class VendorParityUsbSession : IUsbDeviceSession
    {
        private readonly byte[] _flashInfo;
        private readonly byte[] _capability = [0x05, 0, 0, 0, 0, 0, 0, 0];
        private readonly byte[] _flashId = [0, 0, 0, 0, 0];
        private readonly byte[] _chipInfo = new byte[16];
        private readonly byte[] _storageMask = [0x02, 0, 0, 0];
        private uint _lastCbwTag;
        private byte _lastOpcode;

        public VendorParityUsbSession(ushort productId = 0x350B, ushort? bcdUsb = 0x0201,
            uint flashSectorCount = 0, ushort blockSizeSectors = 0, byte pageSizeSectors = 0)
        {
            _flashInfo = new byte[512];
            BinaryPrimitives.WriteUInt32LittleEndian(_flashInfo, flashSectorCount);
            BinaryPrimitives.WriteUInt16LittleEndian(_flashInfo.AsSpan(4), blockSizeSectors);
            _flashInfo[6] = pageSizeSectors;
            _flashInfo[7] = 32;
            _flashInfo[8] = 10;
            _flashInfo[9] = 1;
            _flashInfo[10] = 0x01;
            DeviceInfo = new UsbDeviceInfo
            {
                VendorId = 0x2207,
                ProductId = productId,
                BcdUsb = bcdUsb,
                SerialNumber = "10000030",
                DevicePath = "test",
            };
        }

        public List<byte[]> Cbws { get; } = [];

        public List<byte[]> Payloads { get; } = [];

        public List<UsbSetupPacket> ControlSetups { get; } = [];

        public List<byte[]> ControlPayloads { get; } = [];

        public int CswReads { get; private set; }

        public int MismatchedCswsBeforeMatch { get; set; }

        public byte CswStatus { get; set; }

        public int DefaultTimeoutMs => 1000;

        public bool ResetReenumeratesDevice => false;

        public UsbDeviceInfo DeviceInfo { get; }

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public void Dispose()
        {
        }

        public byte[] Read(int length) => new byte[length];

        public byte[] Read(int length, int timeoutMs) => new byte[length];

        public int ReadInto(byte[] buffer, int offset, int length) => ReadInto(buffer, offset, length, DefaultTimeoutMs);

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs)
        {
            if (length == RkdlFrame.CswLength && _lastCbwTag != 0)
            {
                CswReads++;
                if (MismatchedCswsBeforeMatch > 0)
                {
                    MismatchedCswsBeforeMatch--;
                    buffer[offset] = 0x55;
                    buffer[offset + 1] = 0x53;
                    buffer[offset + 2] = 0x42;
                    buffer[offset + 3] = 0x00;
                    return length;
                }

                buffer[offset] = 0x55;
                buffer[offset + 1] = 0x53;
                buffer[offset + 2] = 0x42;
                buffer[offset + 3] = 0x53;
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 4, 4), _lastCbwTag);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 8, 4), 0);
                buffer[offset + 12] = CswStatus;
                return length;
            }

            var source = _lastOpcode switch
            {
                (byte)RkdlCommand.ReadFlashInfo => _flashInfo,
                (byte)RkdlCommand.ReadCapability => _capability,
                (byte)RkdlCommand.ReadFlashId => _flashId,
                (byte)RkdlCommand.ReadChipInfo => _chipInfo,
                (byte)RkdlCommand.ReadStorage => _storageMask,
                _ => null,
            };
            buffer.AsSpan(offset, length).Clear();
            if (source is null)
            {
                return length;
            }

            var count = Math.Min(length, source.Length);
            source.AsSpan(0, count).CopyTo(buffer.AsSpan(offset, count));
            return count;
        }

        public int ReadInto(Span<byte> buffer, int timeoutMs)
        {
            var temp = new byte[buffer.Length];
            var read = ReadInto(temp, 0, temp.Length, timeoutMs);
            temp.AsSpan(0, read).CopyTo(buffer);
            return read;
        }

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => new(length, false, false);

        public long Write(byte[] data, int length) => Write(data, 0, length, DefaultTimeoutMs);

        public long Write(byte[] data, int length, int timeoutMs) => Write(data, 0, length, timeoutMs);

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            var slice = data.AsSpan(offset, length).ToArray();
            if (length == RkdlFrame.CbwLength
                && slice[0] == RkdlFrame.CbwSignature[0]
                && slice[1] == RkdlFrame.CbwSignature[1]
                && slice[2] == RkdlFrame.CbwSignature[2]
                && slice[3] == RkdlFrame.CbwSignature[3])
            {
                Cbws.Add(slice);
                _lastCbwTag = BinaryPrimitives.ReadUInt32LittleEndian(slice.AsSpan(4, 4));
                _lastOpcode = slice[15];
            }
            else
            {
                Payloads.Add(slice);
            }

            return length;
        }

        public void WriteZlp(int timeoutMs)
        {
        }

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
        {
            ControlSetups.Add(setupPacket);
            ControlPayloads.Add(buffer is null || length <= 0 ? [] : buffer.AsSpan(offset, length).ToArray());
            return length;
        }

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting)
        {
        }

        public void SetConfiguration(byte configuration)
        {
        }

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => new(0, false, false);

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs) => length;

        public void Reset()
        {
        }

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(new byte[length]);

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(ReadInto(buffer, offset, length, timeoutMs));

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(new UsbReadResult(length, false, false));

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default)
            => Task.FromResult(new UsbReadResult(length, false, false));

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => WriteAsync(data, 0, length, timeoutMs, cancellationToken);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(Write(data, offset, length, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress,
            CancellationToken cancellationToken = default) => WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(ControlTransfer(setupPacket, buffer, offset, length, timeoutMs));

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default)
            => Task.FromResult(new UsbReadResult(0, false, false));

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult<long>(length);

        public Task ResetAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}