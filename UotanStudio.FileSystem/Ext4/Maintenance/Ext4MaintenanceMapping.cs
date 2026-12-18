using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal readonly record struct Ext4ExtentRun(uint Logical, long Physical, int Length, bool Unwritten)
{
    internal uint EndLogical => Logical + (uint)Length;
}

internal readonly record struct Ext4MappingProblem(Ext4MaintenanceIssueKind Kind, string Message, long? Block, bool Repaired);

internal sealed class Ext4InodeMapping
{
    private readonly List<Ext4ExtentRun> runs = [];
    private readonly List<long> treeBlocks = [];
    private readonly List<Ext4MappingProblem> problems = [];

    internal IReadOnlyList<Ext4ExtentRun> Runs => runs;

    internal IReadOnlyList<long> TreeBlocks => treeBlocks;

    internal IReadOnlyList<Ext4MappingProblem> Problems => problems;

    internal bool UsesExtents { get; init; }

    internal bool InlineData { get; init; }

    internal bool FastSymlink { get; init; }

    internal bool Reliable { get; set; } = true;

    internal long DataBlockCount
    {
        get
        {
            long count = 0;
            foreach (var run in runs)
            {
                count += run.Length;
            }

            return count;
        }
    }

    internal long TotalBlockCount => DataBlockCount + treeBlocks.Count;

    internal void AddRun(uint logical, long physical, int length, bool unwritten)
    {
        if (length <= 0)
        {
            return;
        }

        if (runs.Count > 0)
        {
            var last = runs[^1];
            if (last.Logical + (uint)last.Length == logical && last.Physical + last.Length == physical
                && last.Unwritten == unwritten && last.Length <= Ext4MaintenanceConstants.ExtentMaxLength)
            {
                runs[^1] = last with { Length = last.Length + length };
                return;
            }
        }

        runs.Add(new Ext4ExtentRun(logical, physical, length, unwritten));
    }

    internal void AddTreeBlock(long block)
    {
        if (!treeBlocks.Contains(block))
        {
            treeBlocks.Add(block);
        }
    }

    internal void AddProblem(Ext4MaintenanceIssueKind kind, string message, long? block = null, bool repaired = false)
    {
        problems.Add(new Ext4MappingProblem(kind, message, block, repaired));
    }

    internal IEnumerable<long> EnumerateDataBlocks()
    {
        foreach (var run in runs)
        {
            for (var i = 0; i < run.Length; i++)
            {
                yield return run.Physical + i;
            }
        }
    }
}

internal static class Ext4MaintenanceMappingParser
{
    private const int InodeDirectCount = 12;
    private const int InodeSingleIndex = 12;
    private const int InodeDoubleIndex = 13;
    private const int InodeTripleIndex = 14;

    internal static Ext4InodeMapping Parse(Ext4MaintenanceVolume volume, uint inodeNumber, Ext4MaintenanceInode inode,
        bool repair, Dictionary<long, byte[]>? repairedBlocks)
    {
        if (inode.HasInlineData)
        {
            return new Ext4InodeMapping { InlineData = true };
        }

        if (inode.IsFastSymlink)
        {
            return new Ext4InodeMapping { FastSymlink = true };
        }

        var mapping = new Ext4InodeMapping { UsesExtents = inode.HasExtents };
        if (inode.HasExtents)
        {
            var root = inode.BlockArea.ToArray();
            var visited = new HashSet<long>();
            ParseExtentNode(volume, inodeNumber, inode, root, true, 0, null, 0, mapping, repair, repairedBlocks, visited);
            if (repair && !root.AsSpan().SequenceEqual(inode.BlockArea))
            {
                root.CopyTo(inode.BlockAreaSpan);
            }

            return mapping;
        }

        ParseIndirect(volume, inodeNumber, inode, mapping);
        return mapping;
    }

