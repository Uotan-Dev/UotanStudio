namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed partial class Ext4MaintenanceChecker
{
    private readonly Dictionary<int, byte[]> blockBitmapsToWrite = new();
    private readonly Dictionary<int, byte[]> inodeBitmapsToWrite = new();

    private void ValidateGroupDescriptors()
    {
        cancellationToken.ThrowIfCancellationRequested();
        var superblock = volume.Superblock;
        var descriptorBlocks = volume.DescriptorBlocks;
        var blocksCount = superblock.BlocksCount;
        for (var group = 0; group < volume.GroupCount; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptor = volume.Group(group);
            if (!descriptor.VerifyChecksum(superblock, group, volume.CsumSeed))
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupDescriptorChecksumMismatch,
                    $"Group {group} descriptor checksum does not match its bytes.", group: group, repaired: repaired,
                    repairAction: repaired ? "Updated the group descriptor checksum." : null);
            }

            var invalid = descriptor.BlockBitmap < volume.FirstDataBlock || (ulong)descriptor.BlockBitmap >= blocksCount
                || descriptor.InodeBitmap < volume.FirstDataBlock || (ulong)descriptor.InodeBitmap >= blocksCount
                || descriptor.InodeTable < volume.FirstDataBlock || (ulong)descriptor.InodeTable >= blocksCount
                || (ulong)descriptor.InodeTable + (ulong)volume.InodeBlocksPerGroup > blocksCount;
            if (invalid)
            {
                invalidGroups[group] = true;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupDescriptorOutOfRange,
                    $"Group {group} descriptor points its block bitmap, inode bitmap or inode table outside the filesystem.",
                    group: group);
                continue;
            }

            var firstBlock = volume.GroupFirstBlock(group);
            if (firstBlock < 0 || (ulong)firstBlock >= blocksCount)
            {
                continue;
            }

            if (volume.GroupHasBackupSuper(group) || group == 0)
            {
                AddMetadataBlock(firstBlock, group);
                for (var offset = 1; offset <= descriptorBlocks + superblock.ReservedGdtBlocks; offset++)
                {
                    AddMetadataBlock(firstBlock + offset, group);
                }
            }

            AddMetadataBlock(descriptor.BlockBitmap, group);
            AddMetadataBlock(descriptor.InodeBitmap, group);
            for (var offset = 0; offset < volume.InodeBlocksPerGroup; offset++)
            {
                AddMetadataBlock(descriptor.InodeTable + offset, group);
            }
        }
    }

    private void AddMetadataBlock(long block, int group)
    {
        if (block < volume.FirstDataBlock || (ulong)block >= volume.Superblock.BlocksCount)
        {
            return;
        }

        if (!metadataBlocks.Add(block))
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupDescriptorOutOfRange,
                $"Metadata block {block} in group {group} overlaps another metadata block.", block: block, group: group);
        }
    }

    private void ValidateBlockBitmaps()
    {
        ReportProgress("block-bitmaps", 0, volume.GroupCount);
        var superblock = volume.Superblock;
        var dataClaims = new Dictionary<long, uint>();
        var xattrOwners = new Dictionary<long, HashSet<uint>>();
        foreach (var analysis in analyses.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!analysis.Live)
            {
                continue;
            }

            if (analysis.Number == 7 && superblock.HasResizeInode)
            {
                continue;
            }

            foreach (var run in analysis.Mapping.Runs)
            {
                for (var i = 0; i < run.Length; i++)
                {
                    ClaimDataBlock(run.Physical + i, analysis.Number, dataClaims, xattrOwners);
                }
            }

            foreach (var treeBlock in analysis.Mapping.TreeBlocks)
            {
                ClaimDataBlock(treeBlock, analysis.Number, dataClaims, xattrOwners);
            }

            if (analysis.XattrBlock != 0)
            {
                ClaimXattrBlock(analysis.XattrBlock, analysis.Number, dataClaims, xattrOwners);
            }
        }

        var groupsValid = true;
        for (var group = 0; group < volume.GroupCount; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (invalidGroups[group])
            {
                groupsValid = false;
                continue;
            }

            var descriptor = volume.Group(group);
            var firstBlock = volume.GroupFirstBlock(group);
            var groupBlocks = volume.GroupBlockCount(group);
            if (groupBlocks <= 0)
            {
                continue;
            }

            var blocksPerGroup = volume.BlocksPerGroup;
            var bitmapBits = (int)Math.Min(blocksPerGroup, (long)volume.BlockSize * 8);
            var expected = new byte[volume.BlockSize];
            Array.Fill(expected, (byte)0xFF);
            var usedInGroup = 0;
            var liveInGroup = 0;
            var metadataInGroup = 0;
            for (var local = 0; local < groupBlocks && local < bitmapBits; local++)
            {
                var block = firstBlock + local;
                var isMetadata = metadataBlocks.Contains(block);
                var isLive = dataClaims.ContainsKey(block) || xattrOwners.ContainsKey(block);
                var used = isMetadata || isLive;
                if (used)
                {
                    expected[local >> 3] |= (byte)(1 << (local & 7));
                    usedInGroup++;
                }
                else
                {
                    expected[local >> 3] &= (byte)~(1 << (local & 7));
                }

                if (isMetadata)
                {
                    metadataInGroup++;
                }

                if (isLive && !isMetadata)
                {
                    liveInGroup++;
                }
            }

            var uninitialized = (descriptor.Flags & Ext4MaintenanceConstants.GroupFlagBlockUninit) != 0;
            var skipCompare = false;
            if (uninitialized && liveInGroup > 0)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFlagMismatch,
                    $"Group {group} is flagged with an uninitialized block bitmap but holds {liveInGroup} live data blocks.",
                    group: group, repaired: repaired, repairAction: repaired ? "Cleared the uninitialized block bitmap flag." : null);
                if (repaired)
                {
                    descriptor.Flags &= unchecked((ushort)~Ext4MaintenanceConstants.GroupFlagBlockUninit);
                    uninitialized = false;
                    skipCompare = true;
                }
            }

            if (uninitialized)
            {
                var expectedFree = groupBlocks - metadataInGroup;
                groupFreeBlocks[group] = (int)expectedFree;
                if (descriptor.FreeBlocksCount != expectedFree)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFreeBlocksMismatch,
                        $"Group {group} free block count {descriptor.FreeBlocksCount} differs from {expectedFree}.",
                        group: group, repaired: repaired, repairAction: repaired ? "Updated the group free block count." : null);
                    if (repaired)
                    {
                        descriptor.FreeBlocksCount = expectedFree;
                    }
                }

                continue;
            }

            byte[] actual;
            try
            {
                actual = volume.ReadBlockBitmap(group);
            }
            catch (FileSystemCorruptedException)
            {
                invalidGroups[group] = true;
                groupsValid = false;
                continue;
            }

            var paddingMismatches = 0;
            if (!skipCompare)
            {
                for (var local = 0; local < bitmapBits && !budgetExhausted; local++)
                {
                    var actualBit = (actual[local >> 3] & (1 << (local & 7))) != 0;
                    var expectedBit = (expected[local >> 3] & (1 << (local & 7))) != 0;
                    if (actualBit == expectedBit)
                    {
                        continue;
                    }

                    if (local >= groupBlocks)
                    {
                        paddingMismatches++;
                        continue;
                    }

                    var block = firstBlock + local;
                    if (expectedBit)
                    {
                        dataClaims.TryGetValue(block, out var owner);
                        AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockReferencedButFree,
                            $"Block {block} is referenced but marked free in the group {group} block bitmap.",
                            inode: owner == 0 ? null : owner, block: block, group: group, repaired: repair,
                            repairAction: repair ? "Rebuilt the group block bitmap." : null);
                    }
                    else
                    {
                        AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockAllocatedButUnused,
                            $"Block {block} is marked allocated in the group {group} block bitmap but is not referenced.",
                            block: block, group: group, repaired: repair, repairAction: repair ? "Rebuilt the group block bitmap." : null);
                    }
                }

                if (paddingMismatches > 0)
                {
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockBitmapPaddingMismatch,
                        $"Group {group} block bitmap has {paddingMismatches} padding bits beyond the filesystem end marked free.",
                        group: group, repaired: repair, repairAction: repair ? "Set the trailing bitmap padding bits." : null);
                }
            }

            var expectedFreeBlocks = groupBlocks - usedInGroup;
            groupFreeBlocks[group] = (int)expectedFreeBlocks;
            if (descriptor.FreeBlocksCount != expectedFreeBlocks)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFreeBlocksMismatch,
                    $"Group {group} free block count {descriptor.FreeBlocksCount} differs from {expectedFreeBlocks}.",
                    group: group, repaired: repaired, repairAction: repaired ? "Updated the group free block count." : null);
                if (repaired)
                {
                    descriptor.FreeBlocksCount = expectedFreeBlocks;
                }
            }

            if (superblock.HasMetadataCsum)
            {
                var checksumLength = (int)((blocksPerGroup + 7) / 8);
                checksumLength = Math.Min(checksumLength, actual.Length);
                var stored = descriptor.BlockBitmapChecksum;
                var actualChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, actual.AsSpan(0, checksumLength));
                if (stored != actualChecksum)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockBitmapChecksumMismatch,
                        $"Group {group} block bitmap checksum does not match its bytes.", group: group, repaired: repaired,
                        repairAction: repaired ? "Updated the block bitmap checksum." : null);
                }

                if (repair)
                {
                    descriptor.BlockBitmapChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, expected.AsSpan(0, checksumLength));
                }
            }

            if (repair)
            {
                blockBitmapsToWrite[group] = expected;
            }
        }

        allGroupsValid = groupsValid;
    }

    private void ClaimDataBlock(long block, uint inodeNumber, Dictionary<long, uint> dataClaims,
        Dictionary<long, HashSet<uint>> xattrOwners)
    {
        if (metadataBlocks.Contains(block))
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockDuplicateClaim,
                $"Block {block} is claimed by inode {inodeNumber} and also belongs to filesystem metadata.",
                inode: inodeNumber, block: block);
        }

        if (dataClaims.TryGetValue(block, out var existing) && existing != inodeNumber)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockDuplicateClaim,
                $"Block {block} is claimed by both inode {existing} and inode {inodeNumber}.",
                inode: inodeNumber, block: block);
        }
        else if (!dataClaims.ContainsKey(block))
        {
            dataClaims[block] = inodeNumber;
        }

        if (xattrOwners.TryGetValue(block, out var owners) && !owners.Contains(inodeNumber))
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockDuplicateClaim,
                $"Block {block} is claimed as data by inode {inodeNumber} and as an extended attribute block by another inode.",
                inode: inodeNumber, block: block);
        }
    }

    private void ClaimXattrBlock(long block, uint inodeNumber, Dictionary<long, uint> dataClaims,
        Dictionary<long, HashSet<uint>> xattrOwners)
    {
        if (metadataBlocks.Contains(block))
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockDuplicateClaim,
                $"Extended attribute block {block} of inode {inodeNumber} overlaps filesystem metadata.",
                inode: inodeNumber, block: block);
        }

        if (dataClaims.TryGetValue(block, out var dataOwner) && dataOwner != inodeNumber)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.BlockDuplicateClaim,
                $"Extended attribute block {block} of inode {inodeNumber} is also claimed as data by inode {dataOwner}.",
                inode: inodeNumber, block: block);
        }

        if (!xattrOwners.TryGetValue(block, out var owners))
        {
            owners = new HashSet<uint>();
            xattrOwners[block] = owners;
        }

        owners.Add(inodeNumber);
    }

    private void ValidateInodeBitmaps()
    {
        ReportProgress("inode-bitmaps", 0, volume.GroupCount);
        var superblock = volume.Superblock;
        var allValid = true;
        for (var group = 0; group < volume.GroupCount; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (invalidGroups[group])
            {
                allValid = false;
                continue;
            }

            var descriptor = volume.Group(group);
            var ipg = volume.InodesPerGroup;
            var firstInode = (long)group * ipg + 1;
            var uninitialized = (descriptor.Flags & Ext4MaintenanceConstants.GroupFlagInodeUninit) != 0;
            var hasAllocated = false;
            for (var local = 0L; local < ipg; local++)
            {
                var inodeNumber = firstInode + local;
                if (inodeNumber <= scanLimit && IsFinallyAllocated((uint)inodeNumber))
                {
                    hasAllocated = true;
                    break;
                }
            }

            var skipCompare = false;
            if (uninitialized && hasAllocated)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFlagMismatch,
                    $"Group {group} is flagged with an uninitialized inode bitmap but contains allocated inodes.",
                    group: group, repaired: repaired, repairAction: repaired ? "Cleared the uninitialized inode bitmap flag." : null);
                if (repaired)
                {
                    descriptor.Flags &= unchecked((ushort)~Ext4MaintenanceConstants.GroupFlagInodeUninit);
                    uninitialized = false;
                    skipCompare = true;
                }
            }

            if (uninitialized)
            {
                var expectedFree = ipg;
                if (descriptor.FreeInodesCount != expectedFree)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFreeInodesMismatch,
                        $"Group {group} free inode count {descriptor.FreeInodesCount} differs from {expectedFree}.",
                        group: group, repaired: repaired, repairAction: repaired ? "Updated the group free inode count." : null);
                    if (repaired)
                    {
                        descriptor.FreeInodesCount = expectedFree;
                    }
                }

                if (descriptor.UsedDirsCount != 0)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupUsedDirsMismatch,
                        $"Group {group} used directory count {descriptor.UsedDirsCount} differs from 0.",
                        group: group, repaired: repaired, repairAction: repaired ? "Updated the group used directory count." : null);
                    if (repaired)
                    {
                        descriptor.UsedDirsCount = 0;
                    }
                }

                if (descriptor.ItableUnused != ipg)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupInodeTableUnusedMismatch,
                        $"Group {group} unused inode tail {descriptor.ItableUnused} differs from {ipg}.",
                        group: group, repaired: repaired, repairAction: repaired ? "Updated the group unused inode tail." : null);
                    if (repaired)
                    {
                        descriptor.ItableUnused = ipg;
                    }
                }

                continue;
            }

            var expected = new byte[volume.BlockSize];
            Array.Fill(expected, (byte)0xFF);
            for (var local = 0L; local < ipg; local++)
            {
                var inodeNumber = firstInode + local;
                var allocated = inodeNumber <= scanLimit && IsFinallyAllocated((uint)inodeNumber);
                if (allocated)
                {
                    expected[local >> 3] |= (byte)(1 << (int)(local & 7));
                }
                else
                {
                    expected[local >> 3] &= (byte)~(1 << (int)(local & 7));
                }
            }

            byte[] actual;
            try
            {
                actual = volume.ReadInodeBitmap(group);
            }
            catch (FileSystemCorruptedException)
            {
                invalidGroups[group] = true;
                allValid = false;
                continue;
            }

            var rebuild = repair;
            for (var local = 0L; local < ipg && !budgetExhausted && !skipCompare; local++)
            {
                var actualBit = (actual[local >> 3] & (1 << (int)(local & 7))) != 0;
                var expectedBit = (expected[local >> 3] & (1 << (int)(local & 7))) != 0;
                if (actualBit == expectedBit)
                {
                    continue;
                }

                var inodeNumber = (uint)(firstInode + local);
                if (actualBit && !expectedBit)
                {
                    if (handledInodeBitmapIssues.Contains(inodeNumber))
                    {
                        continue;
                    }

                    addBitmapIssue(inodeNumber, Ext4MaintenanceIssueKind.InodeBitmapMismatch,
                        $"Inode bitmap of group {group} marks inode {inodeNumber} allocated but the inode is not live.");
                }
                else
                {
                    if (handledInodeBitmapIssues.Contains(inodeNumber))
                    {
                        continue;
                    }

                    if (inodeNumber < firstIno)
                    {
                        addBitmapIssue(inodeNumber, Ext4MaintenanceIssueKind.InodeBitmapMismatch,
                            $"Reserved inode {inodeNumber} is not marked allocated in its inode bitmap.");
                    }
                    else
                    {
                        addBitmapIssue(inodeNumber, Ext4MaintenanceIssueKind.InodeReferencedButFree,
                            $"Inode {inodeNumber} is referenced but not marked allocated in its inode bitmap.");
                    }
                }
            }

            var usedDirs = 0L;
            var allocatedCount = 0L;
            var trailingUnused = 0L;
            var countingTrailing = true;
            for (var local = ipg - 1; local >= 0; local--)
            {
                var inodeNumber = firstInode + local;
                var allocated = inodeNumber <= scanLimit && IsFinallyAllocated((uint)inodeNumber);
                if (countingTrailing)
                {
                    if (allocated)
                    {
                        countingTrailing = false;
                    }
                    else
                    {
                        trailingUnused++;
                    }
                }
            }

            for (var local = 0L; local < ipg; local++)
            {
                var inodeNumber = firstInode + local;
                if (inodeNumber > scanLimit || !IsFinallyAllocated((uint)inodeNumber))
                {
                    continue;
                }

                allocatedCount++;
                if (analyses.TryGetValue((uint)inodeNumber, out var analysis) && analysis.Live && analysis.Inode.IsDirectory)
                {
                    usedDirs++;
                }
            }

            var freeInodes = ipg - allocatedCount;
            if (descriptor.FreeInodesCount != freeInodes)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupFreeInodesMismatch,
                    $"Group {group} free inode count {descriptor.FreeInodesCount} differs from {freeInodes}.",
                    group: group, repaired: repaired, repairAction: repaired ? "Updated the group free inode count." : null);
                if (repaired)
                {
                    descriptor.FreeInodesCount = freeInodes;
                }
            }

            if (descriptor.UsedDirsCount != usedDirs)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupUsedDirsMismatch,
                    $"Group {group} used directory count {descriptor.UsedDirsCount} differs from {usedDirs}.",
                    group: group, repaired: repaired, repairAction: repaired ? "Updated the group used directory count." : null);
                if (repaired)
                {
                    descriptor.UsedDirsCount = usedDirs;
                }
            }

            if (descriptor.ItableUnused > trailingUnused || descriptor.ItableUnused > freeInodes)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.GroupInodeTableUnusedMismatch,
                    $"Group {group} unused inode tail {descriptor.ItableUnused} is larger than the trailing unused count {trailingUnused}.",
                    group: group, repaired: repaired, repairAction: repaired ? "Updated the group unused inode tail." : null);
                if (repaired)
                {
                    descriptor.ItableUnused = trailingUnused;
                }
            }
            else if (repair)
            {
                descriptor.ItableUnused = trailingUnused;
            }

            if (superblock.HasMetadataCsum)
            {
                var checksumLength = (int)((ipg + 7) / 8);
                checksumLength = Math.Min(checksumLength, actual.Length);
                var stored = descriptor.InodeBitmapChecksum;
                var actualChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, actual.AsSpan(0, checksumLength));
                if (stored != actualChecksum)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeBitmapChecksumMismatch,
                        $"Group {group} inode bitmap checksum does not match its bytes.", group: group, repaired: repaired,
                        repairAction: repaired ? "Updated the inode bitmap checksum." : null);
                }

                if (repair)
                {
                    descriptor.InodeBitmapChecksum = Ext4MaintenanceChecksums.Bitmap(volume.CsumSeed, expected.AsSpan(0, checksumLength));
                }
            }

            if (rebuild)
            {
                inodeBitmapsToWrite[group] = expected;
            }

            void addBitmapIssue(uint inodeNumber, Ext4MaintenanceIssueKind kind, string message)
            {
                handledInodeBitmapIssues.Add(inodeNumber);
                AddIssue(Ext4MaintenanceSeverity.Error, kind, message, inode: inodeNumber, group: group, repaired: repair,
                    repairAction: repair ? "Rebuilt the group inode bitmap." : null);
            }
        }

        allGroupsValid = allValid && allGroupsValid;
    }

    private bool IsFinallyAllocated(uint inodeNumber)
        => inodeNumber < firstIno || (analyses.TryGetValue(inodeNumber, out var analysis) && analysis.Live);

    private void FinalizeSuperblock()
    {
        cancellationToken.ThrowIfCancellationRequested();
        var superblock = volume.Superblock;
        if (allGroupsValid)
        {
            long totalFreeBlocks = 0;
            long totalFreeInodes = 0;
            for (var group = 0; group < volume.GroupCount; group++)
            {
                totalFreeBlocks += groupFreeBlocks[group];
                totalFreeInodes += volume.Group(group).FreeInodesCount;
            }

            if (superblock.FreeBlocksCount != (ulong)totalFreeBlocks)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockFreeBlocksMismatch,
                    $"Superblock free block count {superblock.FreeBlocksCount} differs from the group total {totalFreeBlocks}.",
                    repaired: repaired, repairAction: repaired ? "Updated the superblock free block count." : null);
                if (repaired)
                {
                    superblock.FreeBlocksCount = (ulong)totalFreeBlocks;
                }
            }

            if (superblock.FreeInodesCount != (uint)totalFreeInodes)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockFreeInodesMismatch,
                    $"Superblock free inode count {superblock.FreeInodesCount} differs from the group total {totalFreeInodes}.",
                    repaired: repaired, repairAction: repaired ? "Updated the superblock free inode count." : null);
                if (repaired)
                {
                    superblock.FreeInodesCount = (uint)totalFreeInodes;
                }
            }
        }

        if (superblock.ReservedBlocksCount >= superblock.BlocksCount || superblock.ReservedBlocksCount > superblock.FreeBlocksCount)
        {
            var repaired = repair;
            var clamped = Math.Min(superblock.ReservedBlocksCount,
                Math.Min(superblock.FreeBlocksCount, superblock.BlocksCount - 1));
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockReservedBlocksInvalid,
                $"Superblock reserved block count {superblock.ReservedBlocksCount} exceeds the usable or free block count.",
                repaired: repaired, repairAction: repaired ? "Clamped the reserved block count." : null);
            if (repaired)
            {
                superblock.ReservedBlocksCount = clamped;
            }
        }

        if (repair && !needsRecovery)
        {
            superblock.State = Ext4MaintenanceConstants.StateValid;
        }
    }

    private void WriteBitmaps()
    {
        foreach (var (group, bitmap) in blockBitmapsToWrite)
        {
            cancellationToken.ThrowIfCancellationRequested();
            volume.WriteBlockBitmap(group, bitmap);
        }

        foreach (var (group, bitmap) in inodeBitmapsToWrite)
        {
            cancellationToken.ThrowIfCancellationRequested();
            volume.WriteInodeBitmap(group, bitmap);
        }
    }
}