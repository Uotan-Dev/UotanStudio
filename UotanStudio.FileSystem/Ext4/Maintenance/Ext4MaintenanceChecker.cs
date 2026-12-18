namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceCheckOutcome
{
    internal List<Ext4MaintenanceIssue> Issues { get; } = [];

    internal int RepairedCount => Issues.Count(static issue => issue.Repaired);

    internal int ErrorCount => Issues.Count(static issue => issue.Severity == Ext4MaintenanceSeverity.Error);

    internal int WarningCount => Issues.Count(static issue => issue.Severity == Ext4MaintenanceSeverity.Warning);

    internal int UnrepairedErrorCount => Issues.Count(static issue => issue.Severity == Ext4MaintenanceSeverity.Error && !issue.Repaired);

    internal bool IsClean => UnrepairedErrorCount == 0;
}

internal sealed partial class Ext4MaintenanceChecker
{
    private readonly Ext4MaintenanceVolume volume;
    private readonly Ext4MaintenanceOptions options;
    private readonly bool repair;
    private readonly CancellationToken cancellationToken;
    private readonly Ext4MaintenanceCheckOutcome outcome = new();
    private readonly Dictionary<uint, InodeAnalysis> analyses = new();
    private readonly Dictionary<uint, Ext4MaintenanceInode> unallocatedCandidates = new();
    private readonly HashSet<uint> allocatedInodes = new();
    private readonly HashSet<uint> freedInodes = new();
    private readonly HashSet<uint> handledInodeBitmapIssues = new();
    private readonly HashSet<uint> dirtyInodes = new();
    private readonly Dictionary<long, byte[]> dirtyBlocks = new();
    private readonly HashSet<long> metadataBlocks = new();
    private readonly bool[] invalidGroups;
    private readonly int[] groupFreeBlocks;
    private readonly Dictionary<uint, int> referenceCounts = new();
    private readonly HashSet<uint> orphanInodes = new();
    private readonly HashSet<uint> orphanMarkerInodes = new();
    private readonly HashSet<uint> reportedUnreferenced = new();
    private int scanLimit;
    private uint firstIno;
    private uint lostAndFoundInode;
    private uint rootInode = 2;
    private bool needsRecovery;
    private bool budgetExhausted;
    private bool allGroupsValid = true;

    private Ext4MaintenanceChecker(Ext4MaintenanceVolume volume, Ext4MaintenanceOptions options, bool repair,
        CancellationToken cancellationToken)
    {
        this.volume = volume;
        this.options = options;
        this.repair = repair;
        this.cancellationToken = cancellationToken;
        invalidGroups = new bool[volume.GroupCount];
        groupFreeBlocks = new int[volume.GroupCount];
    }

    internal static Ext4MaintenanceCheckOutcome Run(Ext4MaintenanceVolume volume, Ext4MaintenanceOptions options, bool repair,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(volume);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        var checker = new Ext4MaintenanceChecker(volume, options, repair, cancellationToken);
        return checker.Execute();
    }

    private Ext4MaintenanceCheckOutcome Execute()
    {
        var superblock = volume.Superblock;
        if (superblock.HasMetaBg || superblock.HasBigalloc)
        {
            throw new FileSystemUnsupportedFeatureException(
                "EXT4 maintenance does not support meta_bg or bigalloc filesystems.");
        }

        CheckSuperblockBasics();
        ValidateGroupDescriptors();
        ProcessOrphans();
        ScanInodes();
        ValidateJournal();
        TraverseDirectories();
        ProcessLinks();
        ValidateXattrReferences();
        ValidateBlockBitmaps();
        ValidateInodeBitmaps();
        FinalizeSuperblock();
        if (repair)
        {
            WriteRepairs();
        }

        return outcome;
    }

