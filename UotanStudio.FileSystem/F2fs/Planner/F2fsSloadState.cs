using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Mutable in-memory SIT entry of one main segment: validity map with MSB-first bits, type, dirty flag and age.
/// <para>一个主段的可变内存 SIT 条目：每字节高位在前的有效位图、类型、脏标志与时间。</para>
/// </summary>
internal sealed class F2fsSloadSegment
{
    public ushort ValidBlocks { get; set; }

    public byte Type { get; set; }

    public byte OrigType { get; set; }

    public bool Dirty { get; set; }

    public ulong Mtime { get; set; }

    public byte[] CurValidMap { get; } = new byte[F2fsPlannerConstants.SitValidMapSize];
}

/// <summary>
/// Loaded tree-loading state of an already formatted F2FS image and the low-level segment, NAT and SIT primitives shared by the tree-loading stages.
/// <para>已格式化的 F2FS 镜像的目录树装载状态，以及各装载阶段共享的段、NAT 与 SIT 底层原语。</para>
/// </summary>
internal sealed partial class F2fsSloadState
{
    internal const uint CpFlagOrphanPresent = 0x0000_0002;

    internal const uint CpFlagCompactSum = 0x0000_0004;

    internal const uint CpFlagFsck = 0x0000_0010;

    internal const uint CpFlagNatBits = 0x0000_0080;

    internal const uint CpFlagTrimmed = 0x0000_0100;

    internal const uint CpFlagLargeNatBitmap = 0x0000_0400;

    internal const uint CpFlagDisabled = 0x0000_1000;

    internal const int CpOffCheckpointVer = 0;

    internal const int CpOffUserBlockCount = 8;

    internal const int CpOffValidBlockCount = 16;

    internal const int CpOffRsvdSegmentCount = 24;

    internal const int CpOffOverprovSegmentCount = 28;

    internal const int CpOffFreeSegmentCount = 32;

    internal const int CpOffCurNodeSegno = 36;

    internal const int CpOffCurNodeBlkoff = 68;

    internal const int CpOffCurDataSegno = 84;

    internal const int CpOffCurDataBlkoff = 116;

    internal const int CpOffCkptFlags = 132;

    internal const int CpOffPackTotalBlockCount = 136;

    internal const int CpOffPackStartSum = 140;

    internal const int CpOffValidNodeCount = 144;

    internal const int CpOffValidInodeCount = 148;

    internal const int CpOffNextFreeNid = 152;

    internal const int CpOffSitVerBitmapBytesize = 156;

    internal const int CpOffNatVerBitmapBytesize = 160;

    internal const int CpOffChecksumOffset = 164;

    internal const int CpOffElapsedTime = 168;

    internal const int CpOffAllocType = 176;

    internal const int CpOffVersionBitmap = 192;

    private readonly F2fsPlannerBlockDevice _device;

    private readonly byte[] _checkpoint = new byte[F2fsPlannerConstants.BlockSize];

    private readonly byte[] _superblock = new byte[F2fsPlannerConstants.SuperblockSize];

    private readonly byte[][] _curSegSum = new byte[F2fsPlannerConstants.NrCursegTypes][];

    private readonly uint[] _curSegSegno = new uint[F2fsPlannerConstants.NrCursegTypes];

    private readonly ushort[] _curSegBlkoff = new ushort[F2fsPlannerConstants.NrCursegTypes];

    private readonly byte[] _allocType = new byte[F2fsPlannerConstants.NrCursegTypes];

    private F2fsSloadState(F2fsPlannerBlockDevice device)
    {
        _device = device;
        for (var i = 0; i < _curSegSum.Length; i++)
        {
            _curSegSum[i] = new byte[F2fsPlannerConstants.BlockSize];
        }
    }

    internal F2fsPlannerBlockDevice Device => _device;

    internal uint[] CurSegNumbers => _curSegSegno;

    internal byte[] CheckpointBlock => _checkpoint;

    internal uint FeatureWord { get; private set; }

    internal bool IsReadOnly => (FeatureWord & (uint)F2fsPlannerFeature.ReadOnly) != 0;

    internal uint ChecksumSeed { get; private set; }

    internal uint RootIno { get; private set; }

    internal uint NodeIno { get; private set; }

    internal uint MetaIno { get; private set; }

    internal ushort Encoding { get; private set; }

    internal byte[] Uuid { get; private set; } = [];