    private static uint? ParseExtentNode(Ext4MaintenanceVolume volume, uint inodeNumber, Ext4MaintenanceInode inode,
        byte[] node, bool isRoot, long nodeBlock, int? expectedDepth, int recursionDepth,
        Ext4InodeMapping mapping, bool repair, Dictionary<long, byte[]>? repairedBlocks, HashSet<long> visited)
    {
        const int headerSize = Ext4MaintenanceConstants.ExtentHeaderSize;
        const int entrySize = Ext4MaintenanceConstants.ExtentEntrySize;
        if (node.Length < headerSize)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentHeaderInvalid, "Extent node is shorter than its header.", isRoot ? null : nodeBlock);
            return null;
        }

        var magic = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(0));
        var capacity = isRoot
            ? Ext4MaintenanceConstants.ExtentInodeRootCapacity
            : (volume.BlockSize - headerSize) / entrySize;
        if (magic != Ext4MaintenanceConstants.ExtentMagic)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentHeaderInvalid,
                $"Extent node magic 0x{magic:X4} is not 0x{Ext4MaintenanceConstants.ExtentMagic:X4}.", isRoot ? null : nodeBlock);
            return null;
        }

        var entries = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(2));
        var maximum = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(4));
        var depth = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(6));
        if (depth > Ext4MaintenanceConstants.ExtentMaxDepth)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentDepthInvalid,
                $"Extent tree depth {depth} exceeds the maximum of {Ext4MaintenanceConstants.ExtentMaxDepth}.", nodeBlock);
            return null;
        }

        if (expectedDepth.HasValue && depth != expectedDepth.Value)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentDepthInvalid,
                $"Extent node depth {depth} does not match the expected depth {expectedDepth.Value}.", nodeBlock);
        }

        var changed = false;
        if (entries > capacity)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentEntryInvalid,
                $"Extent node declares {entries} entries but can hold at most {capacity}.", nodeBlock);
            entries = (ushort)capacity;
            if (repair)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(node.AsSpan(2), entries);
                changed = true;
            }
        }

        if (maximum > capacity || maximum < entries)
        {
            mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentHeaderInvalid,
                $"Extent node maximum {maximum} is inconsistent with capacity {capacity} and {entries} entries.", nodeBlock, repair);
            if (repair)
            {
                maximum = (ushort)capacity;
                BinaryPrimitives.WriteUInt16LittleEndian(node.AsSpan(4), maximum);
                changed = true;
            }
            else
            {
                mapping.Reliable = false;
            }
        }

        var firstLogical = (uint?)null;
        uint? previousIndexBlock = null;
        for (var index = 0; index < entries; index++)
        {
            var offset = headerSize + (index * entrySize);
            if (offset + entrySize > node.Length)
            {
                break;
            }

            if (depth == 0)
            {
                var logical = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(offset));
                var rawLength = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset + 4));
                var startHigh = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset + 6));
                var startLow = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(offset + 8));
                var unwritten = rawLength > Ext4MaintenanceConstants.ExtentMaxLength;
                var length = unwritten ? rawLength - Ext4MaintenanceConstants.ExtentMaxLength : rawLength;
                var physical = ((long)startHigh << 32) | startLow;
                if (length <= 0 || logical > uint.MaxValue - (uint)length)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentEntryInvalid,
                        $"Extent entry at index {index} has an invalid logical range.", nodeBlock);
                    continue;
                }

                if (physical < volume.FirstDataBlock || physical > (long)volume.Superblock.BlocksCount - length)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentOutOfRange,
                        $"Extent entry at index {index} maps physical blocks {physical}..{physical + length - 1} outside the filesystem.", physical);
                    continue;
                }

                if (mapping.Runs.Count > 0)
                {
                    var previous = mapping.Runs[^1];
                    if (logical < previous.Logical + (uint)previous.Length)
                    {
                        mapping.Reliable = false;
                        mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentOverlap,
                            $"Extent entry at index {index} overlaps a previous logical range.", nodeBlock);
                    }
                }

                mapping.AddRun(logical, physical, length, unwritten);
                firstLogical ??= logical;
            }
            else
            {
                var indexLogical = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(offset));
                var leafLow = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(offset + 4));
                var leafHigh = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset + 8));
                var childBlock = ((long)leafHigh << 32) | leafLow;
                if (previousIndexBlock.HasValue && indexLogical <= previousIndexBlock.Value)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentIndexInvalid,
                        $"Extent index entry {index} is not ordered after the previous entry.", nodeBlock);
                }

                previousIndexBlock = indexLogical;
                if (childBlock < volume.FirstDataBlock || (ulong)childBlock >= volume.Superblock.BlocksCount)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentTreeBlockOutOfRange,
                        $"Extent index entry {index} points to block {childBlock} outside the filesystem.", childBlock);
                    continue;
                }

                if (recursionDepth >= Ext4MaintenanceConstants.ExtentMaxDepth)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentDepthInvalid, "Extent tree recursion exceeds the supported depth.", childBlock);
                    continue;
                }

                if (!visited.Add(childBlock))
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentTreeBlockShared,
                        $"Extent tree block {childBlock} is referenced more than once.", childBlock);
                    continue;
                }

                byte[] childBytes;
                try
                {
                    childBytes = volume.ReadBlock(childBlock);
                }
                catch (FileSystemCorruptedException)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentTreeBlockOutOfRange,
                        $"Extent tree block {childBlock} lies outside the image bounds.", childBlock);
                    continue;
                }

                mapping.AddTreeBlock(childBlock);
                var childFirst = ParseExtentNode(volume, inodeNumber, inode, childBytes, false, childBlock, depth - 1,
                    recursionDepth + 1, mapping, repair, repairedBlocks, visited);
                if (childFirst.HasValue && childFirst.Value != indexLogical)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentIndexInvalid,
                        $"Extent index entry {index} declares logical block {indexLogical} but its child starts at {childFirst.Value}.", childBlock);
                }

                firstLogical ??= indexLogical;
            }
        }

        if (!isRoot)
        {
            var effectiveMaximum = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(4));
            if (effectiveMaximum > 0 && effectiveMaximum <= capacity)
            {
                var tail = headerSize + (effectiveMaximum * entrySize);
                if (tail + 4 <= node.Length && volume.Superblock.HasMetadataCsum)
                {
                    var stored = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(tail));
                    var computed = Ext4MaintenanceChecksums.ExtentBlock(volume.CsumSeed, inodeNumber, inode.Generation, node, tail);
                    if (stored != computed)
                    {
                        mapping.AddProblem(Ext4MaintenanceIssueKind.ExtentTreeBlockChecksumMismatch,
                            $"Extent tree block {nodeBlock} checksum does not match its content.", nodeBlock, repair);
                        if (repair && repairedBlocks is not null)
                        {
                            BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(tail), computed);
                            repairedBlocks[nodeBlock] = node;
                        }
                        else
                        {
                            mapping.Reliable = false;
                        }
                    }
                }
            }

            if (repair && changed && repairedBlocks is not null)
            {
                repairedBlocks[nodeBlock] = node;
            }
        }

        return firstLogical;
    }

    private static void ParseIndirect(Ext4MaintenanceVolume volume, uint inodeNumber, Ext4MaintenanceInode inode,
        Ext4InodeMapping mapping)
    {
        var pointersPerBlock = volume.BlockSize / 4;
        var blockArea = inode.BlockArea;
        for (var index = 0; index < InodeDirectCount; index++)
        {
            var pointer = BinaryPrimitives.ReadUInt32LittleEndian(blockArea.Slice(index * 4, 4));
            if (pointer == 0)
            {
                continue;
            }

            if (pointer < volume.FirstDataBlock || pointer >= volume.Superblock.BlocksCount)
            {
                mapping.Reliable = false;
                mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid,
                    $"Direct block pointer {index} of inode {inodeNumber} points to block {pointer} outside the filesystem.", pointer);
                continue;
            }

            mapping.AddRun((uint)index, pointer, 1, false);
        }

        if (pointersPerBlock <= 0)
        {
            return;
        }

        var single = BinaryPrimitives.ReadUInt32LittleEndian(blockArea.Slice(InodeSingleIndex * 4, 4));
        if (single != 0)
        {
            ParseIndirectBlock(volume, inodeNumber, mapping, single, 1, InodeDirectCount, 0);
        }

        var @double = BinaryPrimitives.ReadUInt32LittleEndian(blockArea.Slice(InodeDoubleIndex * 4, 4));
        if (@double != 0)
        {
            ParseIndirectBlock(volume, inodeNumber, mapping, @double, 2, InodeDirectCount, 0);
        }

        var triple = BinaryPrimitives.ReadUInt32LittleEndian(blockArea.Slice(InodeTripleIndex * 4, 4));
        if (triple != 0)
        {
            ParseIndirectBlock(volume, inodeNumber, mapping, triple, 3, InodeDirectCount, 0);
        }
    }

    private static void ParseIndirectBlock(Ext4MaintenanceVolume volume, uint inodeNumber, Ext4InodeMapping mapping,
        uint block, int level, long baseLogical, int depthGuard)
    {
        if (depthGuard > 4)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid, "Indirect block recursion exceeds the supported depth.", block);
            return;
        }

        if (block < volume.FirstDataBlock || block >= volume.Superblock.BlocksCount)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid,
                $"Indirect block {block} of inode {inodeNumber} lies outside the filesystem.", block);
            return;
        }

        byte[] data;
        try
        {
            data = volume.ReadBlock(block);
        }
        catch (FileSystemCorruptedException)
        {
            mapping.Reliable = false;
            mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid,
                $"Indirect block {block} of inode {inodeNumber} lies outside the image bounds.", block);
            return;
        }

        mapping.AddTreeBlock(block);
        var pointersPerBlock = volume.BlockSize / 4;
        long span = 1;
        for (var i = 1; i < level; i++)
        {
            span *= pointersPerBlock;
        }

        for (var index = 0; index < pointersPerBlock; index++)
        {
            var pointer = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(index * 4, 4));
            if (pointer == 0)
            {
                continue;
            }

            var logical = baseLogical + (index * span);
            if (logical > uint.MaxValue)
            {
                mapping.Reliable = false;
                mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid,
                    $"Indirect mapping of inode {inodeNumber} exceeds the 32-bit logical block range.", block);
                return;
            }

            if (level == 1)
            {
                if (pointer < volume.FirstDataBlock || pointer >= volume.Superblock.BlocksCount)
                {
                    mapping.Reliable = false;
                    mapping.AddProblem(Ext4MaintenanceIssueKind.IndirectBlockInvalid,
                        $"Data block pointer in indirect block {block} points to {pointer} outside the filesystem.", pointer);
                    continue;
                }

                mapping.AddRun((uint)logical, pointer, 1, false);
            }
            else
            {
                ParseIndirectBlock(volume, inodeNumber, mapping, pointer, level - 1, logical, depthGuard + 1);
            }
        }
    }
}

