using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Post-load verification/fix stage: the superblock version/timestamp update and the verification/fix pass that rebuilds quota files and rewrites the checkpoint when needed.
/// <para>装载后的校验/修复阶段：更新超级块版本/时间戳，以及必要时重建 quota 文件并重写 checkpoint。</para>
/// </summary>
internal sealed partial class F2fsSloadState
{
    private const int VersionFieldOffset = 1668;

    private const int VersionNameLength = 252;

    private const int SuperblockCrcOffset = 3068;

    private const uint CpFlagNoCrcRecovery = 0x0000_0200;

    private const uint InodeFlagImmutable = 0x0000_0010;

    private const uint InodeFlagNoAtime = 0x0000_0080;

    private const int QuotaFileSize = 1024 * 6;

    internal F2fsSloadState ApplyPostFsck()
    {
        if (_withAndroid)
        {
            ApplyAndroidSuperblockVersion();
        }

        if (!HasQuotaInodes())
        {
            return this;
        }

        var fresh = Load(_device);
        fresh._withAndroid = _withAndroid;
        fresh._kernelVersion = _kernelVersion;
        fresh._quotaRebuildTime = _quotaRebuildTime;
        fresh._quotaRebuildUid = _quotaRebuildUid;
        fresh._quotaRebuildGid = _quotaRebuildGid;
        fresh.RunQuotaFix();
        return fresh;
    }

