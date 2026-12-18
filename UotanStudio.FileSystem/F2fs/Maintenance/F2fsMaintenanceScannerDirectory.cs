using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.Hash.F2fsDentryHash;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed partial class F2fsMaintenanceScanner
{
    private sealed class DirectoryArea
    {
        public required byte[] Data { get; init; }

        public required int BitmapSize { get; init; }

        public required int ReservedSize { get; init; }

        public required int SlotCount { get; init; }

        public required int Length { get; init; }

        public required uint BlockAddress { get; init; }

        public required int InlineOffset { get; init; }

        public required bool IsInline { get; init; }

        public bool Dirty { get; set; }

        public int DentryBase => BitmapSize + ReservedSize;

        public int NameBase => DentryBase + SlotCount * F2fsMaintenanceConstants.DirectoryEntrySize;
    }

    private sealed class DentryRecord
    {
        public required DirectoryArea Area { get; init; }

        public required int Position { get; init; }

        public required int Slots { get; init; }

        public required int DentryOffset { get; init; }

        public required int NameOffset { get; init; }

        public required uint Hash { get; init; }

        public required uint Ino { get; init; }

        public required ushort NameLen { get; init; }

        public required byte FileType { get; init; }

        public required string Name { get; init; }

        public bool Removed { get; set; }
    }

    private void ScanDirectory(F2fsLiveInode live, byte[] page, F2fsInode inode, string path)
    {
        if (inode.HasInlineDentry)
        {
            var inlineOffset = inode.InlineDataOffset;
            var inlineData = inode.MaxInlineData;
            var inlineSlots = inlineData * 8 / ((F2fsMaintenanceConstants.DirectoryEntrySize + F2fsMaintenanceConstants.SlotLength) * 8 + 1);
            var inlineBitmapSize = (inlineSlots + 7) / 8;
            var inlineReserved = inlineData - (F2fsMaintenanceConstants.DirectoryEntrySize + F2fsMaintenanceConstants.SlotLength) * inlineSlots - inlineBitmapSize;
            if (inlineSlots <= 0 || inlineReserved < 0 || inlineOffset < 0 || inlineOffset > F2fsNode.InodeEndOffset
                || inlineData < 0 || inlineData > F2fsNode.InodeEndOffset - inlineOffset)
            {
                Report(F2fsMaintenanceArea.Dentry, "InlineDirectoryLayoutInvalid", F2fsMaintenanceSeverity.Error,
                    $"Inline directory inode {live.Ino} has an invalid inline layout.", path, live.Ino, live.BlockAddress);
                return;
            }

            var data = page.AsSpan(inlineOffset, inlineData).ToArray();
            var area = new DirectoryArea
            {
                Data = data,
                BitmapSize = inlineBitmapSize,
                ReservedSize = inlineReserved,
                SlotCount = inlineSlots,
                Length = inlineData,
                BlockAddress = 0,
                InlineOffset = inlineOffset,
                IsInline = true,
            };
            ProcessDirectoryArea(live, area, path);
            if (_repair && area.Dirty)
            {
                PatchFor(live.Ino).WriteBytes(inlineOffset, area.Data);
            }

            return;
        }

        var blockCount = inode.Size == 0 ? 0 : (int)((inode.Size + 4095UL) / 4096UL);
        var logicalData = live.LogicalData;
        if (logicalData is null)
        {
            return;
        }

        for (var logical = 0; logical < blockCount && logical < logicalData.Count; logical++)
        {
            var address = logicalData[logical];
            if (address == 0 || !IsMainBlock(address))
            {
                continue;
            }

            var block = _volume.ReadBlockBytes(address);
            var area = new DirectoryArea
            {
                Data = block,
                BitmapSize = F2fsMaintenanceConstants.DentryBitmapSize,
                ReservedSize = F2fsMaintenanceConstants.DentryReservedSize,
                SlotCount = F2fsMaintenanceConstants.SlotsPerBlock,
                Length = 4096,
                BlockAddress = address,
                InlineOffset = 0,
                IsInline = false,
            };
            ProcessDirectoryArea(live, area, path);
            if (_repair && area.Dirty)
            {
                _volume.WriteBlock(address, area.Data);
            }
        }
    }

    private void ProcessDirectoryArea(F2fsLiveInode live, DirectoryArea area, string path)
    {
        if (area.Length < area.DentryBase + area.SlotCount * (F2fsMaintenanceConstants.DirectoryEntrySize + F2fsMaintenanceConstants.SlotLength)
            || area.BitmapSize + area.ReservedSize > area.Length)
        {
            Report(F2fsMaintenanceArea.Dentry, "DentryAreaTruncated", F2fsMaintenanceSeverity.Error,
                $"Directory inode {live.Ino} dentry area is smaller than its slot layout.", path, live.Ino,
                area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress);
            return;
        }

        var entries = new List<DentryRecord>();
        var position = 0;
        while (position < area.SlotCount)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (!F2fsMaintenanceConstants.TestLeBit(position, area.Data.AsSpan(0, area.BitmapSize)))
            {
                position++;
                continue;
            }

            var dentryOffset = area.DentryBase + position * F2fsMaintenanceConstants.DirectoryEntrySize;
            var nameOffset = area.NameBase + position * F2fsMaintenanceConstants.SlotLength;
            if (dentryOffset + F2fsMaintenanceConstants.DirectoryEntrySize > area.Length
                || nameOffset > area.Length)
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryAreaTruncated", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} dentry at slot {position} exceeds its area.", path, live.Ino,
                    area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress);
                break;
            }

            var hash = BinaryPrimitives.ReadUInt32LittleEndian(area.Data.AsSpan(dentryOffset));
            var ino = BinaryPrimitives.ReadUInt32LittleEndian(area.Data.AsSpan(dentryOffset + 4));
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(area.Data.AsSpan(dentryOffset + 8));
            var fileType = area.Data[dentryOffset + 10];
            var slots = (nameLen + F2fsMaintenanceConstants.SlotLength - 1) / F2fsMaintenanceConstants.SlotLength;
            if (nameLen == 0 || nameLen > 255 || slots <= 0 || position + slots > area.SlotCount
                || nameOffset + slots * F2fsMaintenanceConstants.SlotLength > area.Length)
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryInvalid", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} has an invalid dentry at slot {position} (name length {nameLen}).", path,
                    live.Ino, area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress);
                if (_repair)
                {
                    var clearSlots = Math.Max(1, slots);
                    ClearDentrySlots(area, position, Math.Min(clearSlots, area.SlotCount - position));
                }

                position++;
                continue;
            }

            var missingBitmap = false;
            for (var slot = position; slot < position + slots; slot++)
            {
                if (!F2fsMaintenanceConstants.TestLeBit(slot, area.Data.AsSpan(0, area.BitmapSize)))
                {
                    missingBitmap = true;
                    if (_repair)
                    {
                        F2fsMaintenanceConstants.SetLeBit(slot, area.Data.AsSpan(0, area.BitmapSize));
                        area.Dirty = true;
                    }
                }
            }

            if (missingBitmap)
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryBitmapIncomplete", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} dentry at slot {position} does not occupy all {slots} of its slots.",
                    path, live.Ino, area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress,
                    repairable: _repair, repairAction: "set missing dentry slot bits");
            }

            var name = Encoding.UTF8.GetString(area.Data.AsSpan(nameOffset, nameLen));
            if (name.Length == 0 || name.Contains('\0') || name.Contains('/'))
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryNameInvalid", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} has an invalid dentry name at slot {position}.", path, live.Ino,
                    area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress,
                    repairable: _repair, repairAction: "removed invalid directory entry");
                if (_repair)
                {
                    ClearDentrySlots(area, position, slots);
                }

                position += slots;
                continue;
            }

            entries.Add(new DentryRecord
            {
                Area = area,
                Position = position,
                Slots = slots,
                DentryOffset = dentryOffset,
                NameOffset = nameOffset,
                Hash = hash,
                Ino = ino,
                NameLen = nameLen,
                FileType = fileType,
                Name = name,
            });
            position += slots;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (entry.Removed)
            {
                continue;
            }

            var blockForIssue = area.BlockAddress == 0 ? live.BlockAddress : area.BlockAddress;
            if (entry.Name is "." or "..")
            {
                var expectedIno = entry.Name == "." ? live.Ino : (live.IsRoot ? _rootIno : live.ParentInode);
                var expectedHash = F2fsDentryHash.Compute(entry.Name);
                var inoAccepted = entry.Name == "."
                    ? entry.Ino == live.Ino
                    : entry.Ino == expectedIno || entry.Ino == live.Ino;
                if (!inoAccepted || entry.FileType != 2 || entry.Hash != expectedHash)
                {
                    Report(F2fsMaintenanceArea.Dentry, "DentryDotInvalid", F2fsMaintenanceSeverity.Error,
                        $"Directory inode {live.Ino} entry '{entry.Name}' has wrong inode, type or hash.", path,
                        live.Ino, blockForIssue, repairable: _repair, repairAction: "corrected dot directory entry");
                    if (_repair)
                    {
                        WriteDentry(entry, expectedHash, expectedIno, 2);
                    }
                }

                continue;
            }

            if (!names.Add(entry.Name))
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryDuplicateName", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} contains duplicate name '{entry.Name}'.", path, live.Ino, blockForIssue,
                    repairable: _repair, repairAction: "removed duplicate directory entry");
                if (_repair)
                {
                    ClearDentrySlots(area, entry.Position, entry.Slots);
                    entry.Removed = true;
                }

                continue;
            }

            if (entry.Ino < ReservedNodeCount || entry.Ino >= _volume.MaxNid)
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryInodeOutOfRange", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} entry '{entry.Name}' references inode {entry.Ino} outside the node range.",
                    path, live.Ino, blockForIssue, repairable: _repair, repairAction: "removed invalid directory entry");
                if (_repair)
                {
                    ClearDentrySlots(area, entry.Position, entry.Slots);
                    entry.Removed = true;
                }

                continue;
            }

            if (_stack.Contains(entry.Ino))
            {
                Report(F2fsMaintenanceArea.Dentry, "DirectoryCycle", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} entry '{entry.Name}' creates a directory cycle to inode {entry.Ino}.",
                    path, live.Ino, blockForIssue, repairable: _repair, repairAction: "removed cyclic directory entry");
                if (_repair)
                {
                    ClearDentrySlots(area, entry.Position, entry.Slots);
                    entry.Removed = true;
                }

                continue;
            }

            var exists = _model.Inodes.TryGetValue(entry.Ino, out var child);
            if (exists && child!.Kind == F2fsParser.F2fsEntryKind.Directory)
            {
                Report(F2fsMaintenanceArea.Dentry, "DirectoryHardLink", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} entry '{entry.Name}' references already linked directory inode {entry.Ino}.",
                    path, live.Ino, blockForIssue, repairable: _repair, repairAction: "removed duplicate directory link");
                if (_repair)
                {
                    ClearDentrySlots(area, entry.Position, entry.Slots);
                    entry.Removed = true;
                }

                continue;
            }

            var childPath = live.Path.Length == 0 ? entry.Name : live.Path + "/" + entry.Name;
            if (!exists)
            {
                if (!_volume.TryReadNatEntry(entry.Ino, out var childNat) || !IsMainBlock(childNat.BlockAddress))
                {
                    Report(F2fsMaintenanceArea.Dentry, "DentryTargetInvalid", F2fsMaintenanceSeverity.Error,
                        $"Directory inode {live.Ino} entry '{entry.Name}' references inode {entry.Ino} with no usable NAT entry.",
                        path, live.Ino, blockForIssue, repairable: _repair, repairAction: "removed invalid directory entry");
                    if (_repair)
                    {
                        ClearDentrySlots(area, entry.Position, entry.Slots);
                        entry.Removed = true;
                    }

                    continue;
                }

                var visit = VisitInode(entry.Ino, childPath, live.Ino, isRoot: false, isQuota: false);
                if (visit is F2fsInodeVisitResult.Failed or F2fsInodeVisitResult.Cycle)
                {
                    Report(F2fsMaintenanceArea.Dentry, "DentryTargetUnreadable", F2fsMaintenanceSeverity.Error,
                        $"Directory inode {live.Ino} entry '{entry.Name}' references unreadable inode {entry.Ino}.",
                        path, live.Ino, blockForIssue, repairable: _repair, repairAction: "removed invalid directory entry");
                    if (_repair)
                    {
                        ClearDentrySlots(area, entry.Position, entry.Slots);
                        entry.Removed = true;
                    }

                    continue;
                }

                child = _model.Inodes[entry.Ino];
            }

            _model.LinkReferences[entry.Ino] = _model.LinkReferences.GetValueOrDefault(entry.Ino) + 1;
            if (child!.Kind == F2fsParser.F2fsEntryKind.Directory)
            {
                live.SubdirectoryCount++;
            }

            var expectedHashCode = F2fsDentryHash.Compute(entry.Name);
            var expectedType = ExpectedFileType(child.Inode);
            if (entry.Hash != expectedHashCode || entry.FileType != expectedType)
            {
                Report(F2fsMaintenanceArea.Dentry, "DentryMetadataMismatch", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} entry '{entry.Name}' hash or file type does not match its target inode.",
                    childPath, entry.Ino, blockForIssue, repairable: _repair, repairAction: "corrected dentry hash and type");
                if (_repair)
                {
                    WriteDentry(entry, expectedHashCode, entry.Ino, expectedType);
                }
            }

            if (child.Kind == F2fsParser.F2fsEntryKind.Directory)
            {
                if (child.Inode.Pino != live.Ino)
                {
                    Report(F2fsMaintenanceArea.Inode, "InodeParentMismatch", F2fsMaintenanceSeverity.Error,
                        $"Directory inode {child.Ino} records parent {child.Inode.Pino} instead of {live.Ino}.",
                        childPath, child.Ino, child.BlockAddress, repairable: _repair, repairAction: "updated inode parent");
                    if (_repair)
                    {
                        PatchFor(child.Ino).WriteUInt32(84, live.Ino);
                    }
                }

                var nameBytes = Encoding.UTF8.GetBytes(entry.Name);
                if (child.Inode.Namelen != (uint)nameBytes.Length
                    || !child.Inode.Name.AsSpan().SequenceEqual(nameBytes))
                {
                    Report(F2fsMaintenanceArea.Inode, "InodeNameMismatch", F2fsMaintenanceSeverity.Error,
                        $"Directory inode {child.Ino} stored name does not match entry '{entry.Name}'.", childPath,
                        child.Ino, child.BlockAddress, repairable: _repair, repairAction: "updated inode name");
                    if (_repair)
                    {
                        var patch = PatchFor(child.Ino);
                        patch.WriteUInt32(88, (uint)nameBytes.Length);
                        patch.WriteBytes(92, new byte[255]);
                        patch.WriteBytes(92, nameBytes);
                    }
                }
            }

            if (_model.Tree.Count >= F2fsMaintenanceConstants.MaxTreeEntries)
            {
                Report(F2fsMaintenanceArea.Tree, "TreeEntryLimitExceeded", F2fsMaintenanceSeverity.Error,
                    $"Directory tree exceeds {F2fsMaintenanceConstants.MaxTreeEntries} entries; remaining entries are skipped.",
                    path, live.Ino);
                return;
            }

            _model.Tree.Add(new F2fsTreeRecord
            {
                Path = childPath,
                Inode = entry.Ino,
                ParentInode = live.Ino,
                Name = entry.Name,
                Kind = child.Kind,
            });
        }
    }

    private static byte ExpectedFileType(F2fsInode inode)
        => (inode.Mode & 0xF000) switch
        {
            0x8000 => 1,
            0x4000 => 2,
            0x2000 => 3,
            0x6000 => 4,
            0x1000 => 5,
            0xC000 => 6,
            0xA000 => 7,
            _ => 0,
        };

    private void WriteDentry(DentryRecord entry, uint hash, uint ino, byte fileType)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(entry.Area.Data.AsSpan(entry.DentryOffset), hash);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.Area.Data.AsSpan(entry.DentryOffset + 4), ino);
        entry.Area.Data[entry.DentryOffset + 10] = fileType;
        entry.Area.Dirty = true;
    }

    private void ClearDentrySlots(DirectoryArea area, int position, int slots)
    {
        var end = Math.Min(area.SlotCount, position + slots);
        for (var slot = position; slot < end; slot++)
        {
            F2fsMaintenanceConstants.ClearLeBit(slot, area.Data.AsSpan(0, area.BitmapSize));
            var dentryOffset = area.DentryBase + slot * F2fsMaintenanceConstants.DirectoryEntrySize;
            if (dentryOffset + F2fsMaintenanceConstants.DirectoryEntrySize <= area.Length)
            {
                area.Data.AsSpan(dentryOffset, F2fsMaintenanceConstants.DirectoryEntrySize).Clear();
            }

            var nameOffset = area.NameBase + slot * F2fsMaintenanceConstants.SlotLength;
            if (nameOffset + F2fsMaintenanceConstants.SlotLength <= area.Length)
            {
                area.Data.AsSpan(nameOffset, F2fsMaintenanceConstants.SlotLength).Clear();
            }
        }

        area.Dirty = true;
    }

    private string? ReadSymlinkTarget(F2fsLiveInode live, byte[] page, F2fsInode inode, string path)
    {
        if (inode.Size > 4096)
        {
            Report(F2fsMaintenanceArea.Inode, "SymlinkTargetTooLong", F2fsMaintenanceSeverity.Error,
                $"Symbolic link inode {live.Ino} target length {inode.Size} exceeds 4096 bytes.", path, live.Ino,
                live.BlockAddress);
        }

        var length = (int)Math.Min(inode.Size, 4096UL);
        if (inode.HasInlineData)
        {
            if (inode.Size > (ulong)inode.MaxInlineData)
            {
                Report(F2fsMaintenanceArea.Inode, "SymlinkInlineSizeInvalid", F2fsMaintenanceSeverity.Error,
                    $"Symbolic link inode {live.Ino} inline target exceeds inline capacity.", path, live.Ino,
                    live.BlockAddress);
                return null;
            }

            var inline = inode.ReadInlineBytes(page, inode.Size);
            return Encoding.UTF8.GetString(inline);
        }

        if (length == 0)
        {
            return string.Empty;
        }

        var result = new byte[length];
        var logicalData = live.LogicalData;
        var copied = 0;
        for (var i = 0; copied < length; i++)
        {
            var address = logicalData is not null && i < logicalData.Count ? logicalData[i] : 0u;
            if (address == 0 || !IsMainBlock(address))
            {
                if (logicalData is not null && i < logicalData.Count)
                {
                    Report(F2fsMaintenanceArea.Inode, "SymlinkDataHole", F2fsMaintenanceSeverity.Error,
                        $"Symbolic link inode {live.Ino} is missing data for logical block {i}.", path, live.Ino,
                        live.BlockAddress);
                }

                break;
            }

            var block = _volume.ReadBlockBytes(address);
            var count = Math.Min(4096, length - copied);
            block.AsSpan(0, count).CopyTo(result.AsSpan(copied));
            copied += count;
        }

        return Encoding.UTF8.GetString(result.AsSpan(0, copied));
    }
}