    private void CheckSuperblockBasics()
    {
        ReportProgress("superblock", 0, 1);
        var superblock = volume.Superblock;
        if (superblock.HasMetadataCsum)
        {
            var computed = superblock.ComputeMetadataChecksum();
            if (superblock.Checksum != computed)
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockChecksumMismatch,
                    $"Superblock checksum 0x{superblock.Checksum:X8} does not match the computed checksum 0x{computed:X8}.",
                    repaired: repair, repairAction: repair ? "Updated superblock checksum." : null);
            }
        }

        needsRecovery = (superblock.FeatureIncompat & Ext4MaintenanceConstants.IncompatRecover) != 0;
        if (needsRecovery)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockNeedsRecovery,
                "The filesystem is marked as requiring journal recovery, which this maintenance pass does not perform.");
        }

        var state = superblock.State;
        if ((state & Ext4MaintenanceConstants.StateValid) == 0
            || (state & (Ext4MaintenanceConstants.StateError | Ext4MaintenanceConstants.StateOrphanRecovery)) != 0)
        {
            var canRepair = repair && !needsRecovery;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockStateNotClean,
                $"Superblock state 0x{state:X4} does not mark the filesystem clean.", repaired: canRepair,
                repairAction: canRepair ? "Marked the filesystem state clean." : null);
        }

        var blocksCount = superblock.BlocksCount;
        if (blocksCount <= (ulong)(long.MaxValue / volume.BlockSize))
        {
            var expectedBytes = (long)blocksCount * volume.BlockSize;
            if (volume.StreamLength < expectedBytes)
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockImageTruncated,
                    $"Image length {volume.StreamLength} is shorter than the declared filesystem size {expectedBytes}.",
                    repaired: false);
            }
            else if (volume.StreamLength > expectedBytes)
            {
                AddIssue(Ext4MaintenanceSeverity.Warning, Ext4MaintenanceIssueKind.SuperblockImageSizeMismatch,
                    $"Image length {volume.StreamLength} is longer than the declared filesystem size {expectedBytes}.");
            }
        }

        if (superblock.BlocksPerGroup > (ulong)volume.BlockSize * 8 || superblock.BlocksPerGroup == 0)
        {
            allGroupsValid = false;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockGeometryInvalid,
                $"Blocks per group {superblock.BlocksPerGroup} is inconsistent with block size {volume.BlockSize}.");
        }

        if (superblock.FirstDataBlock > 1
            || (volume.BlockSize == 1024 && superblock.FirstDataBlock != 1)
            || (volume.BlockSize > 1024 && superblock.FirstDataBlock != 0))
        {
            allGroupsValid = false;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockGeometryInvalid,
                $"First data block {superblock.FirstDataBlock} is inconsistent with block size {volume.BlockSize}.");
        }

        var product = (ulong)volume.InodesPerGroup * (ulong)volume.GroupCount;
        if (product > uint.MaxValue)
        {
            throw new FileSystemCorruptedException("ext4 inode count exceeds the addressable range.");
        }

        if (superblock.InodesCount != (uint)product)
        {
            var repaired = repair;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.SuperblockInodeCountMismatch,
                $"Superblock inode count {superblock.InodesCount} differs from {volume.GroupCount} groups of {volume.InodesPerGroup} inodes.",
                repaired: repaired, repairAction: repaired ? "Set the inode count from the group geometry." : null);
            if (repaired)
            {
                superblock.InodesCount = (uint)product;
            }
        }

        scanLimit = (int)Math.Min(superblock.InodesCount, product);
        var configuredFirstIno = superblock.RevLevel == 0 ? 11u : superblock.FirstIno;
        if (configuredFirstIno == 0 || configuredFirstIno > (uint)scanLimit)
        {
            configuredFirstIno = Math.Min(11u, (uint)scanLimit);
        }

        firstIno = configuredFirstIno;
    }

    private void ProcessOrphans()
    {
        var superblock = volume.Superblock;
        if (superblock.LastOrphan == 0)
        {
            return;
        }

        ReportProgress("orphans", 0, 1);
        var visited = new HashSet<uint>();
        var current = superblock.LastOrphan;
        while (current != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (current > (uint)scanLimit || !visited.Add(current))
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeOrphanListInvalid,
                    $"Orphan inode chain entry {current} is outside the valid inode range or repeats.", inode: current);
                break;
            }

            Ext4MaintenanceInode inode;
            try
            {
                inode = new Ext4MaintenanceInode(volume.ReadInode(current));
            }
            catch (FileSystemCorruptedException)
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeOrphanListInvalid,
                    $"Orphan inode {current} cannot be read from the inode table.", inode: current);
                break;
            }

            var next = inode.DeletionTime;
            var freed = inode.LinksCount == 0;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeOrphan,
                $"Inode {current} is on the orphan list with link count {inode.LinksCount}.", inode: current, repaired: repair,
                repairAction: repair ? (freed ? "Freed the orphan inode." : "Cleared the orphan deletion marker.") : null);
            orphanInodes.Add(current);
            if (repair)
            {
                if (freed)
                {
                    freedInodes.Add(current);
                    handledInodeBitmapIssues.Add(current);
                    dirtyInodes.Add(current);
                }
                else
                {
                    orphanMarkerInodes.Add(current);
                }
            }

            current = next;
        }

        if (repair)
        {
            superblock.LastOrphan = 0;
        }
    }

    private void ScanInodes()
    {
        ReportProgress("inodes", 0, scanLimit);
        for (var group = 0; group < volume.GroupCount; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (invalidGroups[group])
            {
                continue;
            }

            var descriptor = volume.Group(group);
            if ((descriptor.Flags & Ext4MaintenanceConstants.GroupFlagInodeUninit) != 0)
            {
                continue;
            }

            try
            {
                var bitmap = volume.ReadInodeBitmap(group);
                var firstInode = (uint)((long)group * volume.InodesPerGroup + 1);
                for (var local = 0; local < volume.InodesPerGroup; local++)
                {
                    if ((bitmap[local >> 3] & (1 << (local & 7))) == 0)
                    {
                        continue;
                    }

                    var inodeNumber = (uint)(firstInode + local);
                    if (inodeNumber <= (uint)scanLimit && !freedInodes.Contains(inodeNumber))
                    {
                        allocatedInodes.Add(inodeNumber);
                    }
                }
            }
            catch (FileSystemCorruptedException)
            {
                continue;
            }
        }

        for (var inodeNumber = 1u; inodeNumber < firstIno && inodeNumber <= (uint)scanLimit; inodeNumber++)
        {
            allocatedInodes.Add(inodeNumber);
        }

        var reader = new Ext4MaintenanceInodeTableReader(volume);
        for (var inodeNumber = 1u; inodeNumber <= (uint)scanLimit; inodeNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((inodeNumber & 0xFF) == 0)
            {
                ReportProgress("inodes", (int)inodeNumber, scanLimit);
            }

            if (budgetExhausted)
            {
                break;
            }

            if (freedInodes.Contains(inodeNumber))
            {
                handledInodeBitmapIssues.Add(inodeNumber);
                dirtyInodes.Add(inodeNumber);
                continue;
            }

            var isAllocated = allocatedInodes.Contains(inodeNumber);
            Ext4MaintenanceInode inode;
            try
            {
                inode = new Ext4MaintenanceInode(reader.Read(inodeNumber));
            }
            catch (FileSystemCorruptedException)
            {
                continue;
            }

            if (isAllocated)
            {
                if (inodeNumber < firstIno)
                {
                    if (inode.IsEmpty || !inode.IsValidType)
                    {
                        continue;
                    }

                    if (orphanMarkerInodes.Remove(inodeNumber))
                    {
                        inode.DeletionTime = 0;
                        dirtyInodes.Add(inodeNumber);
                    }

                    AnalyzeInode(inodeNumber, inode);
                    continue;
                }

                if (orphanMarkerInodes.Remove(inodeNumber))
                {
                    inode.DeletionTime = 0;
                    dirtyInodes.Add(inodeNumber);
                }

                if (inode.IsEmpty)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeMarkedUnused,
                        $"Inode {inodeNumber} is marked allocated but its record is empty.", inode: inodeNumber, repaired: repaired,
                        repairAction: repaired ? "Cleared the empty inode and its bitmap bit." : null);
                    if (repaired)
                    {
                        freedInodes.Add(inodeNumber);
                        allocatedInodes.Remove(inodeNumber);
                        handledInodeBitmapIssues.Add(inodeNumber);
                        dirtyInodes.Add(inodeNumber);
                    }

                    continue;
                }

                if (!inode.IsValidType)
                {
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeModeInvalid,
                        $"Inode {inodeNumber} has an invalid mode 0x{inode.Mode:X4}.", inode: inodeNumber, repaired: repaired,
                        repairAction: repaired ? "Cleared the invalid inode and its bitmap bit." : null);
                    if (repaired)
                    {
                        freedInodes.Add(inodeNumber);
                        allocatedInodes.Remove(inodeNumber);
                        handledInodeBitmapIssues.Add(inodeNumber);
                        dirtyInodes.Add(inodeNumber);
                    }

                    continue;
                }

                if (inode.DeletionTime != 0 && inode.LinksCount == 0)
                {
                    reportedUnreferenced.Add(inodeNumber);
                    var repaired = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeUnreferenced,
                        $"Inode {inodeNumber} is marked allocated but has zero links and a deletion time.", inode: inodeNumber,
                        repaired: repaired, repairAction: repaired ? "Freed the deleted inode and its bitmap bit." : null);
                    if (repaired)
                    {
                        freedInodes.Add(inodeNumber);
                        allocatedInodes.Remove(inodeNumber);
                        handledInodeBitmapIssues.Add(inodeNumber);
                        dirtyInodes.Add(inodeNumber);
                        continue;
                    }
                }

                AnalyzeInode(inodeNumber, inode);
            }
            else
            {
                if (!inode.IsEmpty && inode.IsValidType && inode.DeletionTime == 0)
                {
                    unallocatedCandidates[inodeNumber] = inode;
                }
            }
        }
    }

    private void ValidateJournal()
    {
        cancellationToken.ThrowIfCancellationRequested();
        var superblock = volume.Superblock;
        if (!superblock.HasJournal)
        {
            return;
        }

        var journalInodeNumber = superblock.JournalInum;
        if (journalInodeNumber == 0 || journalInodeNumber > (uint)scanLimit
            || !analyses.TryGetValue(journalInodeNumber, out var analysis) || !analysis.Live
            || !analysis.Inode.IsRegularFile || !analysis.Mapping.Reliable)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.JournalInodeInvalid,
                $"Journal inode {journalInodeNumber} is missing, not a regular file or has an invalid mapping.",
                inode: journalInodeNumber);
            return;
        }

        var blockCount = analysis.Inode.Size <= 0 ? 0 : (analysis.Inode.Size + volume.BlockSize - 1) / volume.BlockSize;
        if (analysis.Mapping.DataBlockCount < blockCount)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.JournalInodeInvalid,
                $"Journal inode {journalInodeNumber} maps fewer blocks than its declared size.", inode: journalInodeNumber);
            return;
        }

        if (!TryMapLogical(analysis.Mapping, 0, out var journalBlock))
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.JournalSuperblockInvalid,
                $"Journal inode {journalInodeNumber} has no mapped superblock block.", inode: journalInodeNumber);
            return;
        }

        try
        {
            var block = volume.ReadBlock(journalBlock);
            var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(0));
            if (magic != Ext4MaintenanceConstants.JournalMagic)
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.JournalSuperblockInvalid,
                    $"Journal superblock at block {journalBlock} has invalid magic 0x{magic:X8}.",
                    inode: journalInodeNumber, block: journalBlock);
            }
        }
        catch (FileSystemCorruptedException)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.JournalSuperblockInvalid,
                $"Journal superblock at block {journalBlock} lies outside the image bounds.",
                inode: journalInodeNumber, block: journalBlock);
        }
    }

    private InodeAnalysis AnalyzeInode(uint inodeNumber, Ext4MaintenanceInode inode)
    {
        if (analyses.TryGetValue(inodeNumber, out var existing))
        {
            return existing;
        }

        var superblock = volume.Superblock;
        if (superblock.HasMetadataCsum && !inode.VerifyChecksum(volume.CsumSeed, inodeNumber))
        {
            var repaired = repair;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeChecksumMismatch,
                $"Inode {inodeNumber} checksum does not match its record.", inode: inodeNumber, repaired: repaired,
                repairAction: repaired ? "Updated the inode checksum." : null);
            if (repaired)
            {
                inode.UpdateChecksum(volume.CsumSeed, inodeNumber);
                dirtyInodes.Add(inodeNumber);
            }
        }

        var mapping = Ext4MaintenanceMappingParser.Parse(volume, inodeNumber, inode, repair, dirtyBlocks);
        foreach (var problem in mapping.Problems)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, problem.Kind, $"Inode {inodeNumber}: {problem.Message}", inode: inodeNumber,
                block: problem.Block, repaired: problem.Repaired,
                repairAction: problem.Repaired ? "Repaired the extent tree metadata." : null);
        }

        if (mapping.Problems.Any(static problem => problem.Repaired))
        {
            dirtyInodes.Add(inodeNumber);
        }

        var analysis = new InodeAnalysis
        {
            Number = inodeNumber,
            Inode = inode,
            Mapping = mapping,
        };

        var inlineProblems = new List<Ext4XattrProblem>();
        var inlineEntries = Ext4MaintenanceXattr.ParseInline(inode, volume.InodeSize, out inlineProblems);
        foreach (var problem in inlineProblems)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, problem.Kind, $"Inode {inodeNumber}: {problem.Message}", inode: inodeNumber);
        }

        if (inlineEntries is not null)
        {
            foreach (var entry in inlineEntries)
            {
                if (entry.ValueInode == 0)
                {
                    continue;
                }

                ValidateEaInode(inodeNumber, entry);
            }
        }

        var fileAcl = inode.FileAcl;
        if (fileAcl != 0)
        {
            if (fileAcl < volume.FirstDataBlock || (ulong)fileAcl >= superblock.BlocksCount)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrBlockOutOfRange,
                    $"Inode {inodeNumber} points its extended attribute block to {fileAcl} outside the filesystem.",
                    inode: inodeNumber, block: fileAcl, repaired: repaired,
                    repairAction: repaired ? "Cleared the out-of-range extended attribute block reference." : null);
                if (repaired)
                {
                    inode.FileAcl = 0;
                    dirtyInodes.Add(inodeNumber);
                    fileAcl = 0;
                }
            }
            else
            {
                analysis.XattrBlock = fileAcl;
                byte[] block;
                try
                {
                    block = volume.ReadBlock(fileAcl);
                }
                catch (FileSystemCorruptedException)
                {
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrBlockOutOfRange,
                        $"Inode {inodeNumber} extended attribute block {fileAcl} cannot be read.", inode: inodeNumber, block: fileAcl);
                    block = [];
                }

                if (block.Length > 0)
                {
                    var entries = Ext4MaintenanceXattr.ParseExternal(volume, block, verifyChecksum: true, fileAcl, out var problems);
                    foreach (var problem in problems)
                    {
                        var repaired = repair && problem.Kind == Ext4MaintenanceIssueKind.XattrChecksumMismatch;
                        AddIssue(Ext4MaintenanceSeverity.Error, problem.Kind, $"Inode {inodeNumber}: {problem.Message}",
                            inode: inodeNumber, block: fileAcl, repaired: repaired,
                            repairAction: repaired ? "Updated the extended attribute block checksum." : null);
                        if (repaired)
                        {
                            Ext4MaintenanceXattr.UpdateBlockChecksum(volume, block, fileAcl);
                            dirtyBlocks[fileAcl] = block;
                        }
                    }

                    if (entries is not null)
                    {
                        foreach (var entry in entries)
                        {
                            if (entry.ValueInode != 0)
                            {
                                ValidateEaInode(inodeNumber, entry);
                            }
                        }
                    }
                }
            }
        }

        if (!inode.HasInlineData && !inode.IsFastSymlink)
        {
            var derived = mapping.DataBlockCount + mapping.TreeBlocks.Count + (inode.FileAcl != 0 ? 1 : 0);
            var expected = derived * (volume.BlockSize / 512);
            if (inode.Blocks512 != expected)
            {
                var repaired = repair && mapping.Reliable;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeBlocksCountMismatch,
                    $"Inode {inodeNumber} records {inode.Blocks512} sectors but its mapping and attributes account for {expected}.",
                    inode: inodeNumber, repaired: repaired,
                    repairAction: repaired ? "Updated the inode sector count." : null);
                if (repaired)
                {
                    inode.Blocks512 = expected;
                    dirtyInodes.Add(inodeNumber);
                }
            }
        }

        analyses[inodeNumber] = analysis;
        return analysis;
    }

    private void ValidateEaInode(uint ownerInode, Ext4XattrEntry entry)
    {
        if (entry.ValueInode > (uint)scanLimit)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrEntryInvalid,
                $"Inode {ownerInode} extended attribute '{entry.Name}' references inode {entry.ValueInode} outside the inode range.",
                inode: ownerInode);
            return;
        }

        try
        {
            var inode = new Ext4MaintenanceInode(volume.ReadInode(entry.ValueInode));
            if ((inode.Flags & Ext4MaintenanceConstants.InodeFlagEaInode) == 0
                || (inode.Size != entry.ValueLength)
                || (inode.Size > Ext4MaintenanceConstants.MaximumXattrValueSize))
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrEntryInvalid,
                    $"Inode {ownerInode} extended attribute '{entry.Name}' references an invalid extended attribute inode {entry.ValueInode}.",
                    inode: ownerInode);
            }
        }
        catch (FileSystemCorruptedException)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrEntryInvalid,
                $"Inode {ownerInode} extended attribute '{entry.Name}' references unreadable inode {entry.ValueInode}.",
                inode: ownerInode);
        }
    }

    private void ProcessLinks()
    {
        ReportProgress("links", 0, analyses.Count);
        foreach (var analysis in analyses.Values.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!analysis.Live || analysis.Number == 0)
            {
                continue;
            }

            var inodeNumber = analysis.Number;
            var inode = analysis.Inode;
            var references = referenceCounts.GetValueOrDefault(inodeNumber);
            if (references == 0 && inodeNumber != rootInode && inodeNumber >= firstIno)
            {
                if (orphanInodes.Contains(inodeNumber) && !repair)
                {
                    continue;
                }

                if (!reportedUnreferenced.Contains(inodeNumber))
                {
                    reportedUnreferenced.Add(inodeNumber);
                }

                var canReconnect = repair && !inode.IsDirectory && TryReconnectInode(analysis);
                if (canReconnect)
                {
                    references = 1;
                    referenceCounts[inodeNumber] = 1;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeUnreferenced,
                        $"Inode {inodeNumber} is allocated but has no directory references.", inode: inodeNumber, repaired: true,
                        repairAction: "Reconnected the inode under lost+found.");
                }
                else
                {
                    var freed = repair && !inode.IsDirectory && lostAndFoundInode == 0;
                    if (repair && inode.LinksCount == 0 && inode.DeletionTime == 0)
                    {
                        freed = true;
                    }

                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeUnreferenced,
                        $"Inode {inodeNumber} is allocated but has no directory references.", inode: inodeNumber, repaired: freed,
                        repairAction: freed ? "Freed the unreferenced inode." : null);
                    if (freed)
                    {
                        analysis.Live = false;
                        freedInodes.Add(inodeNumber);
                        handledInodeBitmapIssues.Add(inodeNumber);
                        dirtyInodes.Add(inodeNumber);
                    }

                    continue;
                }
            }

            if (inodeNumber != rootInode && inodeNumber < firstIno)
            {
                continue;
            }

            if (references > ushort.MaxValue)
            {
                continue;
            }

            if (inode.LinksCount != references)
            {
                var repaired = repair;
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeLinksMismatch,
                    $"Inode {inodeNumber} link count {inode.LinksCount} differs from its {references} directory references.",
                    inode: inodeNumber, repaired: repaired, repairAction: repaired ? "Updated the inode link count." : null);
                if (repaired)
                {
                    inode.LinksCount = (ushort)references;
                    dirtyInodes.Add(inodeNumber);
                }
            }
        }
    }

    private bool TryReconnectInode(InodeAnalysis analysis)
    {
        if (lostAndFoundInode == 0 || !analyses.TryGetValue(lostAndFoundInode, out var lostAndFound) || !lostAndFound.Live
            || !lostAndFound.Inode.IsDirectory || !lostAndFound.Mapping.Reliable || lostAndFound.Inode.HasInlineData)
        {
            return false;
        }

        var name = $"#{analysis.Number}";
        var nameBytes = System.Text.Encoding.UTF8.GetByteCount(name);
        var blockCount = (int)((lostAndFound.Inode.Size + volume.BlockSize - 1) / volume.BlockSize);
        for (var logical = 0; logical < blockCount; logical++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryMapLogical(lostAndFound.Mapping, (uint)logical, out var physical))
            {
                continue;
            }

            byte[] block;
            try
            {
                block = volume.ReadBlock(physical);
            }
            catch (FileSystemCorruptedException)
            {
                continue;
            }

            var indexedRoot = lostAndFound.Inode.IsIndexedDirectory && logical == 0;
            if (indexedRoot)
            {
                continue;
            }

            var parsed = Ext4MaintenanceDirectory.Parse(block, volume.BlockSize, volume.Superblock.HasMetadataCsum, false);
            if (parsed.IsEmptyFakeEntry || parsed.Problems.Count > 0)
            {
                continue;
            }

            var entries = new List<(string Name, uint Inode, byte FileType)>();
            var duplicate = false;
            var capacity = parsed.ContentEnd;
            var total = 0;
            foreach (var record in parsed.Entries)
            {
                if (record.Name == name)
                {
                    duplicate = true;
                    break;
                }

                entries.Add((record.Name, record.Inode, record.FileType));
                total += (Ext4MaintenanceDirectory.HeaderSize + System.Text.Encoding.UTF8.GetByteCount(record.Name) + 3) & ~3;
            }

            if (duplicate)
            {
                continue;
            }

            total += (Ext4MaintenanceDirectory.HeaderSize + nameBytes + 3) & ~3;
            if (total > capacity)
            {
                continue;
            }

            entries.Add((name, analysis.Number, Ext4MaintenanceConstants.FileTypeFromMode(analysis.Inode.Mode)));
            var rebuilt = Ext4MaintenanceDirectory.Build(entries.ToArray(), volume.BlockSize, volume.Superblock.HasMetadataCsum,
                volume.CsumSeed, lostAndFoundInode, lostAndFound.Inode.Generation);
            if (rebuilt is null)
            {
                continue;
            }

            dirtyBlocks[physical] = rebuilt;
            return true;
        }

        return false;
    }

    private static bool TryMapLogical(Ext4InodeMapping mapping, uint logical, out long physical)
    {
        foreach (var run in mapping.Runs)
        {
            if (logical >= run.Logical && logical - run.Logical < (uint)run.Length)
            {
                physical = run.Physical + (logical - run.Logical);
                return true;
            }
        }

        physical = 0;
        return false;
    }

    private void ValidateXattrReferences()
    {
        cancellationToken.ThrowIfCancellationRequested();
        var references = new Dictionary<long, int>();
        foreach (var analysis in analyses.Values)
        {
            if (!analysis.Live || analysis.XattrBlock == 0)
            {
                continue;
            }

            references.TryGetValue(analysis.XattrBlock, out var count);
            references[analysis.XattrBlock] = count + 1;
        }

        foreach (var (blockNumber, count) in references)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] block;
            try
            {
                block = volume.ReadBlock(blockNumber);
            }
            catch (FileSystemCorruptedException)
            {
                continue;
            }

            if (block.Length < Ext4MaintenanceConstants.XattrBlockHeaderSize
                || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(0)) != Ext4MaintenanceConstants.XattrMagic)
            {
                continue;
            }

            var stored = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(
                block.AsSpan(Ext4MaintenanceConstants.XattrBlockRefCountOffset));
            if (stored == (uint)count)
            {
                continue;
            }

            var repaired = repair;
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.XattrRefCountMismatch,
                $"Extended attribute block {blockNumber} records reference count {stored} but {count} inodes reference it.",
                block: blockNumber, repaired: repaired,
                repairAction: repaired ? "Updated the extended attribute block reference count." : null);
            if (repaired)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
                    block.AsSpan(Ext4MaintenanceConstants.XattrBlockRefCountOffset), (uint)count);
                Ext4MaintenanceXattr.UpdateBlockChecksum(volume, block, blockNumber);
                dirtyBlocks[blockNumber] = block;
            }
        }
    }

    private void WriteRepairs()
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReportProgress("write", 0, 1);
        foreach (var (block, data) in dirtyBlocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block < 0 || (ulong)block >= volume.Superblock.BlocksCount || data.Length != volume.BlockSize)
            {
                continue;
            }

            volume.WriteBlock(block, data);
        }

        foreach (var inodeNumber in dirtyInodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (freedInodes.Contains(inodeNumber))
            {
                volume.WriteInode(inodeNumber, new byte[volume.InodeSize]);
                continue;
            }

            if (!analyses.TryGetValue(inodeNumber, out var analysis) || !analysis.Live)
            {
                continue;
            }

            if (volume.Superblock.HasMetadataCsum)
            {
                analysis.Inode.UpdateChecksum(volume.CsumSeed, inodeNumber);
            }

            volume.WriteInode(inodeNumber, analysis.Inode.RawSpan);
        }

        WriteBitmaps();
        volume.WriteMetadataAndBackups();
        volume.Flush();
    }

    private static string CombinePath(string parent, string name)
        => parent == "/" ? "/" + name : parent + "/" + name;

    private void AddIssue(Ext4MaintenanceSeverity severity, Ext4MaintenanceIssueKind kind, string message, string? path = null,
        uint? inode = null, long? block = null, int? group = null, bool repaired = false, string? repairAction = null)
    {
        if (budgetExhausted)
        {
            return;
        }

        if (outcome.Issues.Count >= options.MaximumIssues - 1)
        {
            budgetExhausted = true;
            outcome.Issues.Add(new Ext4MaintenanceIssue
            {
                Severity = Ext4MaintenanceSeverity.Warning,
                Kind = Ext4MaintenanceIssueKind.IssueLimitReached,
                Message = $"Issue limit {options.MaximumIssues} reached; further findings are omitted.",
            });
            return;
        }

        outcome.Issues.Add(new Ext4MaintenanceIssue
        {
            Severity = severity,
            Kind = kind,
            Message = message,
            Path = path,
            Inode = inode,
            Block = block,
            Group = group,
            Repaired = repaired,
            RepairAction = repairAction,
        });
    }

    private void ReportProgress(string stage, int processed, int total)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options.Progress?.Report(new Ext4MaintenanceProgress
        {
            Stage = stage,
            Processed = processed,
            Total = total,
        });
        cancellationToken.ThrowIfCancellationRequested();
    }

    private sealed class InodeAnalysis
    {
        internal required uint Number { get; init; }

        internal required Ext4MaintenanceInode Inode { get; init; }

        internal required Ext4InodeMapping Mapping { get; init; }

        internal bool Live { get; set; } = true;

        internal long XattrBlock { get; set; }
    }

    internal sealed class IssueDraft
    {
        internal required Ext4MaintenanceSeverity Severity { get; init; }

        internal required Ext4MaintenanceIssueKind Kind { get; init; }

        internal required string Message { get; init; }

        internal string? Path { get; init; }

        internal uint? Inode { get; init; }

        internal long? Block { get; init; }

        internal int? Group { get; init; }

        internal bool FixableByRebuild { get; init; }

        internal bool Repaired { get; set; }

        internal string? RepairAction { get; set; }
    }
}