    private bool HasQuotaInodes()
    {
        if ((FeatureWord & (uint)F2fsPlannerFeature.QuotaInode) == 0)
        {
            return false;
        }

        for (var i = 0; i < QfInos.Length; i++)
        {
            if (QfInos[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyAndroidSuperblockVersion()
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(0, block);
        var sb = block.AsSpan(F2fsPlannerConstants.SuperblockOffset, F2fsPlannerConstants.SuperblockSize).ToArray();
        var sbVersion = sb.AsSpan(VersionFieldOffset, 256).ToArray();
        TruncateVersion(sbVersion);
        var targetVersion = new byte[256];
        if (_kernelVersion is not null)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(_kernelVersion);
            var count = Math.Min(bytes.Length, VersionNameLength - 1);
            bytes.AsSpan(0, count).CopyTo(targetVersion);
        }
        else
        {
            sbVersion.CopyTo(targetVersion, 0);
        }

        var currentTime = (uint)ElapsedTime;
        var previousTime = BinaryPrimitives.ReadUInt32LittleEndian(sbVersion.AsSpan(VersionNameLength));
        var sameVersion = sbVersion.AsSpan(0, VersionNameLength).SequenceEqual(targetVersion.AsSpan(0, VersionNameLength));
        if (sameVersion && previousTime != 0 && currentTime > previousTime && currentTime - previousTime < 3600u * 24u * 30u)
        {
            return;
        }

        if (!sameVersion)
        {
            targetVersion.AsSpan(0, VersionNameLength).CopyTo(sb.AsSpan(VersionFieldOffset));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(VersionFieldOffset + VersionNameLength), currentTime);
        if ((FeatureWord & (uint)F2fsPlannerFeature.SuperblockChecksum) != 0)
        {
            var crc = F2fsPlannerChecksum.Crc32(F2fsPlannerConstants.SuperblockMagic, sb.AsSpan(0, SuperblockCrcOffset));
            BinaryPrimitives.WriteUInt32LittleEndian(sb.AsSpan(SuperblockCrcOffset), crc);
        }

        var outBlock = new byte[F2fsPlannerConstants.BlockSize];
        sb.CopyTo(outBlock, F2fsPlannerConstants.SuperblockOffset);
        _device.WriteBlock(0, outBlock);
        _device.WriteBlock(1, outBlock);
    }

    private static void TruncateVersion(byte[] version)
    {
        var index = 0;
        for (; index < VersionNameLength; index++)
        {
            if (version[index] == (byte)'\n')
            {
                break;
            }
        }

        Array.Clear(version, index, version.Length - index);
    }

    private void RunQuotaFix()
    {
        var measured = ComputeMeasuredQuota();
        var diskInfos = new F2fsSloadQuotaFileInfo?[3];
        var needsFix = false;
        for (var qtype = 0; qtype < 3; qtype++)
        {
            var ino = QfInos[qtype];
            if (ino == 0)
            {
                continue;
            }

            diskInfos[qtype] = ReadQuotaFileInfo(ino, qtype);
            if (!QuotaMatches(diskInfos[qtype], measured[qtype]))
            {
                needsFix = true;
            }
        }

        if (!needsFix)
        {
            return;
        }

        var preserveLimits = !_withAndroid;
        for (var qtype = 0; qtype < 3; qtype++)
        {
            var ino = QfInos[qtype];
            if (ino == 0 || QuotaMatches(diskInfos[qtype], measured[qtype]))
            {
                continue;
            }

            var diskInfo = diskInfos[qtype];
            if (preserveLimits && diskInfo is not null)
            {
                foreach (var pair in diskInfo.Entries)
                {
                    if (!measured[qtype].TryGetValue(pair.Key, out var entry))
                    {
                        entry = new F2fsSloadQuotaEntry { Id = pair.Key };
                        measured[qtype][pair.Key] = entry;
                    }

                    entry.CopyLimitsFrom(pair.Value);
                }
            }

            RebuildQuotaFile(ino, qtype, measured[qtype]);
        }

        DuplicateCheckpoint();
        CurCp = 1;
        WriteAllSitEntries();
        WriteFixCheckpoint();
    }

    private Dictionary<uint, F2fsSloadQuotaEntry>[] ComputeMeasuredQuota()
    {
        var dicts = new Dictionary<uint, F2fsSloadQuotaEntry>[]
        {
            new(),
            new(),
            new(),
        };
        var block = new byte[F2fsPlannerConstants.NodeSize];
        for (uint nid = 0; nid < MaxNid; nid++)
        {
            var nat = ReadNatEntry(nid);
            if (nat.Ino != nid || nat.BlockAddress == 0 || nid < 3 || nid == NodeIno || nid == MetaIno)
            {
                continue;
            }

            if (nid == QfInos[0] || nid == QfInos[1] || nid == QfInos[2])
            {
                continue;
            }

            _device.ReadBlock(nat.BlockAddress, block);
            if (ReadU32(block, F2fsPlannerConstants.FooterNidOffset) != nid || ReadU32(block, F2fsPlannerConstants.FooterInoOffset) != nid)
            {
                continue;
            }

            var blocks = ReadU64(block, 24);
            var space = blocks > 0 ? (blocks - 1) * F2fsPlannerConstants.BlockSize : 0ul;
            AddUsage(dicts[0], ReadU32(block, 4), space);
            AddUsage(dicts[1], ReadU32(block, 8), space);
            AddUsage(dicts[2], ReadU32(block, 364), space);
        }

        return dicts;
    }

    private static void AddUsage(Dictionary<uint, F2fsSloadQuotaEntry> dict, uint id, ulong space)
    {
        if (!dict.TryGetValue(id, out var entry))
        {
            entry = new F2fsSloadQuotaEntry { Id = id };
            dict[id] = entry;
        }

        entry.CurSpace += space;
        entry.CurInodes += 1;
    }

    private F2fsSloadQuotaFileInfo? ReadQuotaFileInfo(uint ino, int qtype)
    {
        try
        {
            var file = ReadInodeFile(ino);
            return F2fsSloadQuotaFile.TryParse(file, qtype, out var info) ? info : null;
        }
        catch (Exception ex) when (ex is FileSystemCorruptedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool QuotaMatches(F2fsSloadQuotaFileInfo? disk, Dictionary<uint, F2fsSloadQuotaEntry> measured)
    {
        if (disk is null)
        {
            return false;
        }

        var ids = new HashSet<uint>(disk.Entries.Keys);
        ids.UnionWith(measured.Keys);
        foreach (var id in ids)
        {
            var hasMeasured = measured.TryGetValue(id, out var measuredEntry);
            var hasDisk = disk.Entries.TryGetValue(id, out var diskEntry);
            var measuredInodes = hasMeasured ? measuredEntry!.CurInodes : 0ul;
            var measuredSpace = hasMeasured ? measuredEntry!.CurSpace : 0ul;
            var diskInodes = hasDisk ? diskEntry!.CurInodes : 0ul;
            var diskSpace = hasDisk ? diskEntry!.CurSpace : 0ul;
            if (measuredInodes != diskInodes || measuredSpace != diskSpace)
            {
                return false;
            }
        }

        return true;
    }

    private byte[] ReadInodeFile(uint ino)
    {
        var info = GetNodeInfo(ino);
        if (info.BlockAddr == 0)
        {
            throw new FileSystemCorruptedException("F2FS quota inode has no node block.");
        }

        var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(info.BlockAddr, inodeBlock);
        var size = (long)ReadU64(inodeBlock, 16);
        if (size < 0 || size > 64L * 1024 * 1024)
        {
            throw new FileSystemCorruptedException("F2FS quota inode size is out of range.");
        }

        var data = new byte[size];
        var blockCount = (int)((size + F2fsPlannerConstants.BlockSize - 1) / F2fsPlannerConstants.BlockSize);
        for (var logical = 0; logical < blockCount; logical++)
        {
            var dnode = GetDnode(inodeBlock, info.BlockAddr, ino, (uint)logical, false);
            var address = dnode.DataBlockAddr;
            if (address == 0 || address == NewAddress || address == CompressAddress)
            {
                continue;
            }

            var block = new byte[F2fsPlannerConstants.BlockSize];
            _device.ReadBlock(address, block);
            var offset = logical * F2fsPlannerConstants.BlockSize;
            var count = Math.Min(F2fsPlannerConstants.BlockSize, data.Length - offset);
            Array.Copy(block, 0, data, offset, count);
        }

        return data;
    }

    private void RebuildQuotaFile(uint ino, int qtype, Dictionary<uint, F2fsSloadQuotaEntry> entries)
    {
        ReleaseQuotaInode(ino);
        RebuildQuotaInode(ino);
        SetInodeSize(ino, 0);
        var now = _quotaRebuildTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var bytes = F2fsSloadQuotaFile.Build(qtype, entries.Values, now);
        var written = WriteData(ino, bytes, bytes.Length, 0, F2fsSloadWriteMode.Normal);
        if (written != (ulong)bytes.Length)
        {
            throw new InvalidOperationException("F2FS quota file write length mismatch.");
        }

        SetInodeSize(ino, bytes.Length);
    }

    private void SetInodeSize(uint ino, long size)
    {
        var info = GetNodeInfo(ino);
        if (info.BlockAddr == 0)
        {
            throw new FileSystemCorruptedException("F2FS quota inode has no node block after rebuild.");
        }

        var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(info.BlockAddr, inodeBlock);
        WriteU64(inodeBlock, 16, (ulong)size);
        UpdateInodeBlock(inodeBlock, info.BlockAddr);
    }

    private void RebuildQuotaInode(uint ino)
    {
        var inode = new byte[F2fsPlannerConstants.NodeSize];
        var time = _quotaRebuildTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var timeValue = unchecked((uint)time);
        WriteU16(inode, 0, 0x8180);
        WriteU32(inode, 4, _quotaRebuildUid);
        WriteU32(inode, 8, _quotaRebuildGid);
        WriteU32(inode, 12, 1);
        WriteU64(inode, 16, QuotaFileSize);
        WriteU64(inode, 24, 1);
        WriteU64(inode, 32, timeValue);
        WriteU64(inode, 40, timeValue);
        WriteU64(inode, 48, timeValue);
        WriteU32(inode, 72, 0);
        inode[3] = 0;
        WriteU32(inode, 76, 0);
        WriteU32(inode, 80, InodeFlagImmutable | InodeFlagNoAtime);
        WriteU32(inode, 84, 0);
        WriteU32(inode, 88, 0);
        if ((FeatureWord & (uint)F2fsPlannerFeature.ExtraAttr) != 0)
        {
            inode[3] |= InlineExtraAttrFlag;
            WriteU16(inode, F2fsPlannerConstants.ExtraIsizeOffset, F2fsPlannerInodeCodec.CalcExtraIsize((F2fsPlannerFeature)FeatureWord));
        }

        if ((FeatureWord & (uint)F2fsPlannerFeature.ProjectQuota) != 0)
        {
            WriteU32(inode, 364, 0);
        }

        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeCrtime) != 0)
        {
            WriteU64(inode, 372, timeValue);
        }

        WriteU32(inode, F2fsPlannerConstants.FooterNidOffset, ino);
        WriteU32(inode, F2fsPlannerConstants.FooterInoOffset, ino);
        WriteU64(inode, F2fsPlannerConstants.FooterCpVersionOffset, CheckpointVer);
        var oldInfo = GetNodeInfo(ino);
        var version = oldInfo.Ino == ino ? oldInfo.Version : (byte)0;
        var blockAddress = 0u;
        ReserveNewBlock(ref blockAddress, ino, version, 0, (int)F2fsPlannerCursegType.HotNode, true);
        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeChecksum) != 0)
        {
            WriteU32(inode, F2fsPlannerConstants.InodeChecksumOffset, F2fsPlannerChecksum.InodeChecksum(ChecksumSeed, inode));
        }

        _device.WriteBlock(blockAddress, inode);
        WriteNatEntry(ino, ino, blockAddress);
        SetBitMsb((int)ino, NidBitmap);
    }