    internal uint[] QfInos { get; private set; } = new uint[3];

    internal byte[][] Extensions { get; private set; } = [];

    internal uint ExtensionCount { get; private set; }

    internal int HotExtensionCount { get; private set; }

    internal uint Segment0Blkaddr { get; private set; }

    internal uint CpBlkaddr { get; private set; }

    internal uint SitBlkaddr { get; private set; }

    internal uint NatBlkaddr { get; private set; }

    internal uint SsaBlkaddr { get; private set; }

    internal uint MainBlkaddr { get; private set; }

    internal uint EndBlockAddr => MainBlkaddr + (SegmentCountMain << LogBlocksPerSeg);

    internal uint SegmentCountMain { get; private set; }

    internal uint SegmentCountSit { get; private set; }

    internal uint SegmentCountNat { get; private set; }

    internal uint CpPayload { get; private set; }

    internal int BlocksPerSeg { get; private set; }

    internal int LogBlocksPerSeg { get; private set; }

    internal int SegsPerSec { get; private set; }

    internal int SecsPerZone { get; private set; }

    internal uint SitBlocks { get; private set; }

    internal ulong CheckpointVer { get; private set; }

    internal uint CkptFlags { get; private set; }

    internal uint CpPackStartSum { get; private set; }

    internal uint CpPackTotalBlockCount { get; private set; }

    internal uint ChecksumOffset { get; private set; }

    internal ulong UserBlockCount { get; private set; }

    internal uint RsvdSegmentCount { get; private set; }

    internal ulong ElapsedTime { get; private set; }

    internal uint NextFreeNid { get; private set; }

    internal uint TotalValidBlockCount { get; set; }

    internal uint TotalValidNodeCount { get; set; }

    internal uint TotalValidInodeCount { get; set; }

    internal uint TotalNodeCount { get; private set; }

    internal uint FreeSegments { get; set; }

    internal int CurCp { get; set; } = 1;

    internal bool CpBackuped { get; set; }

    internal F2fsSloadSegment[] Segments { get; private set; } = [];

    internal byte[] SitBitmap { get; private set; } = [];

    internal byte[] NatBitmap { get; private set; } = [];

    internal byte[] NidBitmap { get; private set; } = [];

    internal uint NatBlocks { get; private set; }

    internal uint MaxNid { get; private set; }

    internal string MountPoint { get; set; } = "/";

    internal static F2fsSloadState Load(F2fsPlannerBlockDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var state = new F2fsSloadState(device);
        state.LoadSuperblock();
        state.LoadCheckpoint();
        state.RestoreCursegSummaries();
        state.LoadSitEntries();
        state.LoadNodeManager();
        return state;
    }

    private void LoadSuperblock()
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(0, block);
        block.AsSpan(F2fsPlannerConstants.SuperblockOffset, F2fsPlannerConstants.SuperblockSize).CopyTo(_superblock);
        if (BinaryPrimitives.ReadUInt32LittleEndian(_superblock) != F2fsPlannerConstants.SuperblockMagic)
        {
            throw new FileSystemCorruptedException("F2FS image does not start with a valid superblock.");
        }

