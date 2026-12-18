using System.Buffers.Binary;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed class F2fsMaintenanceRepairer
{
    private static readonly HashSet<string> MetadataFixedCodes =
    [
        "SuperblockCopiesDiffer",
        "SuperblockChecksumMismatch",
        "SuperblockMagicMissing",
        "SuperblockInvalid",
        "SuperblockSegmentCountMismatch",
        "SuperblockAreaAddressesInvalid",
        "SuperblockBlockCountMismatch",
        "SuperblockRootInvalid",
        "SuperblockCheckpointPayloadInvalid",
        "SuperblockCheckpointSegmentCountInvalid",
        "CheckpointPackInvalid",
        "CheckpointRecovered",
        "CheckpointSummaryStartInvalid",
        "CheckpointSummaryLayoutInvalid",
        "CheckpointNotUnmounted",
        "CheckpointErrorFlags",
        "CheckpointBitmapSizeMismatch",
        "CheckpointBitmapAreaOverflow",
        "SummaryTypeInvalid",
        "NatBitsLayoutInvalid",
        "NatBitsChecksumMismatch",
        "OrphanFlagWithoutBlocks",
        "OrphanBlockCountInvalid",
        "OrphanEntryCountInvalid",
        "OrphanInodeInvalid",
        "OrphanInodeDuplicate",
        "OrphanListed",
        "NatJournalInvalid",
        "NatJournalNidInvalid",
        "NatJournalDuplicate",
        "SitJournalInvalid",
        "SitJournalSegmentInvalid",
        "SitJournalDuplicate",
        "CheckpointValidBlockCountMismatch",
        "CheckpointValidNodeCountMismatch",
        "CheckpointValidInodeCountMismatch",
        "CheckpointFreeSegmentCountMismatch",
        "CheckpointUserBlockCountMismatch",
        "CheckpointValidBlocksExceedUser",
        "CheckpointNextFreeNidInvalid",
        "CursegInvalid",
        "CursegDuplicate",
        "CursegTypeMismatch",
        "CursegValidBeyondOffset",
        "SitSegmentTypeInvalid",
        "SitValidCountMismatch",
        "SitOrphanedBlocks",
        "SitBlockNotMarkedValid",
        "NatBlockOutOfRange",
        "NatInoMismatch",
        "NatLeakedNodeEntry",
        "UnreachableInode",
        "SsaBlockOutOfRange",
        "SsaTypeMismatch",
        "SsaSummaryMismatch",
    ];

    private readonly F2fsMaintenanceVolume _volume;

    private readonly F2fsIssueCollector _issues;

    private readonly F2fsScanModel _model;

    private readonly CancellationToken _cancellationToken;

    private F2fsMaintenanceRepairer(F2fsMaintenanceVolume volume, F2fsIssueCollector issues, F2fsScanModel model,
        CancellationToken cancellationToken)
    {
        _volume = volume;
        _issues = issues;
        _model = model;
        _cancellationToken = cancellationToken;
    }

    internal static void Run(F2fsMaintenanceVolume volume, F2fsIssueCollector issues, F2fsScanModel model,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(model);
        var repairer = new F2fsMaintenanceRepairer(volume, issues, model, cancellationToken);
        repairer.Repair();
    }

    private void Repair()
    {
        var geometry = _volume.Geometry!;
        var feature = geometry.Superblock.Feature;
        _cancellationToken.ThrowIfCancellationRequested();
        RebuildQuotaFiles(feature);
        ApplyInodePatches(feature);
        _cancellationToken.ThrowIfCancellationRequested();

        var segments = BuildSegments(geometry, feature, out var curSegments, out var curDataSegno, out var curDataBlkoff,
            out var curNodeSegno, out var curNodeBlkoff);
        var curSegmentsSet = new HashSet<uint>(curSegments);
        _cancellationToken.ThrowIfCancellationRequested();
        WriteSit(geometry, segments);
        _cancellationToken.ThrowIfCancellationRequested();
        WriteNat(geometry);
        _cancellationToken.ThrowIfCancellationRequested();
        WriteSsa(geometry, segments, curSegmentsSet);
        _cancellationToken.ThrowIfCancellationRequested();
        WriteCheckpointPacks(geometry, segments, curSegmentsSet, curDataSegno, curDataBlkoff, curNodeSegno, curNodeBlkoff);
        _cancellationToken.ThrowIfCancellationRequested();
        WriteSuperblockCopies(geometry);
        _cancellationToken.ThrowIfCancellationRequested();
        _volume.Flush();
        foreach (var item in _issues.Items)
        {
            if (!item.Repaired && MetadataFixedCodes.Contains(item.Code))
            {
                item.Repaired = true;
                item.RepairAction ??= "rewrote filesystem metadata";
            }
        }
    }

    private void RebuildQuotaFiles(uint feature)
    {
        if (_model.QuotaRebuildInodes.Count == 0)
        {
            return;
        }

        var measured = BuildMeasuredQuota();
        var now = _volume.Checkpoint!.ElapsedTime > 0
            ? unchecked((long)_volume.Checkpoint.ElapsedTime)
            : _model.Inodes.TryGetValue(_volume.Geometry!.Superblock.RootIno, out var root)
                ? unchecked((long)root.Inode.Mtime)
                : 0L;
        foreach (var ino in _model.QuotaRebuildInodes)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (!_model.Inodes.TryGetValue(ino, out var live) || !live.IsQuota || live.QuotaType is < 0 or > 2
                || live.Inode.HasInlineData || live.LogicalData is null)
            {
                continue;
            }

            var entries = measured[live.QuotaType];
            if (live.QuotaInfo is not null)
            {
                foreach (var pair in live.QuotaInfo.Entries)
                {
                    if (!entries.TryGetValue(pair.Key, out var entry))
                    {
                        entry = new F2fsSloadQuotaEntry { Id = pair.Key };
                        entries[pair.Key] = entry;
                    }

                    entry.CopyLimitsFrom(pair.Value);
                }
            }

            var bytes = F2fsSloadQuotaFile.Build(live.QuotaType, entries.Values, now);
            var capacity = live.LogicalData.Count * F2fsMaintenanceConstants.BlockSize;
            if (bytes.Length > capacity)
            {
                _issues.Add(F2fsMaintenanceArea.Quota, "QuotaRebuildCapacityExceeded", F2fsMaintenanceSeverity.Error,
                    $"Rebuilt quota file for inode {ino} needs {bytes.Length} bytes but only {capacity} bytes of data blocks exist.",
                    inode: ino);
                continue;
            }

            var blockCount = (bytes.Length + F2fsMaintenanceConstants.BlockSize - 1) / F2fsMaintenanceConstants.BlockSize;
            for (var i = 0; i < live.LogicalData.Count; i++)
            {
                var address = live.LogicalData[i];
                if (address < _volume.MainBlockAddress || address >= _volume.EndMainBlock)
                {
                    continue;
                }

                var block = new byte[F2fsMaintenanceConstants.BlockSize];
                if (i < blockCount)
                {
                    Array.Copy(bytes, i * F2fsMaintenanceConstants.BlockSize, block, 0,
                        Math.Min(F2fsMaintenanceConstants.BlockSize, bytes.Length - i * F2fsMaintenanceConstants.BlockSize));
                }

                _volume.WriteBlock(address, block);
            }

            var patch = _model.GetOrAddPatch(ino);
            var sizeBytes = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(sizeBytes, (ulong)bytes.Length);
            patch.WriteBytes(16, sizeBytes);
        }
    }

    private Dictionary<uint, F2fsSloadQuotaEntry>[] BuildMeasuredQuota()
    {
        var dicts = new Dictionary<uint, F2fsSloadQuotaEntry>[]
        {
            new(),
            new(),
            new(),
        };
        foreach (var live in _model.Inodes.Values)
        {
            if (live.IsQuota)
            {
                continue;
            }

            var space = live.Inode.Blocks > 0 ? (live.Inode.Blocks - 1) * 4096UL : 0UL;
            AddUsage(dicts[0], live.Inode.Uid, space);
            AddUsage(dicts[1], live.Inode.Gid, space);
            AddUsage(dicts[2], live.Inode.ProjectId ?? 0u, space);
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

    private void ApplyInodePatches(uint feature)
    {
        var seed = (feature & 0x0020) != 0
            ? F2fsPlannerChecksum.Crc32(0xFFFFFFFFu, _volume.Geometry!.Superblock.Uuid)
            : 0u;
        foreach (var pair in _model.InodePatches)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (!pair.Value.HasChanges || !_model.Nodes.TryGetValue(pair.Key, out var node)
                || node.Role != F2fsNodeRole.Inode)
            {
                continue;
            }

            var page = _volume.ReadBlockBytes(node.BlockAddress);
            pair.Value.Apply(page);
            if ((feature & 0x0020) != 0)
            {
                var checksum = F2fsPlannerChecksum.InodeChecksum(seed, page);
                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(368), checksum);
            }

            _volume.WriteBlock(node.BlockAddress, page);
        }
    }

    private F2fsMaintenanceSegment[] BuildSegments(F2fsMaintenanceGeometryData geometry, uint feature,
        out uint[] curSegments, out uint[] curDataSegno, out ushort[] curDataBlkoff, out uint[] curNodeSegno,
        out ushort[] curNodeBlkoff)
    {
        var sb = geometry.Superblock;
        var count = sb.SegmentCountMain;
        var oldSegments = _volume.Segments;
        var segments = new F2fsMaintenanceSegment[count];
        var hasNode = new bool[count];
        var hasData = new bool[count];
        for (var i = 0; i < count; i++)
        {
            segments[i] = new F2fsMaintenanceSegment
            {
                ModificationTimestamp = i < oldSegments.Length ? oldSegments[i].ModificationTimestamp : 0UL,
            };
        }

        var main = (ulong)sb.MainBlkaddr;
        foreach (var use in _model.Blocks.Values)
        {
            if (use.BlockAddress < main)
            {
                continue;
            }

            var relative = use.BlockAddress - main;
            var segno = relative / (ulong)geometry.BlocksPerSegment;
            var offset = (int)(relative % (ulong)geometry.BlocksPerSegment);
            if (segno >= count)
            {
                continue;
            }

            var segment = segments[segno];
            if (segment.IsValidBlock(offset))
            {
                continue;
            }

            F2fsMaintenanceConstants.SetMsbBit(offset, segment.ValidMap);
            segment.ValidBlocks++;
            if (use.IsNode)
            {
                hasNode[segno] = true;
            }
            else
            {
                hasData[segno] = true;
            }
        }

        for (var i = 0; i < count; i++)
        {
            var segment = segments[i];
            if (segment.ValidBlocks == 0)
            {
                continue;
            }

            var oldType = i < oldSegments.Length ? oldSegments[i].Type : (byte)0;
            if (hasNode[i] && !hasData[i])
            {
                segment.Type = oldType is >= 3 and <= 5 ? oldType : (byte)3;
            }
            else if (!hasNode[i] && hasData[i])
            {
                segment.Type = oldType is <= 2 ? oldType : (byte)0;
            }
            else
            {
                segment.Type = (byte)3;
            }
        }

        var cp = _volume.Checkpoint!;
        curDataSegno = [cp.CurDataSegno[0], cp.CurDataSegno[1], cp.CurDataSegno[2]];
        curDataBlkoff = [cp.CurDataBlkoff[0], cp.CurDataBlkoff[1], cp.CurDataBlkoff[2]];
        curNodeSegno = [cp.CurNodeSegno[0], cp.CurNodeSegno[1], cp.CurNodeSegno[2]];
        curNodeBlkoff = [cp.CurNodeBlkoff[0], cp.CurNodeBlkoff[1], cp.CurNodeBlkoff[2]];
        if ((feature & 0x4000) != 0)
        {
            curSegments = [.. curDataSegno, .. curNodeSegno];
            return segments;
        }

        curSegments = new uint[6];
        var used = new HashSet<uint>();
        for (var type = 0; type < 6; type++)
        {
            var segno = type < 3 ? curDataSegno[type] : curNodeSegno[type - 3];
            var blkoff = type < 3 ? curDataBlkoff[type] : curNodeBlkoff[type - 3];
            var kept = false;
            if (segno < count && blkoff <= F2fsMaintenanceConstants.BlocksPerSegment && !used.Contains(segno))
            {
                var segment = segments[segno];
                var categoryOk = type < 3 ? !hasNode[segno] : !hasData[segno];
                var maxBit = HighestSetBit(segment.ValidMap);
                if (categoryOk && maxBit < blkoff)
                {
                    kept = true;
                    segment.Type = (byte)type;
                    blkoff = (ushort)(segment.ValidBlocks == 0 ? 0 : maxBit + 1);
                    if (type < 3)
                    {
                        curDataBlkoff[type] = blkoff;
                    }
                    else
                    {
                        curNodeBlkoff[type - 3] = blkoff;
                    }
                }
            }

            if (!kept)
            {
                uint? replacement = null;
                for (var candidate = 0u; candidate < count; candidate++)
                {
                    if (!used.Contains(candidate) && segments[candidate].ValidBlocks == 0)
                    {
                        replacement = candidate;
                        break;
                    }
                }

                if (replacement is null)
                {
                    throw new FileSystemCorruptedException(
                        "F2FS repair cannot normalize current segments because no free main segment is available.");
                }

                segno = replacement.Value;
                blkoff = 0;
                segments[segno].Type = (byte)type;
                if (type < 3)
                {
                    curDataSegno[type] = segno;
                    curDataBlkoff[type] = 0;
                }
                else
                {
                    curNodeSegno[type - 3] = segno;
                    curNodeBlkoff[type - 3] = 0;
                }
            }

            used.Add(segno);
            curSegments[type] = segno;
        }

        return segments;
    }

    private static int HighestSetBit(byte[] map)
    {
        for (var bit = F2fsMaintenanceConstants.BlocksPerSegment - 1; bit >= 0; bit--)
        {
            if (F2fsMaintenanceConstants.TestMsbBit(bit, map))
            {
                return bit;
            }
        }

        return -1;
    }

    private void WriteSit(F2fsMaintenanceGeometryData geometry, F2fsMaintenanceSegment[] segments)
    {
        var sb = geometry.Superblock;
        var zero = new byte[F2fsMaintenanceConstants.BlockSize];
        for (ulong i = 0; i < geometry.SitBlocksPerCopy; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _volume.WriteBlock(sb.SitBlkaddr + i, zero);
        }

        var blockCount = geometry.SitBlocksPerCopy;
        for (ulong blockOffset = 0; blockOffset < blockCount; blockOffset++)
        {
            var block = new byte[F2fsMaintenanceConstants.BlockSize];
            var any = false;
            var first = blockOffset * F2fsMaintenanceConstants.SitEntryPerBlock;
            for (var slot = 0; slot < F2fsMaintenanceConstants.SitEntryPerBlock; slot++)
            {
                var segno = first + (ulong)slot;
                if (segno >= (ulong)segments.Length)
                {
                    break;
                }

                var segment = segments[segno];
                if (segment.ValidBlocks == 0 && segment.Type == 0)
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.SitEntrySize;
                BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(offset),
                    (ushort)(segment.ValidBlocks | (segment.Type << 10)));
                segment.ValidMap.CopyTo(block.AsSpan(offset + 2));
                BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(offset + 66), segment.ModificationTimestamp);
                any = true;
            }

            if (any)
            {
                _volume.WriteBlock(sb.SitBlkaddr + blockOffset, block);
            }
        }
    }

    private void WriteNat(F2fsMaintenanceGeometryData geometry)
    {
        var sb = geometry.Superblock;
        var main = (ulong)sb.MainBlkaddr;
        var blocksPerSegment = (ulong)geometry.BlocksPerSegment;
        for (ulong blockOffset = 0; blockOffset < geometry.NatBlocksPerCopy; blockOffset++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var oldAddress = _volume.CurrentNatBlockAddress(blockOffset);
            var raw = _volume.ReadBlockBytes(oldAddress);
            var newBlock = new byte[F2fsMaintenanceConstants.BlockSize];
            raw.AsSpan(0, 3 * F2fsMaintenanceConstants.NatEntrySize).CopyTo(newBlock);
            var baseNid = blockOffset * (ulong)F2fsMaintenanceConstants.NatEntryPerBlock;
            for (var slot = 0; slot < F2fsMaintenanceConstants.NatEntryPerBlock; slot++)
            {
                var nid = baseNid + (ulong)slot;
                if (nid < 3 || nid >= _volume.MaxNid || !_model.Nodes.TryGetValue((uint)nid, out var node))
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.NatEntrySize;
                newBlock[offset] = node.NatVersion;
                var ino = node.Role == F2fsNodeRole.Inode ? node.Nid : node.OwnerInode;
                BinaryPrimitives.WriteUInt32LittleEndian(newBlock.AsSpan(offset + 1), ino);
                BinaryPrimitives.WriteUInt32LittleEndian(newBlock.AsSpan(offset + 5), node.BlockAddress);
            }

            var primaryAddress = checked(sb.NatBlkaddr
                + (uint)((blockOffset / blocksPerSegment) * blocksPerSegment * 2 + blockOffset % blocksPerSegment));
            var newHasData = newBlock.AsSpan().IndexOfAnyExcept((byte)0) >= 0;
            var rawHasData = raw.AsSpan().IndexOfAnyExcept((byte)0) >= 0;
            if (newHasData || rawHasData || oldAddress != primaryAddress)
            {
                _volume.WriteBlock(primaryAddress, newBlock);
            }
        }
    }

    private void WriteSsa(F2fsMaintenanceGeometryData geometry, F2fsMaintenanceSegment[] segments, HashSet<uint> curSegments)
    {
        var sb = geometry.Superblock;
        if ((sb.Feature & 0x4000) != 0 && sb.SegmentCountSsa == 0)
        {
            return;
        }

        var main = (ulong)sb.MainBlkaddr;
        for (var segno = 0u; segno < (uint)segments.Length; segno++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var segment = segments[segno];
            if (segment.ValidBlocks == 0 && !curSegments.Contains(segno))
            {
                continue;
            }

            var summary = new byte[F2fsMaintenanceConstants.BlockSize];
            summary[F2fsMaintenanceConstants.BlockSize - F2fsMaintenanceConstants.SummaryFooterSize] =
                segment.Type >= 3 ? F2fsPlannerSummaryCodec.SummaryTypeNode : F2fsPlannerSummaryCodec.SummaryTypeData;
            for (var offset = 0; offset < F2fsMaintenanceConstants.BlocksPerSegment; offset++)
            {
                if (!segment.IsValidBlock(offset))
                {
                    continue;
                }

                var blockAddress = checked((uint)(main + (ulong)segno * (ulong)geometry.BlocksPerSegment + (uint)offset));
                if (!_model.Blocks.TryGetValue(blockAddress, out var use))
                {
                    continue;
                }

                var entryOffset = offset * 7;
                BinaryPrimitives.WriteUInt32LittleEndian(summary.AsSpan(entryOffset), use.SummaryNid);
                summary[entryOffset + 4] = use.SummaryVersion;
                BinaryPrimitives.WriteUInt16LittleEndian(summary.AsSpan(entryOffset + 5), (ushort)use.SummaryOfs);
            }

            _volume.WriteBlock(sb.SsaBlkaddr + segno, summary);
        }
    }

    private void WriteCheckpointPacks(F2fsMaintenanceGeometryData geometry, F2fsMaintenanceSegment[] segments,
        HashSet<uint> curSegments, uint[] curDataSegno, ushort[] curDataBlkoff, uint[] curNodeSegno,
        ushort[] curNodeBlkoff)
    {
        var sb = geometry.Superblock;
        var cp = _volume.Checkpoint!;
        var cpPayload = sb.CpPayload;
        var oldFlags = cp.CkptFlags;
        var largeNat = (oldFlags & F2fsMaintenanceConstants.FlagLargeNatBitmap) != 0;
        var overprov = Math.Min(cp.OverprovSegmentCount, sb.SegmentCountMain);
        var rsvd = Math.Min(cp.RsvdSegmentCount, sb.SegmentCountMain);
        var freeSegments = 0u;
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i].ValidBlocks == 0 && !curSegments.Contains((uint)i))
            {
                freeSegments++;
            }
        }

        var maxNid = _model.MaxNidUsed;
        var nextFree = cp.NextFreeNid;
        if (nextFree < F2fsNode.ReservedNodeCount || nextFree >= _volume.MaxNid)
        {
            nextFree = _volume.MaxNid > maxNid + 1 ? maxNid + 1 : F2fsNode.ReservedNodeCount;
            if (nextFree < 4)
            {
                nextFree = 4;
            }

            if (nextFree >= _volume.MaxNid)
            {
                nextFree = _volume.MaxNid > 4 ? (uint)(_volume.MaxNid - 1) : 3;
            }
        }

        var validBlocks = (ulong)_model.ValidBlockCount + _model.CompressedBlockExtra;
        var userBlocks = checked((ulong)(sb.SegmentCountMain - overprov) * (ulong)geometry.BlocksPerSegment);
        var totalBlocks = 8 + cpPayload;
        const uint startSummary = 1;
        var header = new byte[F2fsMaintenanceConstants.BlockSize];
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCheckpointVer), cp.CheckpointVer);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetUserBlockCount), userBlocks);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidBlockCount), validBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetRsvdSegmentCount), rsvd);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetOverprovSegmentCount), overprov);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetFreeSegmentCount), freeSegments);
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurDataSegno + i * 4),
                i < 3 ? curDataSegno[i] : uint.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurDataBlkoff + i * 2),
                i < 3 ? curDataBlkoff[i] : (ushort)0);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurNodeSegno + i * 4),
                i < 3 ? curNodeSegno[i] : uint.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurNodeBlkoff + i * 2),
                i < 3 ? curNodeBlkoff[i] : (ushort)0);
        }

        var flags = F2fsMaintenanceConstants.FlagUnmount;
        if ((oldFlags & F2fsMaintenanceConstants.FlagTrimmed) != 0)
        {
            flags |= F2fsMaintenanceConstants.FlagTrimmed;
        }

        if (largeNat)
        {
            flags |= F2fsMaintenanceConstants.FlagLargeNatBitmap;
        }

        var checksumOffset = largeNat
            ? F2fsMaintenanceConstants.CpOffsetVersionBitmap
            : F2fsMaintenanceConstants.BlockSize - 4;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetFlags), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackTotalBlockCount), (uint)totalBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackStartSum), startSummary + cpPayload);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidNodeCount), (uint)_model.ValidNodeCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidInodeCount), (uint)_model.ValidInodeCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetNextFreeNid), nextFree);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetSitVerBitmapBytesize), geometry.SitVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetNatVerBitmapBytesize), geometry.NatVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetChecksumOffset), (uint)checksumOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetElapsedTime), cp.ElapsedTime);
        var checksum = F2fsPlannerChecksum.CheckpointChecksum(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(checksumOffset), checksum);
        var zero = new byte[F2fsMaintenanceConstants.BlockSize];
        for (var pack = 0; pack < 2; pack++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var start = (ulong)sb.CpBlkaddr + (ulong)(pack * geometry.BlocksPerSegment);
            _volume.WriteBlock(start, header);
            for (var i = 0u; i < cpPayload; i++)
            {
                _volume.WriteBlock(start + 1 + i, zero);
            }

            var summaryStart = start + 1 + cpPayload;
            for (var type = 0; type < 6; type++)
            {
                var summary = BuildCursegSummary(geometry, segments, curDataSegno, curDataBlkoff, curNodeSegno,
                    curNodeBlkoff, type);
                _volume.WriteBlock(summaryStart + (ulong)type, summary);
            }

            _volume.WriteBlock(summaryStart + 6, header);
        }
    }

    private byte[] BuildCursegSummary(F2fsMaintenanceGeometryData geometry, F2fsMaintenanceSegment[] segments,
        uint[] curDataSegno, ushort[] curDataBlkoff, uint[] curNodeSegno, ushort[] curNodeBlkoff, int type)
    {
        var sb = geometry.Superblock;
        var summary = new byte[F2fsMaintenanceConstants.BlockSize];
        var segno = type < 3 ? curDataSegno[type] : curNodeSegno[type - 3];
        var blkoff = type < 3 ? curDataBlkoff[type] : curNodeBlkoff[type - 3];
        if (segno < (uint)segments.Length && blkoff <= F2fsMaintenanceConstants.BlocksPerSegment)
        {
            for (var offset = 0; offset < blkoff; offset++)
            {
                var blockAddress = checked((uint)((ulong)sb.MainBlkaddr
                    + (ulong)segno * (ulong)geometry.BlocksPerSegment + (uint)offset));
                if (!_model.Blocks.TryGetValue(blockAddress, out var use))
                {
                    continue;
                }

                var entryOffset = offset * 7;
                BinaryPrimitives.WriteUInt32LittleEndian(summary.AsSpan(entryOffset), use.SummaryNid);
                summary[entryOffset + 4] = use.SummaryVersion;
                BinaryPrimitives.WriteUInt16LittleEndian(summary.AsSpan(entryOffset + 5), (ushort)use.SummaryOfs);
            }
        }

        summary[F2fsMaintenanceConstants.BlockSize - F2fsMaintenanceConstants.SummaryFooterSize] =
            type < 3 ? F2fsPlannerSummaryCodec.SummaryTypeData : F2fsPlannerSummaryCodec.SummaryTypeNode;
        return summary;
    }

    private void WriteSuperblockCopies(F2fsMaintenanceGeometryData geometry)
    {
        var region = (byte[])geometry.SuperblockBytes.Clone();
        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4));
        if (storedCrc != 0 || (geometry.Superblock.Feature & 0x0800) != 0)
        {
            var crc = F2fsPlannerChecksum.Crc32(F2fsSuperblock.Magic, region.AsSpan(0, F2fsSuperblock.SuperblockSize - 4));
            BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4), crc);
        }

        var block = new byte[F2fsMaintenanceConstants.BlockSize];
        region.CopyTo(block, F2fsSuperblock.SuperblockOffset);
        _volume.WriteBlock(0, block);
        _volume.WriteBlock(1, block);
    }
}