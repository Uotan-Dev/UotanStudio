namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed partial class Ext4MaintenanceChecker
{
    private readonly Queue<DirectoryWorkItem> directoryQueue = new();
    private readonly Dictionary<uint, uint> directoryParents = new();
    private readonly Dictionary<uint, string> directoryPaths = new();
    private long totalDirectoryEntries;
    private bool directoryTraversalAborted;

    private readonly record struct DirectoryWorkItem(uint Inode, uint Parent, string Path, int Depth);

    private void TraverseDirectories()
    {
        ReportProgress("directories", 0, 1);
        if (!analyses.TryGetValue(rootInode, out var rootAnalysis) || !rootAnalysis.Live || !rootAnalysis.Inode.IsDirectory)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.DirectoryMissingEntry,
                "Root inode 2 is missing or is not a directory.", path: "/", inode: rootInode);
            return;
        }

        directoryParents[rootInode] = rootInode;
        directoryPaths[rootInode] = "/";
        directoryQueue.Enqueue(new DirectoryWorkItem(rootInode, rootInode, "/", 0));
        while (directoryQueue.Count > 0 && !directoryTraversalAborted && !budgetExhausted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = directoryQueue.Dequeue();
            if (!analyses.TryGetValue(item.Inode, out var analysis) || !analysis.Live || !analysis.Inode.IsDirectory)
            {
                continue;
            }

            ProcessDirectory(analysis, item.Parent, item.Path, item.Depth);
        }
    }

    private void ProcessDirectory(InodeAnalysis analysis, uint parentInode, string path, int depth)
    {
        var inode = analysis.Inode;
        if (inode.HasInlineData)
        {
            AddIssue(Ext4MaintenanceSeverity.Warning, Ext4MaintenanceIssueKind.DirectoryBlockOutOfRange,
                $"Directory inode {analysis.Number} uses inline data that this maintenance pass does not traverse.",
                path: path, inode: analysis.Number);
            return;
        }

        var declaredBlocks = inode.Size <= 0 ? 0 : (inode.Size + volume.BlockSize - 1) / volume.BlockSize;
        if (declaredBlocks > options.MaximumDirectoryEntries)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.DirectoryBudgetExceeded,
                $"Directory inode {analysis.Number} declares {declaredBlocks} blocks beyond the entry budget.",
                path: path, inode: analysis.Number);
            return;
        }

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        for (long logical = 0; logical < declaredBlocks; logical++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (directoryTraversalAborted || budgetExhausted)
            {
                return;
            }

            if (!TryMapLogical(analysis.Mapping, (uint)logical, out var physical))
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.DirectoryBlockOutOfRange,
                    $"Directory inode {analysis.Number} has no mapped block for logical block {logical}.",
                    path: path, inode: analysis.Number);
                continue;
            }

            byte[] block;
            try
            {
                block = volume.ReadBlock(physical);
            }
            catch (FileSystemCorruptedException)
            {
                AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.DirectoryBlockOutOfRange,
                    $"Directory inode {analysis.Number} block {physical} lies outside the image bounds.",
                    path: path, inode: analysis.Number, block: physical);
                continue;
            }

            var indexedRoot = inode.IsIndexedDirectory && logical == 0;
            ProcessDirectoryBlock(analysis, parentInode, path, depth, logical, physical, block, indexedRoot, seenNames);
        }
    }

    private void ProcessDirectoryBlock(InodeAnalysis analysis, uint parentInode, string path, int depth, long logical,
        long physical, byte[] block, bool indexedRoot, HashSet<string> seenNames)
    {
        var directoryInode = analysis.Number;
        var inode = analysis.Inode;
        var metadataChecksum = volume.Superblock.HasMetadataCsum;
        var hasFileType = (volume.Superblock.FeatureIncompat & Ext4MaintenanceConstants.IncompatFiletype) != 0;
        var parsed = Ext4MaintenanceDirectory.Parse(block, volume.BlockSize, metadataChecksum, indexedRoot);
        if (parsed.IsEmptyFakeEntry)
        {
            return;
        }

        var canRebuild = !indexedRoot;
        var blockIssues = new List<IssueDraft>();
        var needsRebuild = false;
        foreach (var problem in parsed.Problems)
        {
            blockIssues.Add(new IssueDraft
            {
                Severity = Ext4MaintenanceSeverity.Error,
                Kind = problem.Kind,
                Message = $"Directory inode {directoryInode} block {physical} offset {problem.Offset}: {problem.Message}",
                Path = path,
                Inode = directoryInode,
                Block = physical,
                FixableByRebuild = canRebuild,
            });
            if (canRebuild)
            {
                needsRebuild = true;
            }
        }

        var entriesToWrite = new List<(string Name, uint Inode, byte FileType)>();
        var dotSeen = false;
        var dotDotSeen = false;
        foreach (var record in parsed.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (directoryTraversalAborted || budgetExhausted)
            {
                break;
            }

            totalDirectoryEntries++;
            if (totalDirectoryEntries > options.MaximumDirectoryEntries)
            {
                directoryTraversalAborted = true;
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryBudgetExceeded,
                    Message = $"Directory traversal exceeded the entry budget of {options.MaximumDirectoryEntries}.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                });
                break;
            }

            var name = record.Name;
            var fileType = record.FileType;
            var effectiveInode = record.Inode;
            var effectiveFileType = fileType;
            var remove = false;

            if (name == ".")
            {
                dotSeen = true;
                if (effectiveInode != directoryInode)
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryDotMismatch,
                        Message = $"Directory inode {directoryInode} self entry points to inode {effectiveInode}.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                        FixableByRebuild = canRebuild,
                    });
                    if (canRebuild)
                    {
                        needsRebuild = true;
                        if (repair)
                        {
                            effectiveInode = directoryInode;
                        }
                    }
                }

                if (hasFileType && effectiveFileType != Ext4MaintenanceConstants.DirTypeDirectory)
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryEntryTypeMismatch,
                        Message = $"Directory inode {directoryInode} self entry has file type {effectiveFileType}.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                        FixableByRebuild = canRebuild,
                    });
                    if (canRebuild)
                    {
                        needsRebuild = true;
                        if (repair)
                        {
                            effectiveFileType = Ext4MaintenanceConstants.DirTypeDirectory;
                        }
                    }
                }

                if (effectiveInode <= (uint)scanLimit)
                {
                    referenceCounts.TryGetValue(effectiveInode, out var count);
                    referenceCounts[effectiveInode] = count + 1;
                }

                entriesToWrite.Add((name, effectiveInode, effectiveFileType));
                continue;
            }

            if (name == "..")
            {
                dotDotSeen = true;
                if (effectiveInode != parentInode)
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryDotDotMismatch,
                        Message = $"Directory inode {directoryInode} parent entry points to inode {effectiveInode} instead of {parentInode}.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                        FixableByRebuild = canRebuild,
                    });
                    if (canRebuild)
                    {
                        needsRebuild = true;
                        if (repair)
                        {
                            effectiveInode = parentInode;
                        }
                    }
                }

                if (hasFileType && effectiveFileType != Ext4MaintenanceConstants.DirTypeDirectory)
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryEntryTypeMismatch,
                        Message = $"Directory inode {directoryInode} parent entry has file type {effectiveFileType}.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                        FixableByRebuild = canRebuild,
                    });
                    if (canRebuild)
                    {
                        needsRebuild = true;
                        if (repair)
                        {
                            effectiveFileType = Ext4MaintenanceConstants.DirTypeDirectory;
                        }
                    }
                }

                if (effectiveInode <= (uint)scanLimit)
                {
                    referenceCounts.TryGetValue(effectiveInode, out var count);
                    referenceCounts[effectiveInode] = count + 1;
                }

                entriesToWrite.Add((name, effectiveInode, effectiveFileType));
                continue;
            }

            if (record.Inode == 0 || record.Inode > (uint)scanLimit)
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryEntryOutOfRange,
                    Message = $"Directory inode {directoryInode} entry '{name}' references inode {record.Inode} outside the valid inode range.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                    FixableByRebuild = canRebuild,
                });
                if (canRebuild)
                {
                    needsRebuild = true;
                    remove = true;
                }
            }
            else if (!analyses.TryGetValue(record.Inode, out var target) || !target.Live || freedInodes.Contains(record.Inode))
            {
                var allocatedNow = false;
                var reportedReference = false;
                if (unallocatedCandidates.TryGetValue(record.Inode, out var candidate) && candidate.IsValidType && !candidate.IsEmpty)
                {
                    var repairedNow = repair;
                    AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.InodeReferencedButFree,
                        $"Directory entry '{name}' in inode {directoryInode} references inode {record.Inode}, which is not marked allocated.",
                        path: CombinePath(path, name), inode: record.Inode, repaired: repairedNow,
                        repairAction: repairedNow ? "Allocated the referenced inode." : null);
                    reportedReference = true;
                    if (repairedNow)
                    {
                        allocatedInodes.Add(record.Inode);
                        unallocatedCandidates.Remove(record.Inode);
                        handledInodeBitmapIssues.Add(record.Inode);
                        var added = AnalyzeInode(record.Inode, candidate);
                        dirtyInodes.Add(record.Inode);
                        target = added;
                        allocatedNow = true;
                    }
                }

                if (!allocatedNow)
                {
                    if (!reportedReference && !allocatedInodes.Contains(record.Inode))
                    {
                        blockIssues.Add(new IssueDraft
                        {
                            Severity = Ext4MaintenanceSeverity.Error,
                            Kind = Ext4MaintenanceIssueKind.InodeReferencedButFree,
                            Message = $"Directory entry '{name}' in inode {directoryInode} references inode {record.Inode}, which is not allocated or invalid.",
                            Path = path,
                            Inode = record.Inode,
                            Block = physical,
                            FixableByRebuild = canRebuild,
                        });
                    }

                    if (canRebuild)
                    {
                        needsRebuild = true;
                        remove = true;
                    }
                }
            }

            if (remove && !repair)
            {
                entriesToWrite.Add((name, record.Inode, record.FileType));
                continue;
            }

            if (remove)
            {
                continue;
            }

            if (analyses.TryGetValue(record.Inode, out var resolved) && resolved.Live)
            {
                if (hasFileType)
                {
                    var expectedType = Ext4MaintenanceConstants.FileTypeFromMode(resolved.Inode.Mode);
                    if (fileType != expectedType)
                    {
                        blockIssues.Add(new IssueDraft
                        {
                            Severity = Ext4MaintenanceSeverity.Error,
                            Kind = Ext4MaintenanceIssueKind.DirectoryEntryTypeMismatch,
                            Message = $"Directory entry '{name}' in inode {directoryInode} has file type {fileType} but inode {record.Inode} has type {expectedType}.",
                            Path = path,
                            Inode = record.Inode,
                            Block = physical,
                            FixableByRebuild = canRebuild,
                        });
                        if (canRebuild)
                        {
                            needsRebuild = true;
                            if (repair)
                            {
                                effectiveFileType = expectedType;
                            }
                        }
                    }
                }

                if (!seenNames.Add(name))
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryDuplicateName,
                        Message = $"Directory inode {directoryInode} contains more than one entry named '{name}'.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                    });
                }

                referenceCounts.TryGetValue(resolved.Number, out var count);
                referenceCounts[resolved.Number] = count + 1;
                if (resolved.Inode.IsDirectory)
                {
                    if (directoryInode == rootInode && name == "lost+found")
                    {
                        lostAndFoundInode = resolved.Number;
                    }

                    ScheduleDirectory(resolved.Number, directoryInode, path, name, depth);
                }

                entriesToWrite.Add((name, resolved.Number, effectiveFileType));
            }
            else if (!remove)
            {
                entriesToWrite.Add((name, record.Inode, fileType));
            }
        }

        if (!indexedRoot && logical == 0)
        {
            if (!dotSeen)
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryDotMismatch,
                    Message = $"Directory inode {directoryInode} is missing its self entry.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                    FixableByRebuild = canRebuild,
                });
                if (canRebuild)
                {
                    needsRebuild = true;
                }
            }

            if (!dotDotSeen)
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryDotDotMismatch,
                    Message = $"Directory inode {directoryInode} is missing its parent entry.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                    FixableByRebuild = canRebuild,
                });
                if (canRebuild)
                {
                    needsRebuild = true;
                }
            }
        }
        else if (indexedRoot)
        {
            if (!dotSeen)
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryDotMismatch,
                    Message = $"Indexed directory inode {directoryInode} is missing its self entry.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                });
            }

            if (!dotDotSeen)
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryDotDotMismatch,
                    Message = $"Indexed directory inode {directoryInode} is missing its parent entry.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                });
            }
        }

        if (metadataChecksum && !indexedRoot)
        {
            if (parsed.HasChecksumTail)
            {
                var computed = Ext4MaintenanceChecksums.DirectoryBlock(volume.CsumSeed, directoryInode, inode.Generation, block,
                    parsed.ContentEnd);
                if (parsed.StoredChecksum != computed)
                {
                    blockIssues.Add(new IssueDraft
                    {
                        Severity = Ext4MaintenanceSeverity.Error,
                        Kind = Ext4MaintenanceIssueKind.DirectoryChecksumMismatch,
                        Message = $"Directory inode {directoryInode} block {physical} checksum does not match its contents.",
                        Path = path,
                        Inode = directoryInode,
                        Block = physical,
                        FixableByRebuild = canRebuild,
                    });
                    if (canRebuild)
                    {
                        needsRebuild = true;
                    }
                }
            }
            else if (!parsed.Problems.Any(static problem => problem.Kind == Ext4MaintenanceIssueKind.DirectoryChecksumMismatch))
            {
                blockIssues.Add(new IssueDraft
                {
                    Severity = Ext4MaintenanceSeverity.Error,
                    Kind = Ext4MaintenanceIssueKind.DirectoryChecksumMismatch,
                    Message = $"Directory inode {directoryInode} block {physical} is missing its checksum tail.",
                    Path = path,
                    Inode = directoryInode,
                    Block = physical,
                    FixableByRebuild = canRebuild,
                });
                if (canRebuild)
                {
                    needsRebuild = true;
                }
            }
        }

        var rebuilt = false;
        if (repair && needsRebuild && canRebuild)
        {
            var finalEntries = entriesToWrite;
            if (logical == 0)
            {
                var ordered = new List<(string Name, uint Inode, byte FileType)>
                {
                    (".", directoryInode, Ext4MaintenanceConstants.DirTypeDirectory),
                    ("..", parentInode, Ext4MaintenanceConstants.DirTypeDirectory),
                };
                foreach (var entry in entriesToWrite)
                {
                    if (entry.Name is not ("." or ".."))
                    {
                        ordered.Add(entry);
                    }
                }

                finalEntries = ordered;
            }

            var rebuiltBlock = Ext4MaintenanceDirectory.Build(finalEntries.ToArray(), volume.BlockSize, metadataChecksum,
                volume.CsumSeed, directoryInode, inode.Generation);
            if (rebuiltBlock is not null)
            {
                dirtyBlocks[physical] = rebuiltBlock;
                rebuilt = true;
            }
        }

        foreach (var draft in blockIssues)
        {
            if (rebuilt && draft.FixableByRebuild)
            {
                draft.Repaired = true;
                draft.RepairAction = "Rebuilt the directory block.";
            }

            AddIssue(draft.Severity, draft.Kind, draft.Message, draft.Path, draft.Inode, draft.Block, draft.Group, draft.Repaired,
                draft.RepairAction);
        }
    }

    private void ScheduleDirectory(uint childInode, uint parentInode, string parentPath, string name, int depth)
    {
        if (directoryParents.TryGetValue(childInode, out _) || directoryPaths.ContainsKey(childInode))
        {
            var cycle = IsAncestor(childInode, parentInode);
            AddIssue(Ext4MaintenanceSeverity.Error,
                cycle ? Ext4MaintenanceIssueKind.DirectoryCycle : Ext4MaintenanceIssueKind.DirectoryMultipleParents,
                cycle
                    ? $"Directory inode {childInode} forms a cycle through parent inode {parentInode}."
                    : $"Directory inode {childInode} is referenced from more than one parent directory.",
                path: CombinePath(parentPath, name), inode: childInode);
            return;
        }

        if (depth + 1 > options.MaximumDirectoryDepth)
        {
            AddIssue(Ext4MaintenanceSeverity.Error, Ext4MaintenanceIssueKind.DirectoryBudgetExceeded,
                $"Directory nesting exceeds the configured maximum depth of {options.MaximumDirectoryDepth}.",
                path: CombinePath(parentPath, name), inode: childInode);
            return;
        }

        var childPath = CombinePath(parentPath, name);
        directoryParents[childInode] = parentInode;
        directoryPaths[childInode] = childPath;
        directoryQueue.Enqueue(new DirectoryWorkItem(childInode, parentInode, childPath, depth + 1));
    }

    private bool IsAncestor(uint ancestor, uint node)
    {
        var current = node;
        var guard = 0;
        while (guard++ <= options.MaximumDirectoryDepth + 2)
        {
            if (current == ancestor)
            {
                return true;
            }

            if (!directoryParents.TryGetValue(current, out var parent) || parent == current)
            {
                return false;
            }

            current = parent;
        }

        return false;
    }
}