    private void ReleaseQuotaInode(uint ino)
    {
        var info = GetNodeInfo(ino);
        if (info.BlockAddr == 0)
        {
            return;
        }

        var inode = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(info.BlockAddr, inode);
        TotalValidInodeCount--;
        TotalValidNodeCount--;
        TotalValidBlockCount--;
        ReleaseBlockBits(info.BlockAddr);
        var xattrNid = ReadU32(inode, 76);
        if (xattrNid != 0)
        {
            var xattrInfo = GetNodeInfo(xattrNid);
            TotalValidNodeCount--;
            TotalValidBlockCount--;
            if (xattrInfo.BlockAddr != 0)
            {
                ReleaseBlockBits(xattrInfo.BlockAddr);
            }

            NullifyNat(xattrNid);
        }

        if ((inode[3] & (InlineDataFlag | InlineDentryFlag)) == 0)
        {
            var addressCount = AddrsPerInode(inode);
            var addressOffset = FirstAddressOffset(inode);
            for (var i = 0; i < addressCount; i++)
            {
                var address = ReadU32(inode, addressOffset + i * 4);
                if (address == 0)
                {
                    continue;
                }

                TotalValidBlockCount--;
                if (address == NewAddress || address == CompressAddress)
                {
                    continue;
                }

                ReleaseBlockBits(address);
            }
        }

        const int inodeNidArrayOffset = F2fsPlannerConstants.InodeAddrOffset + F2fsPlannerConstants.DefAddrsPerInode * 4;
        for (var i = 0; i < 5; i++)
        {
            var nid = ReadU32(inode, inodeNidArrayOffset + i * 4);
            if (nid == 0)
            {
                continue;
            }

            if (i < 2)
            {
                ReleaseDnode(nid);
            }
            else if (i < 4)
            {
                ReleaseIndirect(nid, 1);
            }
            else
            {
                ReleaseIndirect(nid, 2);
            }
        }

        NullifyNat(ino);
    }