internal sealed class Ext4TreeBlockWrite
{
    internal Ext4TreeBlockWrite(long block, byte[] data)
    {
        Block = block;
        Data = data;
    }

    internal long Block { get; }

    internal byte[] Data { get; }
}

internal static class Ext4ExtentTreeWriter
{
    private const int HeaderSize = Ext4MaintenanceConstants.ExtentHeaderSize;
    private const int EntrySize = Ext4MaintenanceConstants.ExtentEntrySize;

    internal static List<Ext4ExtentRun> NormalizeRuns(IReadOnlyList<Ext4ExtentRun> runs)
    {
        var ordered = runs.OrderBy(static run => run.Logical).ToList();
        var normalized = new List<Ext4ExtentRun>();
        foreach (var source in ordered)
        {
            var remaining = source;
            var maxLength = source.Unwritten ? Ext4MaintenanceConstants.ExtentMaxUnwrittenLength : Ext4MaintenanceConstants.ExtentMaxLength;
            while (remaining.Length > 0)
            {
                var take = Math.Min(remaining.Length, maxLength);
                var piece = remaining with { Length = take };
                if (normalized.Count > 0)
                {
                    var last = normalized[^1];
                    if (last.Logical + (uint)last.Length == piece.Logical && last.Physical + last.Length == piece.Physical
                        && last.Unwritten == piece.Unwritten && last.Length + take <= maxLength)
                    {
                        normalized[^1] = last with { Length = last.Length + take };
                        piece = default;
                    }
                }

                if (piece.Length > 0)
                {
                    normalized.Add(piece);
                }

                remaining = remaining with { Logical = remaining.Logical + (uint)take, Physical = remaining.Physical + take, Length = remaining.Length - take };
            }
        }

        return normalized;
    }

