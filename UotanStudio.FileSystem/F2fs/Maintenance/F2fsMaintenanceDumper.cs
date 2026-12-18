using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal static class F2fsMaintenanceDumper
{
    internal static F2fsDumpReport Dump(F2fsMaintenanceVolume volume, F2fsIssueCollector issues,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(issues);
        var geometry = volume.Geometry
            ?? throw new FileSystemCorruptedException("F2FS image does not contain a usable superblock.");
        var cp = volume.Checkpoint
            ?? throw new FileSystemCorruptedException("F2FS image does not contain a usable checkpoint.");
        var model = F2fsMaintenanceScanner.Scan(volume, issues, repair: false, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var sb = geometry.Superblock;
        var currentSegments = new HashSet<uint>();
        for (var i = 0; i < 3; i++)
        {
            if (i < cp.CurDataSegno.Length && cp.CurDataSegno[i] < sb.SegmentCountMain)
            {
                currentSegments.Add(cp.CurDataSegno[i]);
            }

            if (i < cp.CurNodeSegno.Length && cp.CurNodeSegno[i] < sb.SegmentCountMain)
            {
                currentSegments.Add(cp.CurNodeSegno[i]);
            }
        }

        var segments = new List<F2fsSegmentInfo>(volume.Segments.Length);
        for (var segno = 0u; segno < (uint)volume.Segments.Length; segno++)
        {
            var segment = volume.Segments[segno];
            var isCurrent = currentSegments.Contains(segno);
            segments.Add(new F2fsSegmentInfo
            {
                SegmentNumber = segno,
                StartBlock = checked(sb.MainBlkaddr + segno * (uint)geometry.BlocksPerSegment),
                Type = segment.Type,
                TypeName = F2fsMaintenanceConstants.SegmentTypeName(segment.Type),
                ValidBlocks = segment.ValidBlocks,
                IsCurrent = isCurrent,
                IsFree = segment.ValidBlocks == 0 && !isCurrent,
                ModificationTimestamp = segment.ModificationTimestamp,
            });
        }

        var tree = new List<F2fsTreeEntryInfo>(model.Tree.Count);
        foreach (var record in model.Tree)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!model.Inodes.TryGetValue(record.Inode, out var live))
            {
                continue;
            }

            var inode = live.Inode;
            tree.Add(new F2fsTreeEntryInfo
            {
                Path = record.Path,
                Inode = record.Inode,
                ParentInode = record.ParentInode,
                Kind = record.Kind,
                Mode = inode.Mode,
                Uid = inode.Uid,
                Gid = inode.Gid,
                Links = inode.Links,
                Size = inode.Size,
                Blocks = inode.Blocks,
                Flags = inode.Flags,
                Inline = inode.Inline,
                SymlinkTarget = record.Kind == F2fsParser.F2fsEntryKind.Symlink ? live.SymlinkTarget : null,
                Extent = new F2fsExtentInfo
                {
                    FirstOffset = inode.Extent.Fofs,
                    BlockAddress = inode.Extent.Blk,
                    Length = inode.Extent.Len,
                },
                Compression = new F2fsCompressionInfo
                {
                    IsCompressed = inode.IsCompressed,
                    AlgorithmId = inode.CompressAlgorithm,
                    AlgorithmName = F2fsMaintenanceConstants.CompressionAlgorithmName(inode.CompressAlgorithm),
                    LogClusterSize = inode.LogClusterSize,
                    Flags = inode.CompressFlags,
                    CompressedBlocks = inode.CompressedBlocks,
                },
                Xattrs = new Dictionary<string, byte[]>(live.Xattrs, StringComparer.Ordinal),
            });
        }

        var quotas = new List<F2fsQuotaInfo>(3);
        var quotaNames = new[] { "user", "group", "project" };
        for (var qtype = 0; qtype < 3; qtype++)
        {
            var ino = sb.QuotaInodeNumbers[qtype];
            F2fsLiveInode? live = null;
            if (ino != 0)
            {
                model.Inodes.TryGetValue(ino, out live);
            }

            var entries = new List<F2fsQuotaEntryInfo>();
            if (live?.QuotaInfo is { } info)
            {
                foreach (var entry in info.Entries.Values.OrderBy(static entry => entry.Id))
                {
                    entries.Add(new F2fsQuotaEntryInfo
                    {
                        Id = entry.Id,
                        CurrentInodes = entry.CurInodes,
                        CurrentSpace = entry.CurSpace,
                        HardInodes = entry.HardInodes,
                        SoftInodes = entry.SoftInodes,
                        HardSpace = entry.HardSpace,
                        SoftSpace = entry.SoftSpace,
                    });
                }
            }

            quotas.Add(new F2fsQuotaInfo
            {
                Type = quotaNames[qtype],
                Inode = ino,
                Size = live?.QuotaSize ?? 0UL,
                IsValid = live?.QuotaFileValid ?? false,
                Entries = entries,
            });
        }

        var regularFiles = 0;
        var compressedFiles = 0;
        var compressedBlocks = 0UL;
        var algorithms = new Dictionary<string, int>(StringComparer.Ordinal);
        var clusterSizes = new SortedSet<byte>();
        foreach (var live in model.Inodes.Values)
        {
            if (live.IsQuota || live.Kind != F2fsParser.F2fsEntryKind.File || !live.Inode.IsRegularFile)
            {
                continue;
            }

            regularFiles++;
            if (!live.Inode.IsCompressed)
            {
                continue;
            }

            compressedFiles++;
            compressedBlocks += live.Inode.CompressedBlocks;
            var name = F2fsMaintenanceConstants.CompressionAlgorithmName(live.Inode.CompressAlgorithm);
            algorithms[name] = algorithms.GetValueOrDefault(name) + 1;
            clusterSizes.Add(live.Inode.LogClusterSize);
        }

        var nat = BuildNatInfo(volume, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new F2fsDumpReport
        {
            Geometry = geometry.ToPublic(),
            Checkpoint = new F2fsCheckpointInfo
            {
                CheckpointVersion = cp.CheckpointVer,
                Flags = cp.CkptFlags,
                FlagNames = F2fsMaintenanceConstants.CheckpointFlagNames(cp.CkptFlags),
                ActivePack = (volume.SelectedPack?.Index ?? 0) + 1,
                UserBlockCount = cp.UserBlockCount,
                ValidBlockCount = cp.ValidBlockCount,
                ValidNodeCount = cp.ValidNodeCount,
                ValidInodeCount = cp.ValidInodeCount,
                ReservedSegmentCount = cp.RsvdSegmentCount,
                OverprovisionSegmentCount = cp.OverprovSegmentCount,
                FreeSegmentCount = cp.FreeSegmentCount,
                NextFreeNid = cp.NextFreeNid,
                ElapsedTime = cp.ElapsedTime,
                PackTotalBlockCount = cp.CpPackTotalBlockCount,
                PackStartSummary = cp.CpPackStartSum,
                ChecksumOffset = cp.ChecksumOffset,
                SitVersionBitmapBytes = cp.SitVerBitmapBytesize,
                NatVersionBitmapBytes = cp.NatVerBitmapBytesize,
                NatJournalEntries = volume.NatJournalCount,
                SitJournalEntries = volume.SitJournalCount,
                CurrentDataSegments = [cp.CurDataSegno[0], cp.CurDataSegno[1], cp.CurDataSegno[2]],
                CurrentNodeSegments = [cp.CurNodeSegno[0], cp.CurNodeSegno[1], cp.CurNodeSegno[2]],
                CurrentDataBlockOffsets = [cp.CurDataBlkoff[0], cp.CurDataBlkoff[1], cp.CurDataBlkoff[2]],
                CurrentNodeBlockOffsets = [cp.CurNodeBlkoff[0], cp.CurNodeBlkoff[1], cp.CurNodeBlkoff[2]],
            },
            Segments = segments,
            Nat = nat,
            Tree = tree,
            Quotas = quotas,
            Compression = new F2fsCompressionSummary
            {
                RegularFileCount = regularFiles,
                CompressedFileCount = compressedFiles,
                CompressedBlockCount = compressedBlocks,
                Algorithms = algorithms,
                LogClusterSizes = [.. clusterSizes],
            },
            Orphans = [.. model.OrphanInodes],
            Issues = issues.ToPublic(),
        };
    }

    private static F2fsNatInfo BuildNatInfo(F2fsMaintenanceVolume volume, CancellationToken cancellationToken)
    {
        ulong valid = 0;
        ulong inodes = 0;
        ulong nodes = 0;
        var journal = volume.NatJournal;
        for (ulong blockOffset = 0; blockOffset < volume.NatBlocksPerCopy; blockOffset++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = volume.ReadBlockBytes(volume.CurrentNatBlockAddress(blockOffset));
            for (var slot = 0; slot < F2fsMaintenanceConstants.NatEntryPerBlock; slot++)
            {
                var nid = blockOffset * (ulong)F2fsMaintenanceConstants.NatEntryPerBlock + (ulong)slot;
                if (nid < 3 || nid >= volume.MaxNid || journal.ContainsKey((int)nid))
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.NatEntrySize;
                var ino = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 1));
                var blockAddress = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 5));
                if (blockAddress == 0)
                {
                    continue;
                }

                valid++;
                if (ino == nid)
                {
                    inodes++;
                }
                else
                {
                    nodes++;
                }
            }
        }

        foreach (var pair in journal)
        {
            if (pair.Key < 3 || pair.Value.BlockAddress == 0)
            {
                continue;
            }

            valid++;
            if (pair.Value.Ino == (uint)pair.Key)
            {
                inodes++;
            }
            else
            {
                nodes++;
            }
        }

        var total = volume.MaxNid;
        return new F2fsNatInfo
        {
            TotalEntries = total,
            ValidEntries = valid,
            InodeEntries = inodes,
            NodeEntries = nodes,
            FreeEntries = total > valid ? total - valid : 0,
            JournalEntries = volume.NatJournalCount,
        };
    }
}