    private void ReleaseDnode(uint nid)
    {
        var info = GetNodeInfo(nid);
        if (info.BlockAddr == 0)
        {
            return;
        }

        var node = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(info.BlockAddr, node);
        TotalValidNodeCount--;
        TotalValidBlockCount--;
        ReleaseBlockBits(info.BlockAddr);
        const int addrsPerBlock = 1018;
        for (var i = 0; i < addrsPerBlock; i++)
        {
            var address = ReadU32(node, i * 4);
            if (address == 0)
            {
                continue;
            }

            TotalValidBlockCount--;
            if (address == NewAddress || address == CompressAddress)
            {
                continue;
            }

            ReleaseBlockBits(address);
        }

        NullifyNat(nid);
    }

    private void ReleaseIndirect(uint nid, int depth)
    {
        var info = GetNodeInfo(nid);
        if (info.BlockAddr == 0)
        {
            return;
        }

        var node = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(info.BlockAddr, node);
        TotalValidNodeCount--;
        TotalValidBlockCount--;
        ReleaseBlockBits(info.BlockAddr);
        const int nidsPerBlock = 1018;
        for (var i = 0; i < nidsPerBlock; i++)
        {
            var child = ReadU32(node, i * 4);
            if (child == 0)
            {
                continue;
            }

            if (depth == 1)
            {
                ReleaseDnode(child);
            }
            else
            {
                ReleaseIndirect(child, 1);
            }
        }

        NullifyNat(nid);
    }