    internal static int ComputeTreeBlockCount(int runCount, int blockSize)
    {
        if (runCount <= Ext4MaintenanceConstants.ExtentInodeRootCapacity)
        {
            return 0;
        }

        var perNode = (blockSize - HeaderSize) / EntrySize;
        var nodes = (runCount + perNode - 1) / perNode;
        var total = nodes;
        while (nodes > Ext4MaintenanceConstants.ExtentInodeRootCapacity)
        {
            nodes = (nodes + perNode - 1) / perNode;
            total += nodes;
        }

        return total;
    }

    internal static void Write(Ext4MaintenanceInode inode, uint inodeNumber, int blockSize, bool metadataChecksum, uint checksumSeed,
        IReadOnlyList<Ext4ExtentRun> runs, IReadOnlyList<long> treeBlocks, List<Ext4TreeBlockWrite> writes)
    {
        var perNode = (blockSize - HeaderSize) / EntrySize;
        var normalized = NormalizeRuns(runs);
        var required = ComputeTreeBlockCount(normalized.Count, blockSize);
        if (required != treeBlocks.Count)
        {
            throw new InvalidOperationException($"Extent tree for inode {inodeNumber} requires {required} tree blocks but {treeBlocks.Count} were assigned.");
        }

        if (normalized.Count <= Ext4MaintenanceConstants.ExtentInodeRootCapacity)
        {
            var root = new byte[60];
            WriteHeader(root, normalized.Count, Ext4MaintenanceConstants.ExtentInodeRootCapacity, 0);
            for (var i = 0; i < normalized.Count; i++)
            {
                WriteLeafEntry(root.AsSpan(HeaderSize + (i * EntrySize), EntrySize), normalized[i]);
            }

            root.CopyTo(inode.BlockAreaSpan);
            return;
        }

        var treeIndex = 0;
        var currentLevel = new List<(long Block, uint FirstLogical, int Depth)>();
        for (var offset = 0; offset < normalized.Count; offset += perNode)
        {
            var count = Math.Min(perNode, normalized.Count - offset);
            var block = treeBlocks[treeIndex++];
            var data = new byte[blockSize];
            WriteHeader(data, count, perNode, 0);
            for (var i = 0; i < count; i++)
            {
                WriteLeafEntry(data.AsSpan(HeaderSize + (i * EntrySize), EntrySize), normalized[offset + i]);
            }

            if (metadataChecksum)
            {
                WriteChecksum(data, perNode, inodeNumber, inode.Generation, checksumSeed);
            }

            writes.Add(new Ext4TreeBlockWrite(block, data));
            currentLevel.Add((block, normalized[offset].Logical, 0));
        }

        var childDepth = 0;
        while (currentLevel.Count > Ext4MaintenanceConstants.ExtentInodeRootCapacity)
        {
            var parents = new List<(long Block, uint FirstLogical, int Depth)>();
            for (var offset = 0; offset < currentLevel.Count; offset += perNode)
            {
                var count = Math.Min(perNode, currentLevel.Count - offset);
                var block = treeBlocks[treeIndex++];
                var data = new byte[blockSize];
                WriteHeader(data, count, perNode, childDepth + 1);
                for (var i = 0; i < count; i++)
                {
                    var child = currentLevel[offset + i];
                    WriteIndexEntry(data.AsSpan(HeaderSize + (i * EntrySize), EntrySize), child.FirstLogical, child.Block);
                }

                if (metadataChecksum)
                {
                    WriteChecksum(data, perNode, inodeNumber, inode.Generation, checksumSeed);
                }

                writes.Add(new Ext4TreeBlockWrite(block, data));
                parents.Add((block, currentLevel[offset].FirstLogical, childDepth + 1));
            }

            currentLevel = parents;
            childDepth++;
        }

        Span<byte> rootBytes = stackalloc byte[60];
        rootBytes.Clear();
        WriteHeader(rootBytes, currentLevel.Count, Ext4MaintenanceConstants.ExtentInodeRootCapacity, childDepth + 1);
        for (var i = 0; i < currentLevel.Count; i++)
        {
            WriteIndexEntry(rootBytes.Slice(HeaderSize + (i * EntrySize), EntrySize), currentLevel[i].FirstLogical, currentLevel[i].Block);
        }

        rootBytes.CopyTo(inode.BlockAreaSpan);
        if (treeIndex != treeBlocks.Count)
        {
            throw new InvalidOperationException($"Extent tree for inode {inodeNumber} did not consume all assigned tree blocks.");
        }
    }

    private static void WriteHeader(Span<byte> destination, int entries, int maximum, int depth)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination, Ext4MaintenanceConstants.ExtentMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], (ushort)entries);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], (ushort)maximum);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..], (ushort)depth);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[8..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[10..], 0);
    }

    private static void WriteLeafEntry(Span<byte> destination, Ext4ExtentRun run)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, run.Logical);
        var rawLength = run.Unwritten ? run.Length + Ext4MaintenanceConstants.ExtentMaxLength : run.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], (ushort)rawLength);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..], (ushort)(run.Physical >> 32));
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], (uint)run.Physical);
    }

    private static void WriteIndexEntry(Span<byte> destination, uint logical, long childBlock)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, logical);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], (uint)childBlock);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[8..], (ushort)(childBlock >> 32));
    }

    private static void WriteChecksum(byte[] data, int perNode, uint inodeNumber, uint generation, uint checksumSeed)
    {
        var tail = HeaderSize + (perNode * EntrySize);
        var checksum = Ext4MaintenanceChecksums.ExtentBlock(checksumSeed, inodeNumber, generation, data, tail);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(tail), checksum);
    }
}