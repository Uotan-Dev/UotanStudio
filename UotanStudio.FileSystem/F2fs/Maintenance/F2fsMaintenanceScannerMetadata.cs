using System.Buffers.Binary;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed partial class F2fsMaintenanceScanner
{
    private void ValidateLinks()
    {
        foreach (var live in _model.Inodes.Values)
        {
            if (live.IsQuota)
            {
                continue;
            }

            var expected = live.Kind == F2fsParser.F2fsEntryKind.Directory
                ? 2u + (uint)live.SubdirectoryCount
                : (uint)_model.LinkReferences.GetValueOrDefault(live.Ino);
            if (live.Inode.Links == expected)
            {
                continue;
            }

            Report(F2fsMaintenanceArea.Inode, "InodeLinkCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} link count is {live.Inode.Links} but {expected} references were found.",
                live.Path, live.Ino, live.BlockAddress, repairable: _repair, repairAction: "updated inode link count");
            if (_repair)
            {
                PatchFor(live.Ino).WriteUInt32(12, expected);
            }
        }
    }

    private void ReadQuotaFile(F2fsLiveInode live)
    {
        var qtype = live.QuotaType;
        if (qtype is < 0 or > 2)
        {
            Report(F2fsMaintenanceArea.Quota, "QuotaInodeUnconfigured", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} is marked as a quota inode but is not listed in the superblock.", live.Path, live.Ino,
                live.BlockAddress);
            return;
        }

        if (!live.Inode.IsRegularFile)
        {
            Report(F2fsMaintenanceArea.Quota, "QuotaInodeNotRegularFile", F2fsMaintenanceSeverity.Error,
                $"Quota inode {live.Ino} is not a regular file.", live.Path, live.Ino, live.BlockAddress);
        }

        var size = (int)Math.Min(live.Inode.Size, (ulong)F2fsMaintenanceConstants.MaxQuotaFileBytes);
        var data = new byte[size];
        if (live.Inode.HasInlineData)
        {
            var inline = live.Inode.ReadInlineBytes(_volume.ReadBlockBytes(live.BlockAddress), live.Inode.Size);
            Array.Copy(inline, data, Math.Min(inline.Length, data.Length));
        }
        else if (live.LogicalData is { } logicalData)
        {
            var copied = 0;
            for (var i = 0; copied < size; i++)
            {
                var address = i < logicalData.Count ? logicalData[i] : 0u;
                if (address == 0 || !IsMainBlock(address))
                {
                    copied = Math.Min(size, copied + Math.Min(4096, size - copied));
                    continue;
                }

                var block = _volume.ReadBlockBytes(address);
                var count = Math.Min(4096, size - copied);
                block.AsSpan(0, count).CopyTo(data.AsSpan(copied));
                copied += count;
            }
        }

        live.QuotaSize = live.Inode.Size;
        if (F2fsSloadQuotaFile.TryParse(data, qtype, out var info))
        {
            live.QuotaInfo = info;
            live.QuotaFileValid = true;
        }
        else
        {
            live.QuotaFileParsed = true;
            live.QuotaFileValid = false;
        }
    }

    private void ValidateQuotaFiles()
    {
        var geometry = _volume.Geometry!;
        var sb = geometry.Superblock;
        var measured = BuildMeasuredQuota();
        for (var qtype = 0; qtype < sb.QuotaInodeNumbers.Length; qtype++)
        {
            var ino = sb.QuotaInodeNumbers[qtype];
            if (ino == 0)
            {
                continue;
            }

            if (!_model.Inodes.TryGetValue(ino, out var live) || !live.IsQuota)
            {
                Report(F2fsMaintenanceArea.Quota, "QuotaInodeMissing", F2fsMaintenanceSeverity.Error,
                    $"Superblock quota inode {ino} for type {qtype} is not readable.", inode: ino);
                continue;
            }

            if (!live.QuotaFileValid || live.QuotaInfo is null)
            {
                Report(F2fsMaintenanceArea.Quota, "QuotaFileCorrupt", F2fsMaintenanceSeverity.Error,
                    $"Quota file of inode {ino} cannot be parsed.", live.Path, ino, live.BlockAddress,
                    repairable: _repair && CanRewriteQuotaFile(live), repairAction: "rebuilt quota file");
                if (_repair && CanRewriteQuotaFile(live))
                {
                    _model.QuotaRebuildInodes.Add(ino);
                }

                continue;
            }

            if (!QuotaMatches(live.QuotaInfo, measured[qtype]))
            {
                Report(F2fsMaintenanceArea.Quota, "QuotaUsageMismatch", F2fsMaintenanceSeverity.Error,
                    $"Quota usage recorded by inode {ino} does not match the measured filesystem usage.", live.Path, ino,
                    live.BlockAddress, repairable: _repair && CanRewriteQuotaFile(live), repairAction: "rebuilt quota file");
                if (_repair && CanRewriteQuotaFile(live))
                {
                    _model.QuotaRebuildInodes.Add(ino);
                }
            }
        }
    }

    private bool CanRewriteQuotaFile(F2fsLiveInode live)
        => !live.Inode.HasInlineData && live.LogicalData is not null;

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

    private static bool QuotaMatches(F2fsSloadQuotaFileInfo disk, Dictionary<uint, F2fsSloadQuotaEntry> measured)
    {
        var ids = new HashSet<uint>(disk.Entries.Keys);
        ids.UnionWith(measured.Keys);
        foreach (var id in ids)
        {
            var hasMeasured = measured.TryGetValue(id, out var measuredEntry);
            var hasDisk = disk.Entries.TryGetValue(id, out var diskEntry);
            var measuredInodes = hasMeasured ? measuredEntry!.CurInodes : 0UL;
            var measuredSpace = hasMeasured ? measuredEntry!.CurSpace : 0UL;
            var diskInodes = hasDisk ? diskEntry!.CurInodes : 0UL;
            var diskSpace = hasDisk ? diskEntry!.CurSpace : 0UL;
            if (measuredInodes != diskInodes || measuredSpace != diskSpace)
            {
                return false;
            }
        }

        return true;
    }

    private void ScanNatEntries()
    {
        var maxNid = _volume.MaxNid;
        var blocks = _volume.NatBlocksPerCopy;
        for (ulong blockOffset = 0; blockOffset < blocks; blockOffset++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var block = _volume.ReadBlockBytes(_volume.CurrentNatBlockAddress(blockOffset));
            for (var slot = 0; slot < F2fsMaintenanceConstants.NatEntryPerBlock; slot++)
            {
                var nid = checked((uint)(blockOffset * (ulong)F2fsMaintenanceConstants.NatEntryPerBlock + (ulong)slot));
                if (nid >= maxNid || nid < ReservedNodeCount || _volume.NatJournal.ContainsKey((int)nid))
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.NatEntrySize;
                var entry = new F2fsMaintenanceNatEntry(
                    block[offset],
                    BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 1)),
                    BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 5)));
                InspectNatEntry(nid, entry);
            }
        }

        foreach (var pair in _volume.NatJournal)
        {
            if (pair.Key < ReservedNodeCount)
            {
                continue;
            }

            InspectNatEntry((uint)pair.Key, new F2fsMaintenanceNatEntry(pair.Value.Version, pair.Value.Ino, pair.Value.BlockAddress));
        }

        foreach (var ino in _volume.OrphanInodes)
        {
            if (!_model.OrphanInodes.Contains(ino))
            {
                _model.OrphanInodes.Add(ino);
            }
        }
    }

    private void InspectNatEntry(uint nid, F2fsMaintenanceNatEntry entry)
    {
        if (entry.BlockAddress == 0)
        {
            return;
        }

        if (_model.Nodes.ContainsKey(nid))
        {
            return;
        }

        if (!IsMainBlock(entry.BlockAddress))
        {
            Report(F2fsMaintenanceArea.Nat, "NatBlockOutOfRange", F2fsMaintenanceSeverity.Error,
                $"NAT entry for nid {nid} points outside the main area ({entry.BlockAddress}).", inode: entry.Ino == nid ? nid : null,
                block: entry.BlockAddress, repairable: _repair, repairAction: "cleared unused node address entry");
            return;
        }

        if (entry.Ino == nid && nid >= ReservedNodeCount)
        {
            _model.UnreachableInodes.Add(nid);
            if (!_model.OrphanInodes.Contains(nid))
            {
                _model.OrphanInodes.Add(nid);
            }

            Report(F2fsMaintenanceArea.Orphan, "UnreachableInode", F2fsMaintenanceSeverity.Error,
                $"Inode {nid} is present in the NAT but is not reachable from the root or quota inodes.", inode: nid,
                block: entry.BlockAddress, repairable: _repair, repairAction: "removed unreachable inode");
            return;
        }

        Report(F2fsMaintenanceArea.Nat, "NatLeakedNodeEntry", F2fsMaintenanceSeverity.Error,
            $"NAT entry for nid {nid} points to block {entry.BlockAddress} but the node is not referenced.",
            inode: entry.Ino, block: entry.BlockAddress, repairable: _repair, repairAction: "cleared unused node address entry");
    }

    private void ValidateSitAgainstModel()
    {
        var segments = _volume.Segments;
        var main = _volume.MainBlockAddress;
        var blocksPerSegment = _volume.BlocksPerSegment;
        for (var segno = 0u; segno < (uint)segments.Length; segno++)
        {
            var segment = segments[segno];
            var orphaned = 0;
            for (var offset = 0; offset < F2fsMaintenanceConstants.BlocksPerSegment; offset++)
            {
                if (!segment.IsValidBlock(offset))
                {
                    continue;
                }

                var blockAddress = checked(main + segno * blocksPerSegment + (uint)offset);
                if (!_model.Blocks.ContainsKey(blockAddress))
                {
                    orphaned++;
                }
            }

            if (orphaned > 0)
            {
                Report(F2fsMaintenanceArea.Sit, "SitOrphanedBlocks", F2fsMaintenanceSeverity.Error,
                    $"Segment {segno} marks {orphaned} block(s) valid that no live structure references.",
                    segment: segno, repairable: _repair, repairAction: "rebuilt segment information table");
            }
        }

        foreach (var use in _model.Blocks.Values)
        {
            if (use.BlockAddress < main || use.BlockAddress >= _volume.EndMainBlock)
            {
                Report(F2fsMaintenanceArea.Sit, "LiveBlockOutsideMain", F2fsMaintenanceSeverity.Error,
                    $"Live block {use.BlockAddress} lies outside the main area.", inode: use.OwnerInode,
                    block: use.BlockAddress);
            }
        }
    }

    private void ValidateSsaAgainstModel()
    {
        var geometry = _volume.Geometry!;
        var sb = geometry.Superblock;
        if ((_feature & 0x4000) != 0 && sb.SegmentCountSsa == 0)
        {
            return;
        }

        var main = _volume.MainBlockAddress;
        var blocksPerSegment = _volume.BlocksPerSegment;
        for (var segno = 0u; segno < (uint)_volume.Segments.Length; segno++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var segment = _volume.Segments[segno];
            if (segment.ValidBlocks == 0)
            {
                continue;
            }

            var ssaAddress = checked((ulong)sb.SsaBlkaddr + segno);
            if (ssaAddress >= sb.BlockCount)
            {
                Report(F2fsMaintenanceArea.Ssa, "SsaBlockOutOfRange", F2fsMaintenanceSeverity.Error,
                    $"Segment {segno} summary block {ssaAddress} lies outside the image.", segment: segno,
                    block: (uint)ssaAddress, repairable: _repair, repairAction: "rebuilt segment summary area");
                continue;
            }

            var summary = _volume.ReadBlockBytes(ssaAddress);
            var expectedType = segment.Type >= 3
                ? F2fsPlannerSummaryCodec.SummaryTypeNode
                : F2fsPlannerSummaryCodec.SummaryTypeData;
            var footer = summary[F2fsMaintenanceConstants.BlockSize - F2fsMaintenanceConstants.SummaryFooterSize];
            if (footer != expectedType)
            {
                Report(F2fsMaintenanceArea.Ssa, "SsaTypeMismatch", F2fsMaintenanceSeverity.Error,
                    $"Segment {segno} summary footer type {footer} does not match its SIT type {segment.Type}.",
                    segment: segno, block: (uint)ssaAddress, repairable: _repair,
                    repairAction: "rebuilt segment summary area");
            }

            for (var offset = 0; offset < F2fsMaintenanceConstants.BlocksPerSegment; offset++)
            {
                if (!segment.IsValidBlock(offset))
                {
                    continue;
                }

                var blockAddress = checked(main + segno * blocksPerSegment + (uint)offset);
                if (!_model.Blocks.TryGetValue(blockAddress, out var use))
                {
                    continue;
                }

                var entryOffset = offset * 7;
                var nid = BinaryPrimitives.ReadUInt32LittleEndian(summary.AsSpan(entryOffset));
                var version = summary[entryOffset + 4];
                var ofs = BinaryPrimitives.ReadUInt16LittleEndian(summary.AsSpan(entryOffset + 5));
                if (nid != use.SummaryNid || version != use.SummaryVersion || ofs != use.SummaryOfs)
                {
                    Report(F2fsMaintenanceArea.Ssa, "SsaSummaryMismatch", F2fsMaintenanceSeverity.Error,
                        $"Summary for block {blockAddress} records nid={nid}, version={version}, ofs={ofs}; expected nid={use.SummaryNid}, version={use.SummaryVersion}, ofs={use.SummaryOfs}.",
                        inode: use.OwnerInode, block: blockAddress, segment: segno, repairable: _repair,
                        repairAction: "rebuilt segment summary area");
                }
            }
        }
    }

    private void ValidateCheckpointCounters()
    {
        var cp = _volume.Checkpoint!;
        var sb = _volume.Geometry!.Superblock;
        var validBlocks = (ulong)_model.Blocks.Count + _model.CompressedBlockExtra;
        if (validBlocks != cp.ValidBlockCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointValidBlockCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint valid block count {cp.ValidBlockCount} does not match the {validBlocks} live blocks.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        var validNodes = (uint)_model.ValidNodeCount;
        if (validNodes != cp.ValidNodeCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointValidNodeCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint valid node count {cp.ValidNodeCount} does not match the {validNodes} live node blocks.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        var validInodes = (uint)_model.ValidInodeCount;
        if (validInodes != cp.ValidInodeCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointValidInodeCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint valid inode count {cp.ValidInodeCount} does not match the {validInodes} live inodes.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        var curSegments = new HashSet<uint>();
        for (var type = 0; type < F2fsMaintenanceConstants.NrCursegTypes; type++)
        {
            var segno = type < 3 ? cp.CurDataSegno[type] : cp.CurNodeSegno[type - 3];
            if (segno < (uint)_volume.Segments.Length)
            {
                curSegments.Add(segno);
            }
        }

        var freeSegments = 0u;
        for (var segno = 0u; segno < (uint)_volume.Segments.Length; segno++)
        {
            if (_volume.Segments[segno].ValidBlocks == 0 && !curSegments.Contains(segno))
            {
                freeSegments++;
            }
        }

        if (freeSegments != cp.FreeSegmentCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointFreeSegmentCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint free segment count {cp.FreeSegmentCount} does not match the {freeSegments} measured free segments.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        var expectedUserBlocks = checked((ulong)(sb.SegmentCountMain - cp.OverprovSegmentCount) * (ulong)_volume.BlocksPerSegment);
        if (expectedUserBlocks != cp.UserBlockCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointUserBlockCountMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint user block count {cp.UserBlockCount} does not match the {expectedUserBlocks} blocks derived from the geometry.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        if (cp.ValidBlockCount > cp.UserBlockCount)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointValidBlocksExceedUser", F2fsMaintenanceSeverity.Error,
                $"Checkpoint valid block count {cp.ValidBlockCount} exceeds user block count {cp.UserBlockCount}.",
                repairable: _repair, repairAction: "rewrote checkpoint counters");
        }

        if (cp.NextFreeNid < ReservedNodeCount || cp.NextFreeNid >= _volume.MaxNid)
        {
            Report(F2fsMaintenanceArea.Checkpoint, "CheckpointNextFreeNidInvalid", F2fsMaintenanceSeverity.Error,
                $"Checkpoint next free nid {cp.NextFreeNid} is outside the node table.", repairable: _repair,
                repairAction: "rewrote checkpoint next free nid");
        }

        if ((_feature & 0x4000) != 0)
        {
            return;
        }

        var seen = new HashSet<uint>();
        for (var type = 0; type < F2fsMaintenanceConstants.NrCursegTypes; type++)
        {
            var segno = type < 3 ? cp.CurDataSegno[type] : cp.CurNodeSegno[type - 3];
            var blkoff = type < 3 ? cp.CurDataBlkoff[type] : cp.CurNodeBlkoff[type - 3];
            if (segno >= (uint)_volume.Segments.Length || blkoff > F2fsMaintenanceConstants.BlocksPerSegment)
            {
                Report(F2fsMaintenanceArea.Checkpoint, "CursegInvalid", F2fsMaintenanceSeverity.Error,
                    $"Current segment type {type} references invalid segment {segno} with offset {blkoff}.",
                    segment: segno, repairable: _repair, repairAction: "normalized current segments");
                continue;
            }

            if (!seen.Add(segno))
            {
                Report(F2fsMaintenanceArea.Checkpoint, "CursegDuplicate", F2fsMaintenanceSeverity.Error,
                    $"Current segment {segno} is assigned to more than one curseg type.", segment: segno,
                    repairable: _repair, repairAction: "normalized current segments");
                continue;
            }

            var segment = _volume.Segments[segno];
            if (segment.Type != type)
            {
                Report(F2fsMaintenanceArea.Checkpoint, "CursegTypeMismatch", F2fsMaintenanceSeverity.Error,
                    $"Current segment {segno} of type {type} has SIT type {segment.Type}.", segment: segno,
                    repairable: _repair, repairAction: "normalized current segments");
            }

            for (var offset = blkoff; offset < F2fsMaintenanceConstants.BlocksPerSegment; offset++)
            {
                if (segment.IsValidBlock(offset))
                {
                    Report(F2fsMaintenanceArea.Checkpoint, "CursegValidBeyondOffset", F2fsMaintenanceSeverity.Error,
                        $"Current segment {segno} marks block offset {offset} valid beyond its allocation offset {blkoff}.",
                        segment: segno, repairable: _repair, repairAction: "normalized current segments");
                    break;
                }
            }
        }
    }
}