using System.Text;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal static class Ext4MaintenanceDumper
{
    internal static Ext4MaintenanceDumpResult Run(Ext4MaintenanceVolume volume, Ext4MaintenanceOptions options,
        CancellationToken cancellationToken)
    {
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        var superblock = volume.Superblock;
        if (superblock.HasMetaBg || superblock.HasBigalloc)
        {
            throw new FileSystemUnsupportedFeatureException(
                "EXT4 maintenance does not support meta_bg or bigalloc filesystems.");
        }

        var geometry = BuildGeometry(volume, superblock);
        var allocated = new HashSet<uint>();
        var groups = new List<Ext4MaintenanceGroupInfo>();
        long totalFreeBlocks = 0;
        long totalUsedBlocks = 0;
        long totalAllocatedInodes = 0;
        for (var group = 0; group < volume.GroupCount; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptor = volume.Group(group);
            var firstBlock = volume.GroupFirstBlock(group);
            var blockCount = volume.GroupBlockCount(group);
            var blockUninitialized = (descriptor.Flags & Ext4MaintenanceConstants.GroupFlagBlockUninit) != 0;
            var inodeUninitialized = (descriptor.Flags & Ext4MaintenanceConstants.GroupFlagInodeUninit) != 0;
            long usedBlocks;
            if (blockUninitialized)
            {
                usedBlocks = Math.Max(0, blockCount - descriptor.FreeBlocksCount);
            }
            else
            {
                try
                {
                    var bitmap = volume.ReadBlockBitmap(group);
                    usedBlocks = 0;
                    for (var local = 0L; local < blockCount; local++)
                    {
                        if (local < (long)volume.BlockSize * 8 && (bitmap[local >> 3] & (1 << (int)(local & 7))) != 0)
                        {
                            usedBlocks++;
                        }
                    }
                }
                catch (FileSystemCorruptedException)
                {
                    usedBlocks = Math.Max(0, blockCount - descriptor.FreeBlocksCount);
                }
            }

            long usedInodes = 0;
            if (!inodeUninitialized)
            {
                try
                {
                    var bitmap = volume.ReadInodeBitmap(group);
                    var firstInode = (uint)((long)group * volume.InodesPerGroup + 1);
                    for (var local = 0L; local < volume.InodesPerGroup; local++)
                    {
                        if (local < (long)volume.BlockSize * 8 && (bitmap[local >> 3] & (1 << (int)(local & 7))) != 0)
                        {
                            var inodeNumber = (uint)(firstInode + local);
                            if (inodeNumber <= superblock.InodesCount)
                            {
                                allocated.Add(inodeNumber);
                                usedInodes++;
                            }
                        }
                    }
                }
                catch (FileSystemCorruptedException)
                {
                }
            }

            totalFreeBlocks += descriptor.FreeBlocksCount;
            totalUsedBlocks += usedBlocks;
            totalAllocatedInodes += usedInodes;
            groups.Add(new Ext4MaintenanceGroupInfo
            {
                Index = group,
                FirstBlock = firstBlock,
                BlockCount = blockCount,
                FreeBlocks = descriptor.FreeBlocksCount,
                FreeInodes = descriptor.FreeInodesCount,
                UsedDirectories = descriptor.UsedDirsCount,
                BlockBitmapBlock = descriptor.BlockBitmap,
                InodeBitmapBlock = descriptor.InodeBitmap,
                InodeTableBlock = descriptor.InodeTable,
                Flags = descriptor.Flags,
                UsedBlocks = usedBlocks,
                UsedInodes = usedInodes,
                IsBlockUninitialized = blockUninitialized,
                IsInodeUninitialized = inodeUninitialized,
            });
        }

        var firstIno = superblock.RevLevel == 0 ? 11u : superblock.FirstIno;
        if (firstIno == 0 || firstIno > superblock.InodesCount)
        {
            firstIno = Math.Min(11u, superblock.InodesCount);
        }

        var product = (ulong)volume.InodesPerGroup * (ulong)volume.GroupCount;
        var limit = (int)Math.Min(superblock.InodesCount, product);
        var reader = new Ext4MaintenanceInodeTableReader(volume);
        var rawByInode = new Dictionary<uint, Ext4MaintenanceInode>();
        var mappingByInode = new Dictionary<uint, Ext4InodeMapping>();
        for (var inodeNumber = 1u; inodeNumber <= (uint)limit; inodeNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((inodeNumber & 0xFF) == 0)
            {
                options.Progress?.Report(new Ext4MaintenanceProgress
                {
                    Stage = "dump-inodes",
                    Processed = (int)inodeNumber,
                    Total = limit,
                });
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!allocated.Contains(inodeNumber) && inodeNumber >= firstIno)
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
                continue;
            }

            if (inode.IsEmpty || !inode.IsValidType)
            {
                continue;
            }

            rawByInode[inodeNumber] = inode;
            mappingByInode[inodeNumber] = Ext4MaintenanceMappingParser.Parse(volume, inodeNumber, inode, repair: false, null);
        }

        var paths = BuildPaths(volume, superblock, rawByInode, mappingByInode, options, cancellationToken);
        var directoryEntries = new Dictionary<uint, IReadOnlyList<Ext4MaintenanceDirectoryEntryInfo>>();
        foreach (var (inodeNumber, inode) in rawByInode)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (inode.IsDirectory && !inode.HasInlineData)
            {
                directoryEntries[inodeNumber] = ReadDirectoryEntries(volume, inode, mappingByInode[inodeNumber],
                    metadataChecksum: superblock.HasMetadataCsum, cancellationToken);
            }
        }

        var infos = new List<Ext4MaintenanceInodeInfo>();
        long totalDataBlocks = 0;
        long totalLogicalBytes = 0;
        long extentCount = 0;
        long xattrCount = 0;
        long directoryCount = 0;
        long regularFileCount = 0;
        long symlinkCount = 0;
        long specialFileCount = 0;
        long reachableCount = 0;
        long unreachableCount = 0;
        foreach (var inodeNumber in rawByInode.Keys.Order().ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inode = rawByInode[inodeNumber];
            var mapping = mappingByInode[inodeNumber];
            var kind = KindFromMode(inode.Mode);
            var extents = new List<Ext4MaintenanceExtentInfo>();
            foreach (var run in mapping.Runs)
            {
                extents.Add(new Ext4MaintenanceExtentInfo
                {
                    LogicalBlock = run.Logical,
                    PhysicalBlock = run.Physical,
                    Length = run.Length,
                    Unwritten = run.Unwritten,
                });
            }

            var xattrs = ReadXattrs(volume, inode, options);
            var inodePaths = paths.TryGetValue(inodeNumber, out var pathList) ? pathList : [];
            var symlinkTarget = inode.IsSymlink ? ReadSymlinkTarget(volume, inode, mapping) : null;
            var inlineLength = 0;
            if (inode.HasInlineData)
            {
                inlineLength = Ext4MaintenanceXattr.ReadInlineData(inode, volume.InodeSize)?.Length ?? 0;
            }

            infos.Add(new Ext4MaintenanceInodeInfo
            {
                InodeNumber = inodeNumber,
                Kind = kind,
                Mode = inode.Mode,
                Uid = inode.Uid,
                Gid = inode.Gid,
                Size = inode.Size,
                LinksCount = inode.LinksCount,
                Blocks512 = inode.Blocks512,
                Flags = inode.Flags,
                Generation = inode.Generation,
                ProjectId = inode.ProjectId,
                Allocated = allocated.Contains(inodeNumber),
                AccessTime = inode.AccessTime,
                ChangeTime = inode.ChangeTime,
                ModificationTime = inode.ModificationTime,
                DeletionTime = inode.DeletionTime,
                Paths = inodePaths,
                SymlinkTarget = symlinkTarget,
                Extents = extents,
                ExtentTreeBlocks = mapping.TreeBlocks.ToList(),
                InlineDataLength = inlineLength,
                Xattrs = xattrs,
                DirectoryEntries = directoryEntries.TryGetValue(inodeNumber, out var entries) ? entries : [],
            });

            totalDataBlocks += mapping.DataBlockCount;
            totalLogicalBytes += inode.Size;
            extentCount += mapping.Runs.Count;
            xattrCount += xattrs.Count;
            switch (kind)
            {
                case Ext4MaintenanceEntryKind.Directory:
                    directoryCount++;
                    break;
                case Ext4MaintenanceEntryKind.RegularFile:
                    regularFileCount++;
                    break;
                case Ext4MaintenanceEntryKind.SymbolicLink:
                    symlinkCount++;
                    break;
                case Ext4MaintenanceEntryKind.CharacterDevice:
                case Ext4MaintenanceEntryKind.BlockDevice:
                case Ext4MaintenanceEntryKind.Fifo:
                case Ext4MaintenanceEntryKind.Socket:
                    specialFileCount++;
                    break;
            }

            if (inodePaths.Count > 0)
            {
                reachableCount++;
            }
            else
            {
                unreachableCount++;
            }
        }

        var statistics = new Ext4MaintenanceStatistics
        {
            TotalInodes = superblock.InodesCount,
            AllocatedInodes = totalAllocatedInodes,
            FreeInodes = Math.Max(0, (long)superblock.InodesCount - totalAllocatedInodes),
            DirectoryCount = directoryCount,
            RegularFileCount = regularFileCount,
            SymbolicLinkCount = symlinkCount,
            SpecialFileCount = specialFileCount,
            UsedBlocks = totalUsedBlocks,
            FreeBlocks = totalFreeBlocks,
            TotalDataBlocks = totalDataBlocks,
            TotalLogicalBytes = totalLogicalBytes,
            ExtentCount = extentCount,
            ExtendedAttributeCount = xattrCount,
            ReachableInodes = reachableCount,
            UnreachableInodes = unreachableCount,
        };

        return new Ext4MaintenanceDumpResult
        {
            Geometry = geometry,
            Groups = groups,
            Statistics = statistics,
            Inodes = infos,
        };
    }

    private static Ext4MaintenanceGeometry BuildGeometry(Ext4MaintenanceVolume volume, Ext4MaintenanceSuperblock superblock)
        => new()
        {
            BlockSize = volume.BlockSize,
            BlockCount = (long)superblock.BlocksCount,
            InodeCount = superblock.InodesCount,
            FreeBlockCount = (long)superblock.FreeBlocksCount,
            FreeInodeCount = superblock.FreeInodesCount,
            ReservedBlockCount = (long)superblock.ReservedBlocksCount,
            FirstDataBlock = volume.FirstDataBlock,
            BlocksPerGroup = volume.BlocksPerGroup,
            InodesPerGroup = volume.InodesPerGroup,
            InodeSize = volume.InodeSize,
            DescriptorSize = volume.DescriptorSize,
            GroupCount = volume.GroupCount,
            FeatureCompat = superblock.FeatureCompat,
            FeatureIncompat = superblock.FeatureIncompat,
            FeatureRoCompat = superblock.FeatureRoCompat,
            HasJournal = superblock.HasJournal,
            HasMetadataChecksum = superblock.HasMetadataCsum,
            Is64Bit = superblock.Has64Bit,
            VolumeName = superblock.VolumeName,
            LastMountedPath = superblock.LastMountedPath,
            Uuid = superblock.Uuid,
            JournalInode = superblock.JournalInum,
        };

    private static Dictionary<uint, IReadOnlyList<string>> BuildPaths(Ext4MaintenanceVolume volume, Ext4MaintenanceSuperblock superblock,
        Dictionary<uint, Ext4MaintenanceInode> rawByInode, Dictionary<uint, Ext4InodeMapping> mappingByInode,
        Ext4MaintenanceOptions options, CancellationToken cancellationToken)
    {
        var result = new Dictionary<uint, IReadOnlyList<string>>();
        if (!rawByInode.TryGetValue(2, out var root) || !root.IsDirectory)
        {
            return result;
        }

        var paths = new Dictionary<uint, List<string>> { [2] = ["/"] };
        var visited = new HashSet<uint> { 2 };
        var queue = new Queue<(uint Inode, string Path, int Depth)>();
        queue.Enqueue((2, "/", 0));
        long entriesVisited = 0;
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directoryInode, path, depth) = queue.Dequeue();
            if (!mappingByInode.TryGetValue(directoryInode, out var mapping))
            {
                continue;
            }

            var directory = rawByInode[directoryInode];
            if (directory.HasInlineData)
            {
                continue;
            }

            var blockCount = directory.Size <= 0 ? 0 : (directory.Size + volume.BlockSize - 1) / volume.BlockSize;
            for (long logical = 0; logical < blockCount; logical++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryMapLogical(mapping, (uint)logical, out var physical))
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

                var indexedRoot = directory.IsIndexedDirectory && logical == 0;
                var parsed = Ext4MaintenanceDirectory.Parse(block, volume.BlockSize, superblock.HasMetadataCsum, indexedRoot);
                if (parsed.IsEmptyFakeEntry)
                {
                    continue;
                }

                foreach (var record in parsed.Entries)
                {
                    entriesVisited++;
                    if (entriesVisited > options.MaximumDirectoryEntries)
                    {
                        return result;
                    }

                    if (record.Name is "." or ".." || record.Inode == 0)
                    {
                        continue;
                    }

                    var childPath = path == "/" ? "/" + record.Name : path + "/" + record.Name;
                    if (!paths.TryGetValue(record.Inode, out var list))
                    {
                        list = [];
                        paths[record.Inode] = list;
                    }

                    list.Add(childPath);
                    if (depth + 1 <= options.MaximumDirectoryDepth
                        && visited.Add(record.Inode)
                        && rawByInode.TryGetValue(record.Inode, out var child)
                        && child.IsDirectory)
                    {
                        queue.Enqueue((record.Inode, childPath, depth + 1));
                    }
                }
            }
        }

        foreach (var (inodeNumber, list) in paths)
        {
            result[inodeNumber] = list;
        }

        return result;
    }

    private static IReadOnlyList<Ext4MaintenanceDirectoryEntryInfo> ReadDirectoryEntries(Ext4MaintenanceVolume volume,
        Ext4MaintenanceInode inode, Ext4InodeMapping mapping, bool metadataChecksum, CancellationToken cancellationToken)
    {
        var result = new List<Ext4MaintenanceDirectoryEntryInfo>();
        var blockCount = inode.Size <= 0 ? 0 : (inode.Size + volume.BlockSize - 1) / volume.BlockSize;
        for (long logical = 0; logical < blockCount; logical++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryMapLogical(mapping, (uint)logical, out var physical))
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

            var indexedRoot = inode.IsIndexedDirectory && logical == 0;
            var parsed = Ext4MaintenanceDirectory.Parse(block, volume.BlockSize, metadataChecksum, indexedRoot);
            if (parsed.IsEmptyFakeEntry)
            {
                continue;
            }

            foreach (var record in parsed.Entries)
            {
                result.Add(new Ext4MaintenanceDirectoryEntryInfo
                {
                    Name = record.Name,
                    Inode = record.Inode,
                    FileType = record.FileType,
                });
            }
        }

        return result;
    }

    private static IReadOnlyList<Ext4MaintenanceXattrInfo> ReadXattrs(Ext4MaintenanceVolume volume, Ext4MaintenanceInode inode,
        Ext4MaintenanceOptions options)
    {
        var merged = new List<Ext4MaintenanceXattrInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var inline = Ext4MaintenanceXattr.ParseInline(inode, volume.InodeSize, out _);
        if (inline is not null)
        {
            foreach (var entry in inline)
            {
                if (names.Add(entry.Name))
                {
                    merged.Add(new Ext4MaintenanceXattrInfo
                    {
                        Name = entry.Name,
                        ValueLength = (int)entry.ValueLength,
                        Value = options.IncludeXattrValues ? entry.Value : null,
                    });
                }
            }
        }

        if (inode.FileAcl != 0 && inode.FileAcl >= volume.FirstDataBlock && (ulong)inode.FileAcl < volume.Superblock.BlocksCount)
        {
            try
            {
                var block = volume.ReadBlock(inode.FileAcl);
                var external = Ext4MaintenanceXattr.ParseExternal(volume, block, verifyChecksum: false, inode.FileAcl, out _);
                if (external is not null)
                {
                    foreach (var entry in external)
                    {
                        if (names.Add(entry.Name))
                        {
                            merged.Add(new Ext4MaintenanceXattrInfo
                            {
                                Name = entry.Name,
                                ValueLength = (int)entry.ValueLength,
                                Value = options.IncludeXattrValues ? entry.Value : null,
                            });
                        }
                    }
                }
            }
            catch (FileSystemCorruptedException)
            {
            }
        }

        return merged;
    }

    private static string? ReadSymlinkTarget(Ext4MaintenanceVolume volume, Ext4MaintenanceInode inode, Ext4InodeMapping mapping)
    {
        if (inode.Size < 0 || inode.Size > 65536)
        {
            return null;
        }

        if (inode.IsFastSymlink)
        {
            return Encoding.UTF8.GetString(inode.BlockArea[..(int)inode.Size]);
        }

        if (inode.HasInlineData)
        {
            var data = Ext4MaintenanceXattr.ReadInlineData(inode, volume.InodeSize);
            if (data is null)
            {
                return null;
            }

            var length = (int)Math.Min(inode.Size, data.Length);
            return Encoding.UTF8.GetString(data, 0, length);
        }

        var target = new byte[(int)inode.Size];
        var offset = 0;
        var blockCount = (int)((inode.Size + volume.BlockSize - 1) / volume.BlockSize);
        for (var logical = 0; logical < blockCount && offset < target.Length; logical++)
        {
            if (!TryMapLogical(mapping, (uint)logical, out var physical))
            {
                offset += Math.Min(volume.BlockSize, target.Length - offset);
                continue;
            }

            byte[] block;
            try
            {
                block = volume.ReadBlock(physical);
            }
            catch (FileSystemCorruptedException)
            {
                return null;
            }

            var take = Math.Min(volume.BlockSize, target.Length - offset);
            block.AsSpan(0, take).CopyTo(target.AsSpan(offset));
            offset += take;
        }

        return Encoding.UTF8.GetString(target);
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

    private static Ext4MaintenanceEntryKind KindFromMode(ushort mode) => (mode & Ext4MaintenanceConstants.ModeFormatMask) switch
    {
        Ext4MaintenanceConstants.ModeRegularFile => Ext4MaintenanceEntryKind.RegularFile,
        Ext4MaintenanceConstants.ModeDirectory => Ext4MaintenanceEntryKind.Directory,
        Ext4MaintenanceConstants.ModeSymbolicLink => Ext4MaintenanceEntryKind.SymbolicLink,
        Ext4MaintenanceConstants.ModeCharacterDevice => Ext4MaintenanceEntryKind.CharacterDevice,
        Ext4MaintenanceConstants.ModeBlockDevice => Ext4MaintenanceEntryKind.BlockDevice,
        Ext4MaintenanceConstants.ModeFifo => Ext4MaintenanceEntryKind.Fifo,
        Ext4MaintenanceConstants.ModeSocket => Ext4MaintenanceEntryKind.Socket,
        _ => Ext4MaintenanceEntryKind.Unknown,
    };
}