        var logBlockSize = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(16));
        LogBlocksPerSeg = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(20)));
        SegsPerSec = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(24)));
        SecsPerZone = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(28)));
        BlocksPerSeg = 1 << LogBlocksPerSeg;
        if (logBlockSize != F2fsPlannerConstants.BlockSizeBits || LogBlocksPerSeg != F2fsPlannerConstants.BlocksPerSegmentBits || SegsPerSec != 1 || SecsPerZone != 1)
        {
            throw new FileSystemUnsupportedFeatureException("The sload planner only supports 4096-byte blocks with one segment per section and one section per zone.");
        }

        FeatureWord = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(2180));
        Encoding = BinaryPrimitives.ReadUInt16LittleEndian(_superblock.AsSpan(2758));
        RootIno = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(96));
        NodeIno = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(100));
        MetaIno = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(104));
        Uuid = _superblock.AsSpan(108, 16).ToArray();
        for (var i = 0; i < QfInos.Length; i++)
        {
            QfInos[i] = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(2745 + i * 4));
        }

        ExtensionCount = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(1148));
        HotExtensionCount = _superblock[2757];
        Extensions = new byte[ExtensionCount + HotExtensionCount][];
        for (var i = 0; i < Extensions.Length; i++)
        {
            Extensions[i] = _superblock.AsSpan(1152 + i * F2fsPlannerConstants.ExtensionLength, F2fsPlannerConstants.ExtensionLength).ToArray();
        }

        CpPayload = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(1664));
        Segment0Blkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(72));
        CpBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(76));
        SitBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(80));
        NatBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(84));
        SsaBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(88));
        MainBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(92));
        SegmentCountMain = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(68));
        SegmentCountSit = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(56));
        SegmentCountNat = BinaryPrimitives.ReadUInt32LittleEndian(_superblock.AsSpan(60));
        SitBlocks = (SegmentCountSit >> 1) * (uint)BlocksPerSeg;
        NatBlocks = (SegmentCountNat >> 1) * (uint)BlocksPerSeg;
        TotalNodeCount = NatBlocks * F2fsPlannerConstants.NatEntryPerBlock;
        MaxNid = TotalNodeCount;
        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeChecksum) != 0)
        {
            ChecksumSeed = F2fsPlannerChecksum.Crc32(F2fsPlannerConstants.UintAllOnesCrcSeed, Uuid);
        }
    }

    private void LoadCheckpoint()
    {
        var blockA = new byte[F2fsPlannerConstants.BlockSize];
        var blockB = new byte[F2fsPlannerConstants.BlockSize];
        var cp1 = ValidateCheckpoint(CpBlkaddr, blockA);
        var cp2 = ValidateCheckpoint((uint)(CpBlkaddr + BlocksPerSeg), blockB);
        if (cp1 is null && cp2 is null)
        {
            throw new FileSystemCorruptedException("F2FS image has no valid checkpoint.");
        }

        if (cp1 is not null && cp2 is not null)
        {
            if (cp2.Value > cp1.Value)
            {
                blockB.CopyTo(_checkpoint, 0);
                CurCp = 2;
            }
            else
            {
                blockA.CopyTo(_checkpoint, 0);
                CurCp = 1;
            }
        }
        else if (cp1 is not null)
        {
            blockA.CopyTo(_checkpoint, 0);
            CurCp = 1;
        }
        else
        {
            blockB.CopyTo(_checkpoint, 0);
            CurCp = 2;
        }

        CheckpointVer = BinaryPrimitives.ReadUInt64LittleEndian(_checkpoint.AsSpan(CpOffCheckpointVer));
        UserBlockCount = BinaryPrimitives.ReadUInt64LittleEndian(_checkpoint.AsSpan(CpOffUserBlockCount));
        TotalValidBlockCount = checked((uint)BinaryPrimitives.ReadUInt64LittleEndian(_checkpoint.AsSpan(CpOffValidBlockCount)));
        RsvdSegmentCount = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffRsvdSegmentCount));
        CkptFlags = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffCkptFlags));
        CpPackTotalBlockCount = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffPackTotalBlockCount));
        CpPackStartSum = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffPackStartSum));
        TotalValidNodeCount = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffValidNodeCount));
        TotalValidInodeCount = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffValidInodeCount));
        NextFreeNid = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffNextFreeNid));
        ChecksumOffset = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffChecksumOffset));
        ElapsedTime = BinaryPrimitives.ReadUInt64LittleEndian(_checkpoint.AsSpan(CpOffElapsedTime));
        for (var i = 0; i < 3; i++)
        {
            _curSegSegno[i] = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffCurDataSegno + i * 4));
            _curSegBlkoff[i] = BinaryPrimitives.ReadUInt16LittleEndian(_checkpoint.AsSpan(CpOffCurDataBlkoff + i * 2));
            _curSegSegno[i + 3] = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffCurNodeSegno + i * 4));
            _curSegBlkoff[i + 3] = BinaryPrimitives.ReadUInt16LittleEndian(_checkpoint.AsSpan(CpOffCurNodeBlkoff + i * 2));
        }

        for (var i = 0; i < _allocType.Length; i++)
        {
            _allocType[i] = _checkpoint[CpOffAllocType + i];
        }

        if ((CkptFlags & CpFlagCompactSum) == 0 && (CkptFlags & 1) == 0)
        {
            throw new FileSystemUnsupportedFeatureException("The sload planner requires an unmounted checkpoint.");
        }

        if ((CkptFlags & 1) == 0)
        {
            throw new FileSystemUnsupportedFeatureException("The sload planner requires a checkpoint with CP_UMOUNT_FLAG.");
        }

        if (CpPayload != 0)
        {
            throw new FileSystemUnsupportedFeatureException("The sload planner does not support checkpoint payload blocks.");
        }

        var sitVersionBytes = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffSitVerBitmapBytesize));
        var natVersionBytes = BinaryPrimitives.ReadUInt32LittleEndian(_checkpoint.AsSpan(CpOffNatVerBitmapBytesize));
        if ((CkptFlags & CpFlagLargeNatBitmap) != 0)
        {
            var chksumSize = ChecksumOffset == F2fsPlannerConstants.CheckpointMinimumChecksumOffset ? 4 : 0;
            var natOffset = CpOffVersionBitmap + chksumSize;
            var sitOffset = natOffset + (int)natVersionBytes;
            NatBitmap = _checkpoint.AsSpan(natOffset, (int)natVersionBytes).ToArray();
            SitBitmap = _checkpoint.AsSpan(sitOffset, (int)sitVersionBytes).ToArray();
        }
        else
        {
            SitBitmap = _checkpoint.AsSpan(CpOffVersionBitmap, (int)sitVersionBytes).ToArray();
            NatBitmap = _checkpoint.AsSpan(CpOffVersionBitmap + (int)sitVersionBytes, (int)natVersionBytes).ToArray();
        }

        Segments = new F2fsSloadSegment[SegmentCountMain];
        for (var i = 0; i < Segments.Length; i++)
        {
            Segments[i] = new F2fsSloadSegment();
        }
    }

    private uint? ValidateCheckpoint(uint cpAddr, byte[] block)
    {
        _device.ReadBlock(cpAddr, block);
        var total = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(CpOffPackTotalBlockCount));
        if (total == 0 || total > (uint)BlocksPerSeg)
        {
            return null;
        }

        var storedOffset = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(CpOffChecksumOffset));
        if (storedOffset + 4 > (uint)block.Length)
        {
            return null;
        }

        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan((int)storedOffset));
        if (F2fsPlannerChecksum.CheckpointChecksum(block) != storedCrc)
        {
            return null;
        }

        var version = BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(CpOffCheckpointVer));
        var second = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock((uint)(cpAddr + total - 1), second);
        if (BinaryPrimitives.ReadUInt64LittleEndian(second.AsSpan(CpOffCheckpointVer)) != version)
        {
            return null;
        }

        var secondOffset = BinaryPrimitives.ReadUInt32LittleEndian(second.AsSpan(CpOffChecksumOffset));
        if (secondOffset + 4 > (uint)second.Length || F2fsPlannerChecksum.CheckpointChecksum(second) != BinaryPrimitives.ReadUInt32LittleEndian(second.AsSpan((int)secondOffset)))
        {
            return null;
        }

        return (uint)version;
    }

    private void RestoreCursegSummaries()
    {
        var type = 0;
        if ((CkptFlags & CpFlagCompactSum) != 0)
        {
            ReadCompactedSummaries();
            type = F2fsPlannerConstants.NrCursegDataTypes;
        }

        for (; type < F2fsPlannerConstants.NrCursegTypes; type++)
        {
            ReadNormalSummaries(type);
        }
    }

    private void ReadCompactedSummaries()
    {
        var start = CpBlkaddr + (CurCp == 2 ? (uint)BlocksPerSeg : 0) + CpPackStartSum;
        var kaddr = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(start++, kaddr);
        kaddr.AsSpan(0, F2fsPlannerConstants.SummaryJournalSize).CopyTo(_curSegSum[0].AsSpan(F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize - F2fsPlannerConstants.SummaryJournalSize));
        kaddr.AsSpan(F2fsPlannerConstants.SummaryJournalSize, F2fsPlannerConstants.SummaryJournalSize).CopyTo(_curSegSum[2].AsSpan(F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize - F2fsPlannerConstants.SummaryJournalSize));
        var offset = 2 * F2fsPlannerConstants.SummaryJournalSize;
        for (var i = 0; i < F2fsPlannerConstants.NrCursegDataTypes; i++)
        {
            ResetCurseg(i);
            var blkOff = _allocType[i] == 1 ? BlocksPerSeg : _curSegBlkoff[i];
            if (blkOff > F2fsPlannerConstants.SummaryEntriesPerBlock)
            {
                throw new FileSystemCorruptedException("Compact summary block offset exceeds the summary entry count.");
            }

            for (var j = 0; j < blkOff; j++)
            {
                kaddr.AsSpan(offset, F2fsPlannerConstants.SummaryEntrySize).CopyTo(_curSegSum[i].AsSpan(j * F2fsPlannerConstants.SummaryEntrySize));
                offset += F2fsPlannerConstants.SummaryEntrySize;
                if (offset + F2fsPlannerConstants.SummaryEntrySize <= F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize)
                {
                    continue;
                }

                Array.Clear(kaddr);
                _device.ReadBlock(start++, kaddr);
                offset = 0;
            }
        }
    }

    private void ReadNormalSummaries(int type)
    {
        var packStart = CpBlkaddr + (CurCp == 2 ? (uint)BlocksPerSeg : 0);
        uint sumBlock;
        if (type < F2fsPlannerConstants.NrCursegDataTypes)
        {
            sumBlock = (uint)(packStart + CpPackTotalBlockCount - (F2fsPlannerConstants.NrCursegTypes + 1) + type);
        }
        else
        {
            sumBlock = (uint)(packStart + CpPackTotalBlockCount - (F2fsPlannerConstants.NrCursegNodeTypes + 1) + (type - F2fsPlannerConstants.NrCursegDataTypes));
        }

        _device.ReadBlock(sumBlock, _curSegSum[type]);
        ResetCurseg(type);
    }

    private void ResetCurseg(int type)
    {
        var sum = _curSegSum[type];
        sum.AsSpan(F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize).Clear();
        sum[F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize] = type < F2fsPlannerConstants.NrCursegDataTypes
            ? F2fsPlannerSummaryCodec.SummaryTypeData
            : F2fsPlannerSummaryCodec.SummaryTypeNode;
        var se = Segments[_curSegSegno[type]];
        se.Type = (byte)type;
        se.OrigType = (byte)type;
        se.Dirty = true;
    }

    private void LoadSitEntries()
    {
        FreeSegments = 0;
        for (uint segno = 0; segno < SegmentCountMain; segno++)
        {
            ReadSitEntryRaw(segno, out var vblocks, out var map, out var mtime);
            var se = Segments[segno];
            se.ValidBlocks = (ushort)(vblocks & 0x03FF);
            se.Type = (byte)(vblocks >> 10);
            se.OrigType = se.Type;
            map.CopyTo(se.CurValidMap, 0);
            se.Mtime = mtime;
            if (se.ValidBlocks == 0 && !IsCurSeg(segno))
            {
                FreeSegments++;
            }
        }

        var journalBase = F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize - F2fsPlannerConstants.SummaryJournalSize;
        var journal = _curSegSum[2];
        var nSits = BinaryPrimitives.ReadUInt16LittleEndian(journal.AsSpan(journalBase));
        for (var i = 0; i < nSits; i++)
        {
            var entryOffset = journalBase + 2 + i * 78;
            var segno = BinaryPrimitives.ReadUInt32LittleEndian(journal.AsSpan(entryOffset));
            if (segno >= SegmentCountMain)
            {
                throw new FileSystemCorruptedException("SIT journal references a segment outside the main area.");
            }

            var se = Segments[segno];
            var raw = journal.AsSpan(entryOffset + 4, F2fsPlannerConstants.SitEntrySize);
            var vblocks = BinaryPrimitives.ReadUInt16LittleEndian(raw);
            se.ValidBlocks = (ushort)(vblocks & 0x03FF);
            se.Type = (byte)(vblocks >> 10);
            se.OrigType = se.Type;
            raw.Slice(2, F2fsPlannerConstants.SitValidMapSize).CopyTo(se.CurValidMap);
            se.Mtime = BinaryPrimitives.ReadUInt64LittleEndian(raw[66..]);
        }
    }

    private void LoadNodeManager()
    {
        NidBitmap = new byte[(MaxNid + 7) / 8];
        SetBitMsb(0, NidBitmap);
        var journalBase = F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize - F2fsPlannerConstants.SummaryJournalSize;
        var journal = _curSegSum[0];
        var nNats = BinaryPrimitives.ReadUInt16LittleEndian(journal.AsSpan(journalBase));
        for (var i = 0; i < nNats; i++)
        {
            var entryOffset = journalBase + 2 + i * 13;
            var nid = BinaryPrimitives.ReadUInt32LittleEndian(journal.AsSpan(entryOffset));
            var blockAddress = BinaryPrimitives.ReadUInt32LittleEndian(journal.AsSpan(entryOffset + 9));
            if (blockAddress != 0 && nid < MaxNid)
            {
                SetBitMsb((int)nid, NidBitmap);
            }
        }

        var natBlock = new byte[F2fsPlannerConstants.BlockSize];
        for (uint nid = 0; nid < MaxNid; nid++)
        {
            if (nid % F2fsPlannerConstants.NatEntryPerBlock == 0)
            {
                _device.ReadBlock(CurrentNatAddr(nid), natBlock);
            }

            var offset = (int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize;
            if (BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(offset + 5)) != 0)
            {
                SetBitMsb((int)nid, NidBitmap);
            }
        }
    }

    internal bool IsCurSeg(uint segno)
    {
        for (var i = 0; i < _curSegSegno.Length; i++)
        {
            if (_curSegSegno[i] == segno)
            {
                return true;
            }
        }

        return false;
    }

    private uint CurrentNatAddr(uint nid)
    {
        var blockOff = nid / F2fsPlannerConstants.NatEntryPerBlock;
        var segOff = blockOff >> LogBlocksPerSeg;
        var blockAddr = NatBlkaddr + (segOff << (LogBlocksPerSeg + 1)) + (blockOff & (uint)(BlocksPerSeg - 1));
        if (TestBitMsb((int)blockOff, NatBitmap))
        {
            blockAddr += (uint)BlocksPerSeg;
        }

        return blockAddr;
    }

    private uint CurrentSitAddr(uint segno)
    {
        var blockOff = segno / F2fsPlannerConstants.SitEntryPerBlock;
        var blockAddr = SitBlkaddr + blockOff;
        if (TestBitMsb((int)blockOff, SitBitmap))
        {
            blockAddr += SitBlocks;
        }

        return blockAddr;
    }

    private void ReadSitEntryRaw(uint segno, out ushort vblocks, out byte[] map, out ulong mtime)
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(CurrentSitAddr(segno), block);
        var offset = (int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize;
        vblocks = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(offset));
        map = block.AsSpan(offset + 2, F2fsPlannerConstants.SitValidMapSize).ToArray();
        mtime = BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(offset + 66));
    }

    private (byte Version, uint Ino, uint BlockAddress) ReadNatEntry(uint nid)
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(CurrentNatAddr(nid), block);
        var offset = (int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize;
        return (block[offset], BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 1)), BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 5)));
    }

    private (byte Version, uint Ino, uint BlockAddr) GetNodeInfo(uint nid) => ReadNatEntry(nid);

    private void WriteNatEntry(uint nid, uint ino, uint blockAddress)
    {
        var addr = CurrentNatAddr(nid);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(addr, block);
        var offset = (int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize;
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 1), ino);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 5), blockAddress);
        _device.WriteBlock(addr, block);
    }

    private uint AllocateNid()
    {
        for (uint i = 0; i < MaxNid; i++)
        {
            if (!TestBitMsb((int)i, NidBitmap))
            {
                SetBitMsb((int)i, NidBitmap);
                return i;
            }
        }

        throw new InvalidOperationException("F2FS inode number space exhausted.");
    }

    private static void SetBitMsb(int bit, byte[] map) => map[bit >> 3] |= (byte)(1 << (7 - (bit & 7)));

    private static void ClearBitMsb(int bit, byte[] map) => map[bit >> 3] &= (byte)~(1 << (7 - (bit & 7)));

    private static bool TestBitMsb(int bit, ReadOnlySpan<byte> map) => (map[bit >> 3] & (1 << (7 - (bit & 7)))) != 0;

    private static void SetBitLe(int bit, Span<byte> map) => map[bit >> 3] |= (byte)(1 << (bit & 7));

    private static bool TestBitLe(int bit, ReadOnlySpan<byte> map) => (map[bit >> 3] & (1 << (bit & 7))) != 0;

    private static ushort ReadU16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static uint ReadU32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    private static ulong ReadU64(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);

    private static void WriteU16(Span<byte> data, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data[offset..], value);

    private static void WriteU32(Span<byte> data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data[offset..], value);

    private static void WriteU64(Span<byte> data, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(data[offset..], value);
}