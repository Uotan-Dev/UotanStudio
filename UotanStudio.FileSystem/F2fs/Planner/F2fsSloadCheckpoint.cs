using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Checkpoint, journal, SIT and curseg persistence of the tree-loading stage.
/// <para>目录树装载阶段的 checkpoint、日志、SIT 与 curseg 持久化。</para>
/// </summary>
internal sealed partial class F2fsSloadState
{
    private const int JournalBaseOffset = F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize - F2fsPlannerConstants.SummaryJournalSize;

    internal void FlushJournalEntries()
    {
        var nats = FlushNatJournalEntries();
        var sits = FlushSitJournalEntries();
        if (nats != 0 || sits != 0)
        {
            WriteCheckpoints();
        }
    }

    private int FlushNatJournalEntries()
    {
        var journal = _curSegSum[0];
        var count = BinaryPrimitives.ReadUInt16LittleEndian(journal.AsSpan(JournalBaseOffset));
        var natBlock = new byte[F2fsPlannerConstants.BlockSize];
        for (var i = 0; i < count; i++)
        {
            var entryOffset = JournalBaseOffset + 2 + i * 13;
            var nid = ReadU32(journal, entryOffset);
            var natAddress = CurrentNatAddr(nid);
            _device.ReadBlock(natAddress, natBlock);
            var offset = (int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize;
            journal.AsSpan(entryOffset + 4, F2fsPlannerConstants.NatEntrySize).CopyTo(natBlock.AsSpan(offset));
            _device.WriteBlock(natAddress, natBlock);
        }

        WriteU16(journal, JournalBaseOffset, 0);
        return count;
    }

    private int FlushSitJournalEntries()
    {
        var journal = _curSegSum[2];
        var count = BinaryPrimitives.ReadUInt16LittleEndian(journal.AsSpan(JournalBaseOffset));
        var sitBlock = new byte[F2fsPlannerConstants.BlockSize];
        for (var i = 0; i < count; i++)
        {
            var entryOffset = JournalBaseOffset + 2 + i * 78;
            var segno = ReadU32(journal, entryOffset);
            var se = Segments[segno];
            var sitAddress = CurrentSitAddr(segno);
            _device.ReadBlock(sitAddress, sitBlock);
            var offset = (int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize;
            WriteU16(sitBlock, offset, (ushort)((se.Type << 10) | se.ValidBlocks));
            se.CurValidMap.CopyTo(sitBlock.AsSpan(offset + 2));
            WriteU64(sitBlock, offset + 66, se.Mtime);
            _device.WriteBlock(sitAddress, sitBlock);
        }

        WriteU16(journal, JournalBaseOffset, 0);
        return count;
    }

    internal uint GetFreeSegments()
    {
        var free = 0u;
        for (uint segno = 0; segno < SegmentCountMain; segno++)
        {
            var se = Segments[segno];
            if (se.ValidBlocks == 0 && !IsCurSeg(segno))
            {
                free++;
            }
        }

        return free;
    }

    private void DuplicateCheckpoint()
    {
        if (CpBackuped)
        {
            return;
        }

        var segSize = (uint)BlocksPerSeg;
        uint source;
        uint destination;
        if (CurCp == 1)
        {
            source = CpBlkaddr;
            destination = source + segSize;
        }
        else
        {
            destination = CpBlkaddr;
            source = destination + segSize;
        }

        var buffer = new byte[F2fsPlannerConstants.BlockSize];
        for (var i = 0u; i < segSize; i++)
        {
            _device.ReadBlock(source + i, buffer);
            _device.WriteBlock(destination + i, buffer);
        }

        CpBackuped = true;
    }

    internal void WriteCheckpoints()
    {
        DuplicateCheckpoint();
        CurCp = 1;
        WriteCheckpoint();
    }

    private uint UpdateNatBitsFlags(uint flags, uint packTotalBlockCount)
    {
        var natBitsBytes = SegmentCountNat << 5;
        var natBitsBlocks = ((natBitsBytes << 1) + 8 + (uint)F2fsPlannerConstants.BlockSize - 1) >> F2fsPlannerConstants.BlockSizeBits;
        if (packTotalBlockCount <= (1u << LogBlocksPerSeg) - natBitsBlocks)
        {
            flags |= CpFlagNatBits;
        }
        else
        {
            flags &= ~CpFlagNatBits;
        }

        return flags;
    }

    internal void WriteCheckpoint()
    {
        var currentFlags = ReadU32(_checkpoint, CpOffCkptFlags);
        var flags = 1u;
        var orphanBlocks = 0u;
        if ((currentFlags & CpFlagOrphanPresent) != 0)
        {
            orphanBlocks = CpPackStartSum - 1;
            flags |= CpFlagOrphanPresent;
        }

        if ((currentFlags & CpFlagTrimmed) != 0)
        {
            flags |= CpFlagTrimmed;
        }

        if ((currentFlags & CpFlagDisabled) != 0)
        {
            flags |= CpFlagDisabled;
        }

        uint checksumOffset;
        if ((currentFlags & CpFlagLargeNatBitmap) != 0)
        {
            flags |= CpFlagLargeNatBitmap;
            checksumOffset = F2fsPlannerConstants.CheckpointMinimumChecksumOffset;
        }
        else
        {
            checksumOffset = F2fsPlannerConstants.CheckpointChecksumOffset;
        }

        ChecksumOffset = checksumOffset;
        WriteU32(_checkpoint, CpOffFreeSegmentCount, GetFreeSegments());
        WriteU64(_checkpoint, CpOffValidBlockCount, TotalValidBlockCount);
        WriteU32(_checkpoint, CpOffValidNodeCount, TotalValidNodeCount);
        WriteU32(_checkpoint, CpOffValidInodeCount, TotalValidInodeCount);
        var packTotal = 8 + orphanBlocks + CpPayload;
        WriteU32(_checkpoint, CpOffPackTotalBlockCount, packTotal);
        flags = UpdateNatBitsFlags(flags, packTotal);
        WriteU32(_checkpoint, CpOffCkptFlags, flags);
        WriteU32(_checkpoint, CpOffChecksumOffset, checksumOffset);
        var crc = F2fsPlannerChecksum.CheckpointChecksum(_checkpoint);
        WriteU32(_checkpoint, (int)checksumOffset, crc);

        var cpBlockNo = CpBlkaddr + (CurCp == 2 ? (uint)BlocksPerSeg : 0);
        _device.WriteBlock(cpBlockNo++, _checkpoint);
        cpBlockNo += CpPayload;
        cpBlockNo += orphanBlocks;
        for (var i = 0; i < F2fsPlannerConstants.NrCursegTypes; i++)
        {
            if ((flags & 1) == 0 && i >= F2fsPlannerConstants.NrCursegDataTypes)
            {
                continue;
            }

            _device.WriteBlock(cpBlockNo++, _curSegSum[i]);
            if (!IsReadOnly)
            {
                _device.WriteBlock(SsaBlkaddr + _curSegSegno[i], _curSegSum[i]);
            }
        }

        if ((flags & CpFlagNatBits) != 0)
        {
            WriteNatBits(CurCp);
        }

        _device.WriteBlock(cpBlockNo, _checkpoint);
        CkptFlags = flags;
    }

    private void WriteNatBits(int set)
    {
        var natBlocks = SegmentCountNat << (LogBlocksPerSeg - 1);
        var natBitsBytes = natBlocks >> 3;
        var natBitsBlocks = ((natBitsBytes << 1) + 8 + (uint)F2fsPlannerConstants.BlockSize - 1) >> F2fsPlannerConstants.BlockSizeBits;
        var natBits = new byte[checked((int)(natBitsBlocks * F2fsPlannerConstants.BlockSize))];
        var fullOffset = 8;
        var emptyOffset = 8 + (int)natBitsBytes;
        var natBlock = new byte[F2fsPlannerConstants.BlockSize];
        for (uint i = 0; i < natBlocks; i++)
        {
            var segOff = i >> LogBlocksPerSeg;
            var blockAddress = NatBlkaddr + (segOff << (LogBlocksPerSeg + 1)) + (i & (uint)(BlocksPerSeg - 1));
            if (i < NatBlocks && TestBitMsb((int)i, NatBitmap))
            {
                blockAddress += (uint)BlocksPerSeg;
            }

            _device.ReadBlock(blockAddress, natBlock);
            var valid = 0;
            for (var j = 0; j < F2fsPlannerConstants.NatEntryPerBlock; j++)
            {
                if ((i == 0 && j == 0) || ReadU32(natBlock, j * F2fsPlannerConstants.NatEntrySize + 5) != 0)
                {
                    valid++;
                }
            }

            if (valid == 0)
            {
                SetBitLe((int)i, natBits.AsSpan(emptyOffset));
            }
            else if (valid == F2fsPlannerConstants.NatEntryPerBlock)
            {
                SetBitLe((int)i, natBits.AsSpan(fullOffset));
            }
        }

        var version = ReadU64(_checkpoint, CpOffCheckpointVer);
        var storedCrc = ReadU32(_checkpoint, (int)ChecksumOffset);
        WriteU64(natBits, 0, version | ((ulong)storedCrc << 32));
        var start = Segment0Blkaddr + ((uint)set << LogBlocksPerSeg) - natBitsBlocks;
        for (var i = 0u; i < natBitsBlocks; i++)
        {
            _device.WriteBlock(start + i, natBits.AsSpan((int)(i * F2fsPlannerConstants.BlockSize), F2fsPlannerConstants.BlockSize));
        }
    }

    internal void MoveCursegInfo(uint from, int left)
    {
        for (var i = 0; i < F2fsPlannerConstants.NrCursegTypes; i++)
        {
            MoveOneCursegInfo(from, left, i);
        }
    }

    private void MoveOneCursegInfo(uint from, int left, int type)
    {
        if (IsReadOnly)
        {
            if (type != (int)F2fsPlannerCursegType.HotData && type != (int)F2fsPlannerCursegType.HotNode)
            {
                return;
            }

            var roLeft = type == (int)F2fsPlannerCursegType.HotData ? 0 : 1;
            var roFrom = type == (int)F2fsPlannerCursegType.HotData ? MainBlkaddr : EndBlockAddr;
            var roTo = roFrom;
            if (!FindNextFreeBlock(ref roTo, roLeft, type, false))
            {
                throw new F2fsPlannerCapacityExceededException("F2FS image has no free block for the current RO segment.");
            }

            _curSegSegno[type] = (roTo - MainBlkaddr) >> LogBlocksPerSeg;
            _curSegBlkoff[type] = (ushort)((roTo - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
            _allocType[type] = 1;
            var readSummary = new byte[F2fsPlannerConstants.BlockSize];
            _device.ReadBlock(SsaBlkaddr + _curSegSegno[type], readSummary);
            Array.Copy(readSummary, 0, _curSegSum[type], 0, F2fsPlannerConstants.SummaryEntriesPerBlock * F2fsPlannerConstants.SummaryEntrySize);
            ResetCurseg(type);
            return;
        }

        _device.WriteBlock(SsaBlkaddr + _curSegSegno[type], _curSegSum[type]);
        var to = from;
        if (!FindNextFreeBlock(ref to, left, type, false))
        {
            throw new F2fsPlannerCapacityExceededException("F2FS image has no free block for the current segment.");
        }

        _curSegSegno[type] = (to - MainBlkaddr) >> LogBlocksPerSeg;
        _curSegBlkoff[type] = (ushort)((to - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
        _allocType[type] = 1;
        var newSummary = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(SsaBlkaddr + _curSegSegno[type], newSummary);
        Array.Copy(newSummary, 0, _curSegSum[type], 0, F2fsPlannerConstants.SummaryEntriesPerBlock * F2fsPlannerConstants.SummaryEntrySize);
        ResetCurseg(type);
    }

    internal void ZeroJournalEntries()
    {
        for (var i = 0; i < F2fsPlannerConstants.NrCursegTypes; i++)
        {
            WriteU16(_curSegSum[i], JournalBaseOffset, 0);
        }
    }

    internal void WriteCursegInfo()
    {
        for (var i = 0; i < F2fsPlannerConstants.NrCursegTypes; i++)
        {
            _checkpoint[CpOffAllocType + i] = _allocType[i];
        }

        for (var i = 0; i < 3; i++)
        {
            WriteU32(_checkpoint, CpOffCurDataSegno + i * 4, _curSegSegno[i]);
            WriteU16(_checkpoint, CpOffCurDataBlkoff + i * 2, _curSegBlkoff[i]);
            WriteU32(_checkpoint, CpOffCurNodeSegno + i * 4, _curSegSegno[i + 3]);
            WriteU16(_checkpoint, CpOffCurNodeBlkoff + i * 2, _curSegBlkoff[i + 3]);
        }
    }

    internal void FlushSitEntries()
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        for (uint segno = 0; segno < SegmentCountMain; segno++)
        {
            var se = Segments[segno];
            if (!se.Dirty)
            {
                continue;
            }

            var address = CurrentSitAddr(segno);
            _device.ReadBlock(address, block);
            var offset = (int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize;
            WriteU16(block, offset, (ushort)((se.Type << 10) | se.ValidBlocks));
            se.CurValidMap.CopyTo(block.AsSpan(offset + 2));
            _device.WriteBlock(address, block);
        }
    }

    private void SetSectionType(uint segno, int type)
    {
        if (SegsPerSec == 1)
        {
            return;
        }

        for (var i = 0; i < SegsPerSec; i++)
        {
            var se = Segments[segno + i];
            se.Type = (byte)type;
            se.OrigType = (byte)type;
            se.Dirty = true;
        }
    }

    private uint StartBlock(uint segno) => MainBlkaddr + (segno << LogBlocksPerSeg);

    private bool FindNextFreeBlock(ref uint to, int left, int wantType, bool newSec)
    {
        var endBlkaddr = ((uint)SegmentCountMain << LogBlocksPerSeg) + MainBlkaddr;
        if (to > 0)
        {
            to -= (uint)left;
        }

        var notEnough = FreeSegments <= RsvdSegmentCount + 1;
        while (to >= MainBlkaddr && to < endBlkaddr)
        {
            var segno = (to - MainBlkaddr) >> LogBlocksPerSeg;
            var offset = (int)((to - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
            var se = Segments[segno];
            if (se.ValidBlocks == BlocksPerSeg)
            {
                to = left != 0 ? StartBlock(segno) - 1 : StartBlock(segno + 1);
                continue;
            }

            if ((FeatureWord & (uint)F2fsPlannerFeature.ReadOnly) == 0 && IsCurSeg(segno))
            {
                to = left != 0 ? StartBlock(segno) - 1 : StartBlock(segno + 1);
                continue;
            }

            if (se.ValidBlocks == 0 && notEnough)
            {
                to = left != 0 ? StartBlock(segno) - 1 : StartBlock(segno + 1);
                continue;
            }

            if (se.ValidBlocks == 0 && segno % (uint)SegsPerSec == 0)
            {
                var i = 1;
                for (; i < SegsPerSec; i++)
                {
                    if (Segments[segno + i].ValidBlocks != 0)
                    {
                        break;
                    }
                }

                if (i == SegsPerSec)
                {
                    SetSectionType(segno, wantType);
                    return true;
                }
            }

            if (se.Type != wantType)
            {
                to = left != 0 ? StartBlock(segno) - 1 : StartBlock(segno + 1);
                continue;
            }

            if (!newSec && !TestBitMsb(offset, se.CurValidMap))
            {
                return true;
            }

            to = left != 0 ? to - 1 : to + 1;
        }

        return false;
    }

    private void ReserveNewBlock(ref uint to, uint nid, byte version, ushort ofs, int type, bool isInode)
    {
        var oldBlockAddress = to;
        var isNode = type >= F2fsPlannerConstants.NrCursegDataTypes;
        if (oldBlockAddress == 0)
        {
            if ((ulong)TotalValidBlockCount >= UserBlockCount)
            {
                throw new F2fsPlannerCapacityExceededException("F2FS image has no free user blocks for the sload tree.");
            }

            if (isNode && TotalValidNodeCount >= TotalNodeCount)
            {
                throw new F2fsPlannerCapacityExceededException("F2FS image has no free node blocks for the sload tree.");
            }
        }

        var blockAddress = MainBlkaddr;
        var scanLeft = 0;
        if (IsReadOnly)
        {
            if (isNode)
            {
                type = (int)F2fsPlannerCursegType.HotNode;
                blockAddress = EndBlockAddr;
                scanLeft = 1;
            }
            else
            {
                type = (int)F2fsPlannerCursegType.HotData;
                blockAddress = MainBlkaddr;
                scanLeft = 0;
            }
        }

        if (!FindNextFreeBlock(ref blockAddress, scanLeft, type, false))
        {
            throw new F2fsPlannerCapacityExceededException("F2FS image has no free block for the sload tree.");
        }

        var segno = (blockAddress - MainBlkaddr) >> LogBlocksPerSeg;
        var offset = (int)((blockAddress - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
        var se = Segments[segno];
        se.Type = (byte)type;
        se.OrigType = (byte)type;
        if (se.ValidBlocks == 0)
        {
            FreeSegments--;
        }

        se.ValidBlocks++;
        SetBitMsb(offset, se.CurValidMap);
        if (oldBlockAddress == 0)
        {
            TotalValidBlockCount++;
            if (isNode)
            {
                TotalValidNodeCount++;
                if (isInode)
                {
                    TotalValidInodeCount++;
                }
            }
        }

        se.Dirty = true;
        to = blockAddress;
        UpdateSumEntry(blockAddress, nid, version, ofs);
    }

    private void UpdateSumEntry(uint blockAddress, uint nid, byte version, ushort ofsInNode)
    {
        if (IsReadOnly)
        {
            return;
        }

        var segno = (blockAddress - MainBlkaddr) >> LogBlocksPerSeg;
        var offset = (int)((blockAddress - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
        var se = Segments[segno];
        var sumBlock = GetSumBlockForSegment(segno);
        var entryOffset = offset * F2fsPlannerConstants.SummaryEntrySize;
        WriteU32(sumBlock, entryOffset, nid);
        sumBlock[entryOffset + 4] = version;
        WriteU16(sumBlock, entryOffset + 5, ofsInNode);
        sumBlock[F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize] = se.Type >= F2fsPlannerConstants.NrCursegDataTypes
            ? F2fsPlannerSummaryCodec.SummaryTypeNode
            : F2fsPlannerSummaryCodec.SummaryTypeData;
        _device.WriteBlock(SsaBlkaddr + segno, sumBlock);
    }

    private byte[] GetSumBlockForSegment(uint segno)
    {
        for (var i = 0; i < F2fsPlannerConstants.NrCursegNodeTypes; i++)
        {
            if (_curSegSegno[F2fsPlannerConstants.NrCursegDataTypes + i] == segno)
            {
                return _curSegSum[F2fsPlannerConstants.NrCursegDataTypes + i];
            }
        }

        for (var i = 0; i < F2fsPlannerConstants.NrCursegDataTypes; i++)
        {
            if (_curSegSegno[i] == segno)
            {
                return _curSegSum[i];
            }
        }

        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(SsaBlkaddr + segno, block);
        return block;
    }
}