    private void ReleaseBlockBits(uint blockAddress)
    {
        var segno = (blockAddress - MainBlkaddr) >> LogBlocksPerSeg;
        var offset = (int)((blockAddress - MainBlkaddr) & (uint)(BlocksPerSeg - 1));
        var se = Segments[segno];
        if (se.ValidBlocks == 0)
        {
            return;
        }

        se.ValidBlocks--;
        ClearBitMsb(offset, se.CurValidMap);
        se.Dirty = true;
    }

    private void NullifyNat(uint nid)
    {
        var address = CurrentNatAddr(nid);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        _device.ReadBlock(address, block);
        var offset = (int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize;
        if (nid == NodeIno || nid == MetaIno)
        {
            WriteU32(block, offset + 5, 1);
        }
        else
        {
            Array.Clear(block, offset, F2fsPlannerConstants.NatEntrySize);
        }

        _device.WriteBlock(address, block);
    }

    private void WriteAllSitEntries()
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        for (uint segno = 0; segno < SegmentCountMain; segno++)
        {
            var se = Segments[segno];
            var address = CurrentSitAddr(segno);
            _device.ReadBlock(address, block);
            var offset = (int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize;
            WriteU16(block, offset, (ushort)((se.Type << 10) | se.ValidBlocks));
            se.CurValidMap.CopyTo(block.AsSpan(offset + 2));
            _device.WriteBlock(address, block);
        }
    }

    private void WriteFixCheckpoint()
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

        var cpBlocks = (flags & 1) != 0 ? 8u : 5u;
        var packTotal = cpBlocks + orphanBlocks + CpPayload;
        WriteU32(_checkpoint, CpOffPackTotalBlockCount, packTotal);
        flags = UpdateNatBitsFlags(flags, packTotal);
        flags |= CpFlagNoCrcRecovery;
        WriteU32(_checkpoint, CpOffCkptFlags, flags);
        WriteU32(_checkpoint, CpOffChecksumOffset, checksumOffset);
        ChecksumOffset = checksumOffset;
        WriteU32(_checkpoint, CpOffFreeSegmentCount, GetFreeSegments());
        WriteU64(_checkpoint, CpOffValidBlockCount, TotalValidBlockCount);
        WriteU32(_checkpoint, CpOffValidNodeCount, TotalValidNodeCount);
        WriteU32(_checkpoint, CpOffValidInodeCount, TotalValidInodeCount);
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
        }

        if ((flags & CpFlagNatBits) != 0)
        {
            WriteNatBits(CurCp);
        }

        _device.WriteBlock(cpBlockNo, _checkpoint);
        CkptFlags = flags;
    }
}