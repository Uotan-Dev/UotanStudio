using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal static class Ext4MaintenanceResizer
{
    private sealed class InodeResizeState
    {
        internal required uint Number { get; init; }

        internal required Ext4MaintenanceInode Inode { get; init; }

        internal required Ext4InodeMapping Mapping { get; init; }

        internal List<Ext4ExtentRun> NewRuns { get; set; } = [];

        internal List<long> NewTreeBlocks { get; set; } = [];

        internal long NewFileAcl { get; set; }
    }

    private sealed class ShrinkPlan
    {
        internal required int KeptGroups { get; init; }

        internal required long NewBlockCount { get; init; }

        internal required Dictionary<long, long> Relocation { get; init; }

        internal required HashSet<long> FinalUsed { get; init; }

        internal required List<InodeResizeState> States { get; init; }

        internal required List<long> MovableBlocks { get; init; }
    }

    internal static long ComputeMinimumBlockCount(Ext4MaintenanceVolume volume, CancellationToken cancellationToken)
    {
        ValidateResizable(volume);
        var plan = BuildShrinkPlan(volume, cancellationToken);
        return plan.NewBlockCount;
    }

    internal static void ShrinkToMinimum(Ext4MaintenanceVolume volume, CancellationToken cancellationToken)
    {
        ValidateResizable(volume);
        var plan = BuildShrinkPlan(volume, cancellationToken);
        ApplyShrinkPlan(volume, plan, cancellationToken);
    }

    internal static void ResizeTo(Ext4MaintenanceVolume volume, long targetBlocks, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetBlocks);
        ValidateResizable(volume);
        var currentBlocks = (long)volume.Superblock.BlocksCount;
        if (targetBlocks == currentBlocks)
        {
            return;
        }

        if (targetBlocks > currentBlocks)
        {
            Grow(volume, targetBlocks, cancellationToken);
            return;
        }

        var plan = BuildShrinkPlan(volume, cancellationToken);
        if (targetBlocks < plan.NewBlockCount)
        {
            throw new FileSystemCorruptedException(
                $"Target block count {targetBlocks} is smaller than the minimum block count {plan.NewBlockCount}.");
        }

        ApplyShrinkPlan(volume, plan, cancellationToken);
        if (targetBlocks > plan.NewBlockCount)
        {
            Grow(volume, targetBlocks, cancellationToken);
        }
    }

    private static void ValidateResizable(Ext4MaintenanceVolume volume)
    {
        var superblock = volume.Superblock;
        if (superblock.HasMetaBg || superblock.HasBigalloc)
        {
            throw new FileSystemUnsupportedFeatureException(
                "EXT4 resizing does not support meta_bg or bigalloc filesystems.");
        }

        if (superblock.ReservedGdtBlocks > 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                "EXT4 resizing does not support filesystems with reserved group descriptor blocks.");
        }
    }

    private static ShrinkPlan BuildShrinkPlan(Ext4MaintenanceVolume volume, CancellationToken cancellationToken)
    {
        var superblock = volume.Superblock;
        var currentBlocks = (long)superblock.BlocksCount;
        var currentGroups = volume.GroupCount;
        var states = new List<InodeResizeState>();
        var xattrBlocks = new HashSet<long>();
        var maxInodeGroup = 0;
        var reader = new Ext4MaintenanceInodeTableReader(volume);
        for (var group = 0; group < currentGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptor = volume.Group(group);
            if ((descriptor.Flags & Ext4MaintenanceConstants.GroupFlagInodeUninit) != 0)
            {
                continue;
            }

            byte[] bitmap;
            try
            {
                bitmap = volume.ReadInodeBitmap(group);
            }
            catch (FileSystemCorruptedException)
            {
                throw new FileSystemCorruptedException($"Inode bitmap of group {group} cannot be read for resizing.");
            }

            var firstInode = (uint)((long)group * volume.InodesPerGroup + 1);
            for (var local = 0L; local < volume.InodesPerGroup; local++)
            {
                if (local >= (long)volume.BlockSize * 8 || (bitmap[local >> 3] & (1 << (int)(local & 7))) == 0)
                {
                    continue;
                }

                var inodeNumber = (uint)(firstInode + local);
                if (inodeNumber > superblock.InodesCount)
                {
                    continue;
                }

                Ext4MaintenanceInode inode;
                try
                {
                    inode = new Ext4MaintenanceInode(reader.Read(inodeNumber));
                }
                catch (FileSystemCorruptedException)
                {
                    throw new FileSystemCorruptedException($"Inode {inodeNumber} cannot be read for resizing.");
                }

                if (inode.IsEmpty || !inode.IsValidType)
                {
                    continue;
                }

                maxInodeGroup = Math.Max(maxInodeGroup, group + 1);
                if (inodeNumber == 7 && superblock.HasResizeInode)
                {
                    var resizeMapping = Ext4MaintenanceMappingParser.Parse(volume, inodeNumber, inode, repair: false, null);
                    if (resizeMapping.DataBlockCount > 0)
                    {
                        throw new FileSystemUnsupportedFeatureException(
                            "EXT4 resizing does not support an active resize inode mapping.");
                    }

                    continue;
                }

                var mapping = Ext4MaintenanceMappingParser.Parse(volume, inodeNumber, inode, repair: false, null);
                if (!mapping.Reliable)
                {
                    throw new FileSystemCorruptedException(
                        $"Inode {inodeNumber} has an invalid block mapping and cannot be resized.");
                }

                if (!inode.HasExtents && mapping.TreeBlocks.Count > 0)
                {
                    throw new FileSystemUnsupportedFeatureException(
                        "EXT4 resizing of non-extent inodes with indirect blocks is not supported.");
                }

                var state = new InodeResizeState
                {
                    Number = inodeNumber,
                    Inode = inode,
                    Mapping = mapping,
                };
                if (inode.FileAcl != 0)
                {
                    if (inode.FileAcl < volume.FirstDataBlock || (ulong)inode.FileAcl >= superblock.BlocksCount)
                    {
                        throw new FileSystemCorruptedException(
                            $"Inode {inodeNumber} extended attribute block lies outside the filesystem.");
                    }

                    xattrBlocks.Add(inode.FileAcl);
                }

                states.Add(state);
            }
        }

        if (maxInodeGroup == 0)
        {
            maxInodeGroup = 1;
        }

        var movableSet = new HashSet<long>();
        foreach (var state in states)
        {
            foreach (var run in state.Mapping.Runs)
            {
                for (var i = 0; i < run.Length; i++)
                {
                    movableSet.Add(run.Physical + i);
                }
            }
        }

        movableSet.UnionWith(xattrBlocks);
        var movableBlocks = movableSet.Order().ToList();
        var currentFixed = BuildFixedMetadata(volume, currentGroups, currentBlocks);
        foreach (var block in movableBlocks)
        {
            if (currentFixed.Contains(block))
            {
                throw new FileSystemCorruptedException(
                    $"Data block {block} overlaps filesystem metadata and cannot be relocated.");
            }
        }

        for (var keptGroups = maxInodeGroup; keptGroups <= currentGroups; keptGroups++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rangeEnd = keptGroups == currentGroups
                ? currentBlocks - 1
                : (long)keptGroups * volume.BlocksPerGroup + volume.FirstDataBlock - 1;
            var fixedSet = BuildFixedMetadata(volume, keptGroups, rangeEnd + 1);
            var relocation = new Dictionary<long, long>(movableBlocks.Count);
            var consumed = new List<long>(movableBlocks.Count);
            using var slots = EnumerateNonFixedBlocks(fixedSet, volume.FirstDataBlock, rangeEnd).GetEnumerator();
            var feasible = true;
            foreach (var block in movableBlocks)
            {
                if (!slots.MoveNext())
                {
                    feasible = false;
                    break;
                }

                relocation[block] = slots.Current;
                consumed.Add(slots.Current);
            }

            if (!feasible)
            {
                continue;
            }

            foreach (var state in states)
            {
                state.NewRuns = RemapRuns(state.Mapping.Runs, relocation);
            }

            long totalTreeBlocks = 0;
            foreach (var state in states)
            {
                if (!state.Inode.HasExtents)
                {
                    continue;
                }

                var normalized = Ext4ExtentTreeWriter.NormalizeRuns(state.NewRuns);
                totalTreeBlocks += Ext4ExtentTreeWriter.ComputeTreeBlockCount(normalized.Count, volume.BlockSize);
            }

            var treeSlots = new List<long>((int)Math.Min(totalTreeBlocks, int.MaxValue));
            for (var i = 0L; i < totalTreeBlocks; i++)
            {
                if (!slots.MoveNext())
                {
                    feasible = false;
                    break;
                }

                treeSlots.Add(slots.Current);
            }

            if (!feasible)
            {
                continue;
            }

            var treeOffset = 0;
            foreach (var state in states)
            {
                if (!state.Inode.HasExtents)
                {
                    state.NewTreeBlocks = [];
                    continue;
                }

                var normalized = Ext4ExtentTreeWriter.NormalizeRuns(state.NewRuns);
                var needed = Ext4ExtentTreeWriter.ComputeTreeBlockCount(normalized.Count, volume.BlockSize);
                state.NewTreeBlocks = treeSlots.GetRange(treeOffset, needed);
                treeOffset += needed;
            }

            foreach (var state in states)
            {
                state.NewFileAcl = state.Inode.FileAcl != 0 && relocation.TryGetValue(state.Inode.FileAcl, out var relocatedAcl)
                    ? relocatedAcl
                    : state.Inode.FileAcl;
            }

            var finalUsed = new HashSet<long>(fixedSet);
            finalUsed.UnionWith(consumed);
            finalUsed.UnionWith(treeSlots);
            var maximumBlock = finalUsed.Count == 0 ? volume.FirstDataBlock : finalUsed.Max();
            var newBlockCount = maximumBlock + 1;
            if (newBlockCount < 1)
            {
                continue;
            }

            return new ShrinkPlan
            {
                KeptGroups = keptGroups,
                NewBlockCount = newBlockCount,
                Relocation = relocation,
                FinalUsed = finalUsed,
                States = states,
                MovableBlocks = movableBlocks,
            };
        }

        throw new FileSystemCorruptedException("The filesystem cannot be shrunk to a smaller block count.");
    }

    private static HashSet<long> BuildFixedMetadata(Ext4MaintenanceVolume volume, int groups, long blockCount)
    {
        var fixedSet = new HashSet<long>();
        var superblock = volume.Superblock;
        var descriptorBlocks = (groups + volume.DescriptorsPerBlock - 1) / volume.DescriptorsPerBlock;
        for (var group = 0; group < groups; group++)
        {
            var descriptor = volume.Group(group);
            var first = (long)group * volume.BlocksPerGroup + volume.FirstDataBlock;
            if (first < volume.FirstDataBlock || first >= blockCount)
            {
                continue;
            }

            var hasSuper = group == 0 || superblock.GroupHasSuper(group);
            if (hasSuper)
            {
                fixedSet.Add(first);
                for (var offset = 1; offset <= descriptorBlocks; offset++)
                {
                    if (first + offset < blockCount)
                    {
                        fixedSet.Add(first + offset);
                    }
                }
            }

            if (descriptor.BlockBitmap >= 0 && (ulong)descriptor.BlockBitmap < (ulong)blockCount)
            {
                fixedSet.Add(descriptor.BlockBitmap);
            }

            if (descriptor.InodeBitmap >= 0 && (ulong)descriptor.InodeBitmap < (ulong)blockCount)
            {
                fixedSet.Add(descriptor.InodeBitmap);
            }

            for (var offset = 0; offset < volume.InodeBlocksPerGroup; offset++)
            {
                var block = descriptor.InodeTable + offset;
                if (block >= 0 && (ulong)block < (ulong)blockCount)
                {
                    fixedSet.Add(block);
                }
            }
        }

        return fixedSet;
    }

    private static IEnumerable<long> EnumerateNonFixedBlocks(HashSet<long> fixedSet, long firstDataBlock, long endBlock)
    {
        for (var block = firstDataBlock; block <= endBlock; block++)
        {
            if (!fixedSet.Contains(block))
            {
                yield return block;
            }
        }
    }

    private static List<Ext4ExtentRun> RemapRuns(IReadOnlyList<Ext4ExtentRun> runs, Dictionary<long, long> relocation)
    {
        var result = new List<Ext4ExtentRun>();
        foreach (var run in runs)
        {
            for (var i = 0; i < run.Length; i++)
            {
                var oldPhysical = run.Physical + i;
                var newPhysical = relocation.TryGetValue(oldPhysical, out var mapped) ? mapped : oldPhysical;
                var logical = run.Logical + (uint)i;
                if (result.Count > 0)
                {
                    var last = result[^1];
                    var maxLength = run.Unwritten ? Ext4MaintenanceConstants.ExtentMaxUnwrittenLength : Ext4MaintenanceConstants.ExtentMaxLength;
                    if (last.Logical + (uint)last.Length == logical && last.Physical + last.Length == newPhysical
                        && last.Unwritten == run.Unwritten && last.Length < maxLength)
                    {
                        result[^1] = last with { Length = last.Length + 1 };
                        continue;
                    }
                }

                result.Add(new Ext4ExtentRun(logical, newPhysical, 1, run.Unwritten));
            }
        }

        return result;
    }

    private static void ApplyShrinkPlan(Ext4MaintenanceVolume volume, ShrinkPlan plan, CancellationToken cancellationToken)
    {
        var superblock = volume.Superblock;
        var oldBlocks = (long)superblock.BlocksCount;
        foreach (var oldBlock in plan.MovableBlocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!plan.Relocation.TryGetValue(oldBlock, out var newBlock))
            {
                continue;
            }

            if (oldBlock == newBlock)
            {
                continue;
            }

            if ((ulong)oldBlock >= (ulong)oldBlocks || (ulong)newBlock >= (ulong)oldBlocks)
            {
                throw new FileSystemCorruptedException("A relocated block lies outside the source filesystem.");
            }

            var data = volume.ReadBlock(oldBlock);
            volume.WriteBlock(newBlock, data);
        }

        var treeWrites = new List<Ext4TreeBlockWrite>();
        foreach (var state in plan.States)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inode = state.Inode;
            var changed = false;
            if (inode.HasExtents)
            {
                treeWrites.Clear();
                Ext4ExtentTreeWriter.Write(inode, state.Number, volume.BlockSize, superblock.HasMetadataCsum, volume.CsumSeed,
                    state.NewRuns, state.NewTreeBlocks, treeWrites);
                foreach (var write in treeWrites)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    volume.WriteBlock(write.Block, write.Data);
                }

                changed = true;
            }
            else if (state.Mapping.Runs.Count > 0)
            {
                var direct = new long[12];
                foreach (var run in state.NewRuns)
                {
                    for (var i = 0; i < run.Length; i++)
                    {
                        var logical = run.Logical + (uint)i;
                        if (logical < 12)
                        {
                            direct[logical] = run.Physical + i;
                        }
                    }
                }

                for (var index = 0; index < 12; index++)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(inode.BlockAreaSpan.Slice(index * 4, 4), (uint)direct[index]);
                }

                changed = true;
            }

            if (inode.FileAcl != state.NewFileAcl)
            {
                inode.FileAcl = state.NewFileAcl;
                changed = true;
            }

            if (changed)
            {
                var dataBlocks = state.NewRuns.Sum(static run => (long)run.Length);
                var derived = dataBlocks + state.NewTreeBlocks.Count + (state.NewFileAcl != 0 ? 1 : 0);
                inode.Blocks512 = derived * (volume.BlockSize / 512);
                if (superblock.HasMetadataCsum)
                {
                    inode.UpdateChecksum(volume.CsumSeed, state.Number);
                }

                volume.WriteInode(state.Number, inode.RawSpan);
            }
        }

        var keptGroups = plan.KeptGroups;
        var groups = volume.Groups.AsSpan(0, keptGroups).ToArray();
        var bitmaps = new Dictionary<int, byte[]>();
        var checksumLength = (int)((volume.BlocksPerGroup + 7) / 8);
        checksumLength = Math.Min(checksumLength, volume.BlockSize);
        long freeBlocks = 0;
        long freeInodes = 0;
        for (var group = 0; group < keptGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptor = groups[group];
            var firstBlock = volume.GroupFirstBlock(group);
            var groupBlocks = group == keptGroups - 1
                ? plan.NewBlockCount - firstBlock
                : volume.BlocksPerGroup;
            var bitmap = new byte[volume.BlockSize];
            Array.Fill(bitmap, (byte)0xFF);
            var usedCount = 0L;
            for (var local = 0L; local < groupBlocks; local++)
            {
                var block = firstBlock + local;
                if (plan.FinalUsed.Contains(block))
                {
                    bitmap[local >> 3] |= (byte)(1 << (int)(local & 7));
                    usedCount++;
                }
                else
                {
                    bitmap[local >> 3] &= (byte)~(1 << (int)(local & 7));
                }
            }

            descriptor.Flags &= unchecked((ushort)~Ext4MaintenanceConstants.GroupFlagBlockUninit);
            descriptor.FreeBlocksCount = groupBlocks - usedCount;
            if (superblock.HasMetadataCsum)
            {
                descriptor.BlockBitmapChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, bitmap.AsSpan(0, checksumLength));
            }

            bitmaps[group] = bitmap;
            freeBlocks += descriptor.FreeBlocksCount;
            freeInodes += descriptor.FreeInodesCount;
        }

        superblock.BlocksCount = (ulong)plan.NewBlockCount;
        superblock.InodesCount = checked((uint)((long)volume.InodesPerGroup * keptGroups));
        superblock.FreeBlocksCount = (ulong)freeBlocks;
        superblock.FreeInodesCount = checked((uint)freeInodes);
        superblock.ReservedBlocksCount = Math.Min(superblock.ReservedBlocksCount,
            Math.Min(superblock.FreeBlocksCount, superblock.BlocksCount - 1));
        volume.ReplaceGroups(groups);
        foreach (var (group, bitmap) in bitmaps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            volume.WriteBlockBitmap(group, bitmap);
        }

        volume.WriteMetadataAndBackups();
        volume.SetLength(checked(plan.NewBlockCount * volume.BlockSize));
    }

    private static void Grow(Ext4MaintenanceVolume volume, long targetBlocks, CancellationToken cancellationToken)
    {
        var superblock = volume.Superblock;
        var oldBlocks = (long)superblock.BlocksCount;
        var oldGroups = volume.GroupCount;
        if (targetBlocks <= oldBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(targetBlocks));
        }

        var newGroupsLong = (targetBlocks - volume.FirstDataBlock + volume.BlocksPerGroup - 1) / volume.BlocksPerGroup;
        if (newGroupsLong > int.MaxValue)
        {
            throw new FileSystemUnsupportedFeatureException("The requested filesystem size has too many block groups.");
        }

        var newGroups = (int)newGroupsLong;
        var descriptorBlocks = volume.DescriptorBlocks;
        var newDescriptorBlocks = (newGroups + volume.DescriptorsPerBlock - 1) / volume.DescriptorsPerBlock;
        if (newDescriptorBlocks != descriptorBlocks)
        {
            throw new FileSystemUnsupportedFeatureException(
                "Growing beyond the current group descriptor table capacity is not supported.");
        }

        if (targetBlocks > long.MaxValue / volume.BlockSize)
        {
            throw new FileSystemUnsupportedFeatureException("The requested filesystem size exceeds the supported image size.");
        }

        var oldLastGroup = oldGroups - 1;
        var oldLastDescriptor = volume.Group(oldLastGroup);
        var oldLastFirst = volume.GroupFirstBlock(oldLastGroup);
        var oldLastBlocks = oldBlocks - oldLastFirst;
        var newLastBlocks = newGroups == oldGroups
            ? targetBlocks - oldLastFirst
            : volume.BlocksPerGroup;
        var oldLastBitmap = BuildExtendedLastGroupBitmap(volume, oldLastDescriptor, oldLastFirst, oldLastBlocks, newLastBlocks);

        var newGroupDescriptors = new Ext4MaintenanceGroupDescriptor[newGroups];
        var newGroupBitmaps = new Dictionary<int, byte[]>();
        for (var group = 0; group < oldGroups; group++)
        {
            newGroupDescriptors[group] = volume.Group(group);
        }

        for (var group = oldGroups; group < newGroups; group++)
        {
            var descriptor = new Ext4MaintenanceGroupDescriptor(new byte[volume.DescriptorSize], volume.DescriptorSize);
            newGroupDescriptors[group] = descriptor;
            var firstBlock = (long)group * volume.BlocksPerGroup + volume.FirstDataBlock;
            var groupBlocks = targetBlocks - firstBlock;
            if (groupBlocks <= 0 || groupBlocks > volume.BlocksPerGroup)
            {
                throw new FileSystemCorruptedException($"Block group {group} has an invalid block count {groupBlocks}.");
            }

            var cursor = firstBlock;
            var hasSuper = superblock.GroupHasSuper(group);
            if (hasSuper)
            {
                cursor++;
                cursor += descriptorBlocks;
            }

            var blockBitmapBlock = cursor;
            var inodeBitmapBlock = cursor + 1;
            var inodeTableBlock = cursor + 2;
            var metadataCount = (inodeTableBlock + volume.InodeBlocksPerGroup) - firstBlock;
            if (metadataCount > volume.BlocksPerGroup)
            {
                throw new FileSystemUnsupportedFeatureException(
                    $"Block group {group} cannot hold its metadata within {volume.BlocksPerGroup} blocks.");
            }

            descriptor.BlockBitmap = blockBitmapBlock;
            descriptor.InodeBitmap = inodeBitmapBlock;
            descriptor.InodeTable = inodeTableBlock;
            descriptor.Flags = Ext4MaintenanceConstants.GroupFlagInodeZeroed;
            descriptor.FreeInodesCount = volume.InodesPerGroup;
            descriptor.UsedDirsCount = 0;
            descriptor.ItableUnused = volume.InodesPerGroup;

            var bitmap = new byte[volume.BlockSize];
            Array.Fill(bitmap, (byte)0xFF);
            for (var local = 0L; local < groupBlocks; local++)
            {
                bitmap[local >> 3] &= (byte)~(1 << (int)(local & 7));
            }

            for (var offset = 0L; offset < metadataCount; offset++)
            {
                var local = offset;
                bitmap[local >> 3] |= (byte)(1 << (int)(local & 7));
            }

            var freeBlocks = groupBlocks - metadataCount;
            descriptor.FreeBlocksCount = freeBlocks;
            if (superblock.HasMetadataCsum)
            {
                var checksumLength = (int)((volume.BlocksPerGroup + 7) / 8);
                checksumLength = Math.Min(checksumLength, bitmap.Length);
                descriptor.BlockBitmapChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, bitmap.AsSpan(0, checksumLength));
            }

            newGroupBitmaps[group] = bitmap;
            _ = inodeBitmapBlock;
        }

        if (superblock.HasMetadataCsum)
        {
            var oldLastChecksumLength = (int)((volume.BlocksPerGroup + 7) / 8);
            oldLastChecksumLength = Math.Min(oldLastChecksumLength, oldLastBitmap.Length);
            oldLastDescriptor.BlockBitmapChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed,
                oldLastBitmap.AsSpan(0, oldLastChecksumLength));
        }

        var newInodeCount = (ulong)volume.InodesPerGroup * (ulong)newGroups;
        if (newInodeCount > uint.MaxValue)
        {
            throw new FileSystemUnsupportedFeatureException("The requested filesystem size has too many inodes.");
        }

        superblock.BlocksCount = (ulong)targetBlocks;
        superblock.InodesCount = (uint)newInodeCount;
        volume.SetLength(checked(targetBlocks * volume.BlockSize));
        volume.ReplaceGroups(newGroupDescriptors);

        long totalFreeBlocks = 0;
        long totalFreeInodes = 0;
        foreach (var descriptor in newGroupDescriptors)
        {
            totalFreeBlocks += descriptor.FreeBlocksCount;
            totalFreeInodes += descriptor.FreeInodesCount;
        }

        superblock.FreeBlocksCount = (ulong)totalFreeBlocks;
        superblock.FreeInodesCount = (uint)totalFreeInodes;
        superblock.ReservedBlocksCount = Math.Min(superblock.ReservedBlocksCount,
            Math.Min(superblock.FreeBlocksCount, superblock.BlocksCount - 1));

        volume.WriteBlockBitmap(oldLastGroup, oldLastBitmap);
        foreach (var (group, bitmap) in newGroupBitmaps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            volume.WriteBlockBitmap(group, bitmap);
        }

        volume.WriteMetadataAndBackups();
    }

    private static byte[] BuildExtendedLastGroupBitmap(Ext4MaintenanceVolume volume, Ext4MaintenanceGroupDescriptor descriptor,
        long groupFirst, long oldGroupBlocks, long newGroupBlocks)
    {
        var superblock = volume.Superblock;
        var bitmapBits = (int)Math.Min(volume.BlocksPerGroup, (long)volume.BlockSize * 8);
        if ((descriptor.Flags & Ext4MaintenanceConstants.GroupFlagBlockUninit) == 0)
        {
            byte[] bitmap;
            try
            {
                bitmap = volume.ReadBlockBitmap(volume.GroupOfBlock(groupFirst));
            }
            catch (FileSystemCorruptedException)
            {
                throw new FileSystemCorruptedException($"Block bitmap of the last group at block {groupFirst} cannot be read.");
            }

            var limit = (int)Math.Min(newGroupBlocks, bitmapBits);
            for (var local = (int)Math.Min(oldGroupBlocks, bitmapBits); local < limit; local++)
            {
                bitmap[local >> 3] &= (byte)~(1 << (local & 7));
            }

            for (var local = limit; local < bitmapBits; local++)
            {
                bitmap[local >> 3] |= (byte)(1 << (local & 7));
            }

            descriptor.FreeBlocksCount += newGroupBlocks - oldGroupBlocks;
            descriptor.Flags &= unchecked((ushort)~Ext4MaintenanceConstants.GroupFlagBlockUninit);
            return bitmap;
        }

        var rebuilt = new byte[volume.BlockSize];
        Array.Fill(rebuilt, (byte)0xFF);
        var groupIndex = volume.GroupOfBlock(groupFirst);
        var limitRebuilt = (int)Math.Min(newGroupBlocks, bitmapBits);
        for (var local = 0; local < limitRebuilt; local++)
        {
            rebuilt[local >> 3] &= (byte)~(1 << (local & 7));
        }

        var hasSuper = groupIndex == 0 || superblock.GroupHasSuper(groupIndex);
        for (var local = 0; local < limitRebuilt; local++)
        {
            var block = groupFirst + local;
            if (block == descriptor.BlockBitmap || block == descriptor.InodeBitmap
                || (block >= descriptor.InodeTable && block < descriptor.InodeTable + volume.InodeBlocksPerGroup)
                || (hasSuper && (block == groupFirst || (block > groupFirst && block < groupFirst + 1 + volume.DescriptorBlocks))))
            {
                rebuilt[local >> 3] |= (byte)(1 << (local & 7));
            }
        }

        var used = 0L;
        for (var local = 0L; local < newGroupBlocks && local < bitmapBits; local++)
        {
            if ((rebuilt[(int)(local >> 3)] & (1 << (int)(local & 7))) != 0)
            {
                used++;
            }
        }

        descriptor.FreeBlocksCount = newGroupBlocks - used;
        descriptor.Flags &= unchecked((ushort)~Ext4MaintenanceConstants.GroupFlagBlockUninit);
        return rebuilt;
    }
}