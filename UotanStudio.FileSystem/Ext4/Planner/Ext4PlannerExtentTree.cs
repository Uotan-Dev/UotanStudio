using System.Buffers.Binary;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Result codes of the extent tree operations. <para>extent 树操作返回码。</para></summary>
internal enum Ext4PlannerExtentStatus
{
    Ok,
    NoNext,
    NoPrev,
    NoUp,
    NoDown,
    NoCurrentNode,
    NotFound,
    BadHeader,
    InodeNotExtent,
    CsumInvalid,
    InvalidLength,
    CantInsert,
    CantSplit,
    OpNotSupported,
    LeafBad,
    FileTooBig,
    InlineDataNoBlock,
}

/// <summary>Decoded logical extent. <para>解码后的逻辑 extent。</para></summary>
internal struct Ext4PlannerExtent
{
    /// <summary>First physical block. <para>起始物理块。</para></summary>
    public long PhysicalBlock;

    /// <summary>First logical block. <para>起始逻辑块。</para></summary>
    public long LogicalBlock;

    /// <summary>Number of covered blocks. <para>覆盖的块数。</para></summary>
    public int Length;

    /// <summary>Leaf/uninitialized/second-visit flags. <para>叶/未初始化/二次访问标志。</para></summary>
    public int Flags;
}

/// <summary>One level of the extent tree traversal path (<c>struct extent_path</c>). <para>extent 树遍历路径的一层（<c>struct extent_path</c>）。</para></summary>
internal sealed class Ext4PlannerExtentPath
{
    internal byte[] Buffer = [];
    internal int Entries;
    internal int MaxEntries;
    internal int Left;
    internal int VisitNum;
    internal int Flags;
    internal long EndBlock;
    internal long Block;
    internal int Current = -1;
}

/// <summary>Mutable extent tree handle. <para>可变的 extent 树句柄。</para></summary>
internal sealed class Ext4PlannerExtentHandle
{
    internal required Ext4PlannerFileSystem Fs { get; init; }
    internal uint InodeNumber { get; init; }
    internal required Ext4PlannerInode Inode { get; init; }
    internal int MaxDepth;
    internal int Level;
    internal int MaxPaths;
    internal int Type;
    internal Ext4PlannerExtentPath[] Paths = [];
}

/// <summary>
/// Implements the ext4 extent tree, extent block mapping and regular-file writer used by the populate layer.
/// <para>实现填充层使用的 ext4 extent 树、extent 块映射与常规文件写入器。</para>
/// </summary>
internal static class Ext4PlannerExtentTree
{
    internal const int HeaderSize = 12;
    internal const int EntrySize = 12;
    internal const ushort Magic = 0xF30A;
    internal const int InitMaxLen = 32768;
    internal const int UninitMaxLen = 32767;
    internal const long MaxExtentLblk = (1L << 32) - 1;

    internal const int FlagLeaf = 0x0001;
    internal const int FlagUninit = 0x0002;
    internal const int FlagSecondVisit = 0x0004;

    internal const int OpCurrent = 0;
    internal const int OpRoot = 1;
    internal const int OpLastLeaf = 2;
    internal const int OpFirstSib = 3;
    internal const int OpLastSib = 4;
    internal const int OpNextSib = 5;
    internal const int OpPrevSib = 6;
    internal const int OpNextLeaf = 7;
    internal const int OpPrevLeaf = 8;
    internal const int OpNext = 9;
    internal const int OpPrev = 10;
    internal const int OpUp = 11;
    internal const int OpDown = 12;
    internal const int OpDownAndLast = 13;

    internal const int InsertAfter = 0x0001;
    internal const int InsertNoSplit = 0x0002;
    internal const int DeleteKeepEmpty = 0x0001;
    internal const int SetBmapUninit = 0x0001;

    internal const int BmapAlloc = 0x0001;
    internal const int BmapSet = 0x0002;
    internal const int BmapUninit = 0x0004;
    internal const int BmapZero = 0x0008;
    internal const int BmapRetUninit = 0x0001;

    private static ushort ReadU16(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset, 2));

    private static uint ReadU32(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4));

    private static void WriteU16(byte[] buffer, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), value);

    private static void WriteU32(byte[] buffer, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), value);

    private static long ReadIndexPhysical(byte[] buffer, int offset) => (long)ReadU32(buffer, offset + 4) | ((long)ReadU16(buffer, offset + 8) << 32);

    private static uint ReadIndexLogical(byte[] buffer, int offset) => ReadU32(buffer, offset);

    private static void ReadFractionalExtent(byte[] buffer, int offset, out long physical, out long logical, out int length, out bool uninitialized)
    {
        logical = ReadU32(buffer, offset);
        var rawLength = ReadU16(buffer, offset + 4);
        physical = (long)ReadU32(buffer, offset + 8) | ((long)ReadU16(buffer, offset + 6) << 32);
        if (rawLength > InitMaxLen)
        {
            length = rawLength - InitMaxLen;
            uninitialized = true;
        }
        else
        {
            length = rawLength;
            uninitialized = false;
        }
    }

    internal static bool VerifyHeader(ReadOnlySpan<byte> buffer, int offset, int size)
    {
        if (size < HeaderSize || buffer.Length < offset + size)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset, 2)) != Magic)
        {
            return false;
        }

        var entries = BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset + 2, 2));
        var max = BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset + 4, 2));
        if (entries > max)
        {
            return false;
        }

        var ehMax = (size - HeaderSize) / EntrySize;
        return max <= ehMax && max >= ehMax - 2;
    }

    private static uint ComputeBlockChecksum(Ext4PlannerFileSystem fs, uint ino, uint generation, byte[] block, int length)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, ino);
        var crc = Crc32c.Compute(word, fs.CsumSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        return Crc32c.Compute(block.AsSpan(0, length), crc);
    }

    private static bool VerifyBlockChecksum(Ext4PlannerFileSystem fs, uint ino, uint generation, byte[] block)
    {
        if (!fs.MetadataCsum)
        {
            return true;
        }

        var max = ReadU16(block, 4);
        var tail = HeaderSize + (max * EntrySize);
        if (tail + 4 > block.Length)
        {
            return false;
        }

        return ReadU32(block, tail) == ComputeBlockChecksum(fs, ino, generation, block, tail);
    }

    private static void SetBlockChecksum(Ext4PlannerFileSystem fs, uint ino, uint generation, byte[] block)
    {
        if (!fs.MetadataCsum)
        {
            return;
        }

        var max = ReadU16(block, 4);
        var tail = HeaderSize + (max * EntrySize);
        WriteU32(block, tail, ComputeBlockChecksum(fs, ino, generation, block, tail));
    }

    private static Ext4PlannerExtentStatus OpenCore(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode, out Ext4PlannerExtentHandle handle)
    {
        handle = null!;
        var allZero = true;
        foreach (var value in inode.IBlock)
        {
            if (value != 0)
            {
                allZero = false;
                break;
            }
        }

        if (allZero)
        {
            WriteU16(inode.IBlock, 0, Magic);
            WriteU16(inode.IBlock, 2, 0);
            WriteU16(inode.IBlock, 4, (ushort)((inode.IBlock.Length - HeaderSize) / EntrySize));
            WriteU16(inode.IBlock, 6, 0);
            WriteU32(inode.IBlock, 8, 0);
            inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
        }

        if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) == 0)
        {
            return Ext4PlannerExtentStatus.InodeNotExtent;
        }

        if (!VerifyHeader(inode.IBlock, 0, inode.IBlock.Length))
        {
            return Ext4PlannerExtentStatus.BadHeader;
        }

        handle = new Ext4PlannerExtentHandle
        {
            Fs = fs,
            InodeNumber = ino,
            Inode = inode,
            MaxDepth = ReadU16(inode.IBlock, 6),
            Type = ReadU16(inode.IBlock, 0),
            Level = 0,
        };
        handle.MaxPaths = handle.MaxDepth + 1;
        handle.Paths = new Ext4PlannerExtentPath[handle.MaxPaths];
        for (var index = 0; index < handle.Paths.Length; index++)
        {
            handle.Paths[index] = new Ext4PlannerExtentPath();
        }

        var root = handle.Paths[0];
        root.Buffer = inode.IBlock;
        root.Left = root.Entries = ReadU16(inode.IBlock, 2);
        root.MaxEntries = ReadU16(inode.IBlock, 4);
        root.Current = -1;
        root.EndBlock = (inode.Size + fs.BlockSize - 1) >> fs.BlockSizeBits;
        root.Block = 0;
        root.VisitNum = 1;
        return Ext4PlannerExtentStatus.Ok;
    }

    internal static Ext4PlannerExtentStatus Open(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode? inode, out Ext4PlannerExtentHandle handle)
    {
        if (inode is null)
        {
            if (ino == 0 || ino > fs.InodesCount)
            {
                handle = null!;
                return Ext4PlannerExtentStatus.InodeNotExtent;
            }

            inode = fs.ReadInode(ino);
        }

        return OpenCore(fs, ino, inode, out handle);
    }

    internal static Ext4PlannerExtentStatus Get(Ext4PlannerExtentHandle handle, int flags, out Ext4PlannerExtent extent)
    {
        extent = default;
        if (handle.Paths.Length == 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        var originalOp = flags & 0x0F;
        var op = originalOp;
        var failedChecksum = false;
        while (true)
        {
            var path = handle.Paths[handle.Level];
            if (originalOp == OpNext || originalOp == OpNextLeaf)
            {
                if (handle.Level < handle.MaxDepth)
                {
                    if (path.VisitNum == 0)
                    {
                        path.VisitNum++;
                        op = OpDown;
                    }
                    else if (path.Left > 0)
                    {
                        op = OpNextSib;
                    }
                    else if (handle.Level > 0)
                    {
                        op = OpUp;
                    }
                    else
                    {
                        return Ext4PlannerExtentStatus.NoNext;
                    }
                }
                else
                {
                    if (path.Left > 0)
                    {
                        op = OpNextSib;
                    }
                    else if (handle.Level > 0)
                    {
                        op = OpUp;
                    }
                    else
                    {
                        return Ext4PlannerExtentStatus.NoNext;
                    }
                }
            }

            if (originalOp == OpPrev || originalOp == OpPrevLeaf)
            {
                if (handle.Level < handle.MaxDepth)
                {
                    if (path.VisitNum > 0)
                    {
                        op = OpDownAndLast;
                    }
                    else if (path.Left < path.Entries - 1)
                    {
                        op = OpPrevSib;
                    }
                    else if (handle.Level > 0)
                    {
                        op = OpUp;
                    }
                    else
                    {
                        return Ext4PlannerExtentStatus.NoPrev;
                    }
                }
                else
                {
                    if (path.Left < path.Entries - 1)
                    {
                        op = OpPrevSib;
                    }
                    else if (handle.Level > 0)
                    {
                        op = OpUp;
                    }
                    else
                    {
                        return Ext4PlannerExtentStatus.NoPrev;
                    }
                }
            }

            if (originalOp == OpLastLeaf)
            {
                if (handle.Level < handle.MaxDepth && path.Left == 0)
                {
                    op = OpDown;
                }
                else
                {
                    op = OpLastSib;
                }
            }

            var entryOffset = -1;
            switch (op)
            {
                case OpCurrent:
                    entryOffset = path.Current;
                    break;
                case OpRoot:
                    handle.Level = 0;
                    path = handle.Paths[0];
                    goto case OpFirstSib;
                case OpFirstSib:
                    path.Left = path.Entries;
                    path.Current = -1;
                    goto case OpNextSib;
                case OpNextSib:
                    if (path.Left <= 0)
                    {
                        return Ext4PlannerExtentStatus.NoNext;
                    }

                    entryOffset = path.Current >= 0 ? path.Current + EntrySize : HeaderSize;
                    path.Left--;
                    path.Current = entryOffset;
                    path.VisitNum = 0;
                    break;
                case OpPrevSib:
                    if (path.Current < 0 || path.Left + 1 >= path.Entries)
                    {
                        return Ext4PlannerExtentStatus.NoPrev;
                    }

                    entryOffset = path.Current - EntrySize;
                    path.Current = entryOffset;
                    path.Left++;
                    if (handle.Level < handle.MaxDepth)
                    {
                        path.VisitNum = 1;
                    }
                    break;
                case OpLastSib:
                    entryOffset = HeaderSize + ((path.Entries - 1) * EntrySize);
                    path.Current = entryOffset;
                    path.Left = 0;
                    path.VisitNum = 0;
                    break;
                case OpUp:
                    if (handle.Level <= 0)
                    {
                        return Ext4PlannerExtentStatus.NoUp;
                    }

                    handle.Level--;
                    path = handle.Paths[handle.Level];
                    entryOffset = path.Current;
                    if (originalOp == OpPrev || originalOp == OpPrevLeaf)
                    {
                        path.VisitNum = 0;
                    }
                    break;
                case OpDown:
                case OpDownAndLast:
                    {
                        if (path.Current < 0 || handle.Level >= handle.MaxDepth)
                        {
                            return Ext4PlannerExtentStatus.NoDown;
                        }

                        var parentPath = path;
                        var newPath = handle.Paths[handle.Level + 1];
                        if (newPath.Buffer is null || newPath.Buffer.Length != handle.Fs.BlockSize)
                        {
                            newPath.Buffer = new byte[handle.Fs.BlockSize];
                        }

                        var block = ReadIndexPhysical(parentPath.Buffer, parentPath.Current);
                        for (var l = handle.Level; l > 0; l--)
                        {
                            if (block == handle.Paths[l].Block)
                            {
                                return Ext4PlannerExtentStatus.BadHeader;
                            }
                        }

                        newPath.Block = block;
                        var blockData = handle.Fs.ReadBlock(block);
                        blockData.CopyTo(newPath.Buffer, 0);
                        handle.Level++;
                        if (!VerifyHeader(newPath.Buffer, 0, handle.Fs.BlockSize))
                        {
                            handle.Level--;
                            return Ext4PlannerExtentStatus.BadHeader;
                        }

                        if (handle.Fs.MetadataCsum && !VerifyBlockChecksum(handle.Fs, handle.InodeNumber, handle.Inode.Generation, newPath.Buffer))
                        {
                            failedChecksum = true;
                        }

                        newPath.Left = newPath.Entries = ReadU16(newPath.Buffer, 2);
                        newPath.MaxEntries = ReadU16(newPath.Buffer, 4);
                        if (newPath.Left <= 0)
                        {
                            return Ext4PlannerExtentStatus.NoDown;
                        }

                        if (parentPath.Left > 0)
                        {
                            newPath.EndBlock = ReadU32(parentPath.Buffer, parentPath.Current + EntrySize);
                        }
                        else
                        {
                            newPath.EndBlock = parentPath.EndBlock;
                        }

                        path = newPath;
                        if (op == OpDown)
                        {
                            path.Current = HeaderSize;
                            path.Left = path.Entries - 1;
                            path.VisitNum = 0;
                        }
                        else
                        {
                            path.Current = HeaderSize + ((path.Entries - 1) * EntrySize);
                            path.Left = 0;
                            if (handle.Level < handle.MaxDepth)
                            {
                                path.VisitNum = 1;
                            }
                        }

                        entryOffset = path.Current;
                        break;
                    }
                default:
                    return Ext4PlannerExtentStatus.OpNotSupported;
            }

            if (entryOffset < 0)
            {
                return Ext4PlannerExtentStatus.NoCurrentNode;
            }

            extent.Flags = 0;
            if (handle.Level == handle.MaxDepth)
            {
                ReadFractionalExtent(path.Buffer, entryOffset, out var physical, out var logical, out var length, out var uninitialized);
                extent.PhysicalBlock = physical;
                extent.LogicalBlock = logical;
                extent.Length = length;
                extent.Flags |= FlagLeaf;
                if (uninitialized)
                {
                    extent.Flags |= FlagUninit;
                }
            }
            else
            {
                var physical = ReadIndexPhysical(path.Buffer, entryOffset);
                var logical = ReadIndexLogical(path.Buffer, entryOffset);
                extent.PhysicalBlock = physical;
                extent.LogicalBlock = logical;
                var endBlock = path.Left > 0 ? (long)ReadU32(path.Buffer, entryOffset + EntrySize) : path.EndBlock;
                extent.Length = (int)(endBlock - logical);
            }

            if (path.VisitNum != 0)
            {
                extent.Flags |= FlagSecondVisit;
            }

            if ((originalOp == OpNextLeaf || originalOp == OpPrevLeaf) && handle.Level != handle.MaxDepth)
            {
                continue;
            }

            if (originalOp == OpLastLeaf && (handle.Level != handle.MaxDepth || path.Left != 0))
            {
                continue;
            }

            return failedChecksum ? Ext4PlannerExtentStatus.CsumInvalid : Ext4PlannerExtentStatus.Ok;
        }
    }

    internal static Ext4PlannerExtentStatus Goto2(Ext4PlannerExtentHandle handle, int leafLevel, long block)
    {
        var status = Get(handle, OpRoot, out var extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status == Ext4PlannerExtentStatus.NoNext ? Ext4PlannerExtentStatus.NotFound : status;
        }

        if (leafLevel > handle.MaxDepth)
        {
            return Ext4PlannerExtentStatus.OpNotSupported;
        }

        while (true)
        {
            if (handle.MaxDepth - handle.Level == leafLevel)
            {
                if (block >= extent.LogicalBlock && block < extent.LogicalBlock + extent.Length)
                {
                    return Ext4PlannerExtentStatus.Ok;
                }

                if (block < extent.LogicalBlock)
                {
                    _ = Get(handle, OpPrevSib, out extent);
                    return Ext4PlannerExtentStatus.NotFound;
                }

                status = Get(handle, OpNextSib, out extent);
                if (status == Ext4PlannerExtentStatus.NoNext)
                {
                    return Ext4PlannerExtentStatus.NotFound;
                }

                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    return status;
                }

                continue;
            }

            status = Get(handle, OpNextSib, out extent);
            if (status == Ext4PlannerExtentStatus.NoNext)
            {
                status = Get(handle, OpDown, out extent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    return status;
                }

                continue;
            }

            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            if (block == extent.LogicalBlock)
            {
                status = Get(handle, OpDown, out extent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    return status;
                }

                continue;
            }

            if (block > extent.LogicalBlock)
            {
                continue;
            }

            status = Get(handle, OpPrevSib, out extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            status = Get(handle, OpDown, out extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }
        }
    }

    internal static Ext4PlannerExtentStatus Goto(Ext4PlannerExtentHandle handle, long block) => Goto2(handle, 0, block);

    private static Ext4PlannerExtentStatus UpdatePath(Ext4PlannerExtentHandle handle)
    {
        if (handle.Level == 0)
        {
            handle.Fs.WriteInode(handle.InodeNumber, handle.Inode);
            return Ext4PlannerExtentStatus.Ok;
        }

        var parent = handle.Paths[handle.Level - 1];
        var block = ReadIndexPhysical(parent.Buffer, parent.Current);
        var buffer = handle.Paths[handle.Level].Buffer;
        SetBlockChecksum(handle.Fs, handle.InodeNumber, handle.Inode.Generation, buffer);
        handle.Fs.WriteBlock(block, buffer);
        return Ext4PlannerExtentStatus.Ok;
    }

    internal static Ext4PlannerExtentStatus Replace(Ext4PlannerExtentHandle handle, Ext4PlannerExtent extent)
    {
        var path = handle.Paths[handle.Level];
        if (path.Current < 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        if (handle.Level == handle.MaxDepth)
        {
            if ((extent.Flags & FlagUninit) != 0)
            {
                if (extent.Length > UninitMaxLen)
                {
                    return Ext4PlannerExtentStatus.InvalidLength;
                }

                WriteU16(path.Buffer, path.Current + 4, (ushort)(extent.Length + InitMaxLen));
            }
            else
            {
                if (extent.Length > InitMaxLen)
                {
                    return Ext4PlannerExtentStatus.InvalidLength;
                }

                WriteU16(path.Buffer, path.Current + 4, (ushort)extent.Length);
            }

            WriteU32(path.Buffer, path.Current, (uint)extent.LogicalBlock);
            WriteU32(path.Buffer, path.Current + 8, (uint)extent.PhysicalBlock);
            WriteU16(path.Buffer, path.Current + 6, (ushort)(extent.PhysicalBlock >> 32));
        }
        else
        {
            WriteU32(path.Buffer, path.Current + 4, (uint)extent.PhysicalBlock);
            WriteU16(path.Buffer, path.Current + 8, (ushort)(extent.PhysicalBlock >> 32));
            WriteU32(path.Buffer, path.Current, (uint)extent.LogicalBlock);
            WriteU16(path.Buffer, path.Current + 10, 0);
        }

        _ = UpdatePath(handle);
        return Ext4PlannerExtentStatus.Ok;
    }

    private static bool IsSplittingAtEof(Ext4PlannerExtentHandle handle, Ext4PlannerExtentPath path)
    {
        if (handle.Level == 0)
        {
            return false;
        }

        for (var index = handle.Level; index >= 0; index--)
        {
            if (handle.Paths[index].Left != 0)
            {
                return false;
            }
        }

        return true;
    }

    internal static long AllocateBlock(Ext4PlannerFileSystem fs, long goal)
    {
        var block = fs.NewBlock2(goal);
        fs.ZeroBlocks(block, 1);
        fs.BlockAllocStats(block, 1);
        return block;
    }

    private static Ext4PlannerExtentStatus NodeSplit(Ext4PlannerExtentHandle handle, bool expandAllowed)
    {
        var status = Get(handle, OpCurrent, out var extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        var originalHeight = handle.MaxDepth - handle.Level;
        var originalLblk = extent.LogicalBlock;
        var path = handle.Paths[handle.Level];
        var header = path.Buffer;
        long goalBlock;
        if (handle.Level == handle.MaxDepth)
        {
            var first = HeaderSize;
            ReadFractionalExtent(header, first, out var firstPhysical, out _, out _, out _);
            goalBlock = firstPhysical;
        }
        else
        {
            goalBlock = ReadIndexPhysical(header, HeaderSize);
        }

        var clusterBits = (int)handle.Fs.SuperBlock.LogClusterSize - (int)handle.Fs.SuperBlock.LogBlockSize;
        var clusterRatio = 1L << Math.Max(0, clusterBits);
        var clusterMask = clusterBits > 0 ? clusterRatio - 1 : 0;
        goalBlock -= clusterRatio;
        goalBlock &= ~clusterMask;

        if (handle.Level != 0 && handle.Paths[handle.Level - 1].Entries >= handle.Paths[handle.Level - 1].MaxEntries)
        {
            status = Get(handle, OpUp, out extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            status = NodeSplit(handle, expandAllowed);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            status = Goto2(handle, originalHeight, originalLblk);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }
        }

        path = handle.Paths[handle.Level];
        if (path.Current < 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        var noBalance = expandAllowed && IsSplittingAtEof(handle, path);
        header = path.Buffer;
        int toCopy;
        var newRoot = false;
        if (handle.Level == 0)
        {
            newRoot = true;
            toCopy = ReadU16(header, 2);
        }
        else
        {
            toCopy = noBalance ? 1 : ReadU16(header, 2) / 2;
        }

        if (toCopy == 0 && !noBalance)
        {
            return Ext4PlannerExtentStatus.CantSplit;
        }

        var blockBuffer = new byte[handle.Fs.BlockSize];
        if (goalBlock == 0)
        {
            goalBlock = FindInodeGoal(handle.Fs, handle.InodeNumber, handle.Inode, 0);
        }

        var newBlock = AllocateBlock(handle.Fs, goalBlock);
        WriteU16(blockBuffer, 0, Magic);
        WriteU16(blockBuffer, 2, (ushort)toCopy);
        WriteU16(blockBuffer, 4, (ushort)((handle.Fs.BlockSize - HeaderSize) / EntrySize));
        WriteU16(blockBuffer, 6, ReadU16(header, 6));
        WriteU32(blockBuffer, 8, ReadU32(header, 8));
        var totalEntries = ReadU16(header, 2);
        Array.Copy(header, HeaderSize + ((totalEntries - toCopy) * EntrySize), blockBuffer, HeaderSize, toCopy * EntrySize);
        var newNodeStart = ReadIndexLogical(blockBuffer, HeaderSize);
        SetBlockChecksum(handle.Fs, handle.InodeNumber, handle.Inode.Generation, blockBuffer);
        handle.Fs.WriteBlock(newBlock, blockBuffer);

        if (handle.Level == 0)
        {
            var oldPaths = handle.Paths;
            var newPaths = new Ext4PlannerExtentPath[oldPaths.Length + 1];
            Array.Copy(oldPaths, newPaths, oldPaths.Length);
            newPaths[^1] = new Ext4PlannerExtentPath();
            handle.Paths = newPaths;
            path = handle.Paths[0];
            path.Entries = 1;
            path.Left = path.MaxEntries - 1;
            handle.MaxDepth++;
            handle.MaxPaths++;
            WriteU16(header, 6, (ushort)handle.MaxDepth);
        }
        else
        {
            path.Entries -= toCopy;
            path.Left -= toCopy;
        }

        WriteU16(header, 2, (ushort)path.Entries);
        status = UpdatePath(handle);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        if (newRoot)
        {
            status = Get(handle, OpFirstSib, out extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            extent.LogicalBlock = newNodeStart;
            extent.PhysicalBlock = newBlock;
            extent.Length = (int)(handle.Paths[0].EndBlock - extent.LogicalBlock);
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }
        }
        else
        {
            status = Get(handle, OpUp, out extent);
            var newLength = newNodeStart - extent.LogicalBlock;
            extent.Length -= (int)newLength;
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            extent.LogicalBlock = newNodeStart;
            extent.PhysicalBlock = newBlock;
            extent.Length = (int)newLength;
            status = Insert(handle, InsertAfter, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }
        }

        status = Goto2(handle, originalHeight, originalLblk);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        handle.Fs.IblkAddBlocks(handle.Inode, 1);
        handle.Fs.WriteInode(handle.InodeNumber, handle.Inode);
        return Ext4PlannerExtentStatus.Ok;
    }

    internal static Ext4PlannerExtentStatus Insert(Ext4PlannerExtentHandle handle, int flags, Ext4PlannerExtent extent)
    {
        if (handle.Paths.Length == 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        var path = handle.Paths[handle.Level];
        if (path.Entries >= path.MaxEntries)
        {
            if ((flags & InsertNoSplit) != 0)
            {
                return Ext4PlannerExtentStatus.CantInsert;
            }

            var status = NodeSplit(handle, true);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            path = handle.Paths[handle.Level];
        }

        var buffer = path.Buffer;
        int entryOffset;
        if (path.Current >= 0)
        {
            entryOffset = path.Current;
            if ((flags & InsertAfter) != 0)
            {
                entryOffset += EntrySize;
                path.Left--;
            }
        }
        else
        {
            entryOffset = HeaderSize;
            path.Left = -1;
        }

        path.Current = entryOffset;
        if (path.Left >= 0)
        {
            Array.Copy(buffer, entryOffset, buffer, entryOffset + EntrySize, (path.Left + 1) * EntrySize);
        }

        path.Left++;
        path.Entries++;
        WriteU16(buffer, 2, (ushort)path.Entries);
        var result = Replace(handle, extent);
        if (result != Ext4PlannerExtentStatus.Ok)
        {
            _ = Delete(handle, 0);
            return result;
        }

        result = UpdatePath(handle);
        if (result != Ext4PlannerExtentStatus.Ok)
        {
            _ = Delete(handle, 0);
            return result;
        }

        return Ext4PlannerExtentStatus.Ok;
    }

    internal static Ext4PlannerExtentStatus Delete(Ext4PlannerExtentHandle handle, int flags)
    {
        if (handle.Paths.Length == 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        var path = handle.Paths[handle.Level];
        if (path.Current < 0)
        {
            return Ext4PlannerExtentStatus.NoCurrentNode;
        }

        if (path.Left < 0)
        {
            return Ext4PlannerExtentStatus.LeafBad;
        }

        var current = path.Current;
        if (path.Left != 0)
        {
            Array.Copy(path.Buffer, current + EntrySize, path.Buffer, current, path.Left * EntrySize);
            path.Left--;
        }
        else
        {
            current -= EntrySize;
            path.Current = current;
        }

        path.Entries--;
        if (path.Entries == 0)
        {
            path.Current = -1;
        }

        if (path.Entries == 0 && handle.Level != 0)
        {
            if ((flags & DeleteKeepEmpty) == 0)
            {
                var status = Get(handle, OpUp, out var extent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    return status;
                }

                _ = Delete(handle, flags);
                handle.Inode.Blocks -= (uint)((long)handle.Fs.BlockSize * 1 / 512);
                handle.Fs.WriteInode(handle.InodeNumber, handle.Inode);
                handle.Fs.BlockAllocStats(extent.PhysicalBlock, -1);
            }
        }
        else
        {
            WriteU16(path.Buffer, 2, (ushort)path.Entries);
            if (path.Entries == 0 && handle.Level == 0)
            {
                WriteU16(path.Buffer, 6, 0);
                handle.MaxDepth = 0;
            }

            _ = UpdatePath(handle);
        }

        return Ext4PlannerExtentStatus.Ok;
    }

    internal static Ext4PlannerExtentStatus FixParents(Ext4PlannerExtentHandle handle)
    {
        var status = Get(handle, OpCurrent, out var extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        var start = extent.LogicalBlock;
        var originalHeight = handle.MaxDepth - handle.Level;
        while (handle.Level > 0 && handle.Paths[handle.Level].Left == handle.Paths[handle.Level].Entries - 1)
        {
            status = Get(handle, OpUp, out extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            if (extent.LogicalBlock == start)
            {
                break;
            }

            extent.Length += (int)(extent.LogicalBlock - start);
            extent.LogicalBlock = start;
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                return status;
            }

            _ = UpdatePath(handle);
        }

        return Goto2(handle, originalHeight, start);
    }

    internal static Ext4PlannerExtentStatus SetBmap(Ext4PlannerExtentHandle handle, long logical, long physical, int flags)
    {
        var mapped = true;
        var newUninit = (flags & SetBmapUninit) != 0 ? 1 : 0;
        var maxLength = newUninit != 0 ? UninitMaxLen : InitMaxLen;
        var newExtent = new Ext4PlannerExtent();
        if (physical != 0)
        {
            newExtent.LogicalBlock = logical;
            newExtent.PhysicalBlock = physical;
            newExtent.Length = 1;
            newExtent.Flags = FlagLeaf | (newUninit != 0 ? FlagUninit : 0);
        }

        var status = Ext4PlannerExtentStatus.Ok;
        var path = handle.Paths[handle.Level];
        if (handle.MaxDepth == 0 && path.Entries == 0)
        {
            return Insert(handle, 0, newExtent);
        }

        var extent = new Ext4PlannerExtent();
        status = Get(handle, OpCurrent, out extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            if (status != Ext4PlannerExtentStatus.NoCurrentNode)
            {
                return status;
            }

            extent = default;
        }

        var originalHeight = handle.MaxDepth - handle.Level;
        var originalLblk = extent.LogicalBlock;
        status = Goto(handle, logical);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            if (status == Ext4PlannerExtentStatus.NotFound)
            {
                status = Ext4PlannerExtentStatus.Ok;
                mapped = false;
                if (physical == 0)
                {
                    goto done;
                }
            }
            else
            {
                goto done;
            }
        }

        status = Get(handle, OpCurrent, out extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            goto done;
        }

        var extentUninit = (extent.Flags & FlagUninit) != 0 ? 1 : 0;
        var hasNext = false;
        var nextUninit = 0;
        var nextExtent = new Ext4PlannerExtent();
        status = Get(handle, OpNextLeaf, out nextExtent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            if (status != Ext4PlannerExtentStatus.NoNext)
            {
                goto done;
            }
        }
        else
        {
            hasNext = true;
            if ((nextExtent.Flags & FlagUninit) != 0)
            {
                nextUninit = 1;
            }
        }

        status = Goto(handle, logical);
        if (status != Ext4PlannerExtentStatus.Ok && status != Ext4PlannerExtentStatus.NotFound)
        {
            goto done;
        }

        var hasPrev = false;
        var prevUninit = 0;
        var prevExtent = new Ext4PlannerExtent();
        status = Get(handle, OpPrevLeaf, out prevExtent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            if (status != Ext4PlannerExtentStatus.NoPrev)
            {
                goto done;
            }
        }
        else
        {
            hasPrev = true;
            if ((prevExtent.Flags & FlagUninit) != 0)
            {
                prevUninit = 1;
            }
        }

        status = Goto(handle, logical);
        if (status != Ext4PlannerExtentStatus.Ok && status != Ext4PlannerExtentStatus.NotFound)
        {
            goto done;
        }

        if (mapped && newUninit == extentUninit && extent.PhysicalBlock + (logical - extent.LogicalBlock) == physical)
        {
            goto done;
        }

        if (!mapped)
        {
            if (logical == extent.LogicalBlock + extent.Length && physical == extent.PhysicalBlock + extent.Length &&
                newUninit == extentUninit && extent.Length < maxLength - 1)
            {
                extent.Length++;
                status = Replace(handle, extent);
            }
            else if (logical == extent.LogicalBlock - 1 && physical == extent.PhysicalBlock - 1 &&
                     newUninit == extentUninit && extent.Length < maxLength - 1)
            {
                extent.Length++;
                extent.LogicalBlock--;
                extent.PhysicalBlock--;
                status = Replace(handle, extent);
            }
            else if (hasNext && logical == nextExtent.LogicalBlock - 1 && physical == nextExtent.PhysicalBlock - 1 &&
                     newUninit == nextUninit && nextExtent.Length < maxLength - 1)
            {
                status = Get(handle, OpNextLeaf, out nextExtent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                nextExtent.Length++;
                nextExtent.LogicalBlock--;
                nextExtent.PhysicalBlock--;
                status = Replace(handle, nextExtent);
            }
            else if (logical < extent.LogicalBlock)
            {
                status = Insert(handle, 0, newExtent);
            }
            else
            {
                status = Insert(handle, InsertAfter, newExtent);
            }

            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }

            status = FixParents(handle);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }
        }
        else if (logical == extent.LogicalBlock && extent.Length == 1)
        {
            if (physical != 0)
            {
                status = Replace(handle, newExtent);
            }
            else
            {
                status = Delete(handle, 0);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                var parentStatus = FixParents(handle);
                if (parentStatus != Ext4PlannerExtentStatus.NoCurrentNode)
                {
                    status = parentStatus;
                }
            }

            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }
        }
        else if (logical == extent.LogicalBlock + extent.Length - 1)
        {
            if (physical != 0)
            {
                if (hasNext && logical == nextExtent.LogicalBlock - 1 && physical == nextExtent.PhysicalBlock - 1 &&
                    newUninit == nextUninit && nextExtent.Length < maxLength - 1)
                {
                    status = Get(handle, OpNextLeaf, out nextExtent);
                    if (status != Ext4PlannerExtentStatus.Ok)
                    {
                        goto done;
                    }

                    nextExtent.Length++;
                    nextExtent.LogicalBlock--;
                    nextExtent.PhysicalBlock--;
                    status = Replace(handle, nextExtent);
                    if (status != Ext4PlannerExtentStatus.Ok)
                    {
                        goto done;
                    }
                }
                else
                {
                    status = Insert(handle, InsertAfter, newExtent);
                    if (status != Ext4PlannerExtentStatus.Ok)
                    {
                        goto done;
                    }
                }

                status = FixParents(handle);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                status = Goto(handle, logical);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                status = Get(handle, OpCurrent, out extent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }
            }

            extent.Length--;
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }
        }
        else if (logical == extent.LogicalBlock)
        {
            if (physical != 0)
            {
                if (hasPrev && logical == prevExtent.LogicalBlock + prevExtent.Length &&
                    physical == prevExtent.PhysicalBlock + prevExtent.Length && newUninit == prevUninit &&
                    prevExtent.Length < maxLength - 1)
                {
                    status = Get(handle, OpPrevLeaf, out prevExtent);
                    if (status != Ext4PlannerExtentStatus.Ok)
                    {
                        goto done;
                    }

                    prevExtent.Length++;
                    status = Replace(handle, prevExtent);
                }
                else
                {
                    status = Insert(handle, 0, newExtent);
                }

                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                status = FixParents(handle);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }

                status = Get(handle, OpNextLeaf, out extent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    goto done;
                }
            }

            extent.PhysicalBlock++;
            extent.LogicalBlock++;
            extent.Length--;
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }

            status = FixParents(handle);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }
        }
        else
        {
            var saveLength = extent.Length;
            var saveLblk = extent.LogicalBlock;
            var saveExtent = extent;
            extent.Length = (int)(logical - extent.LogicalBlock);
            status = Replace(handle, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goto done;
            }

            if (physical != 0)
            {
                status = Insert(handle, InsertAfter, newExtent);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    if (Goto(handle, saveLblk) == Ext4PlannerExtentStatus.Ok)
                    {
                        _ = Replace(handle, saveExtent);
                    }

                    goto done;
                }
            }

            extent.PhysicalBlock += extent.Length + 1;
            extent.LogicalBlock += extent.Length + 1;
            extent.Length = saveLength - extent.Length - 1;
            status = Insert(handle, InsertAfter, extent);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                if (physical != 0 && Goto(handle, newExtent.LogicalBlock) == Ext4PlannerExtentStatus.Ok)
                {
                    _ = Delete(handle, 0);
                }

                if (Goto(handle, saveLblk) == Ext4PlannerExtentStatus.Ok)
                {
                    _ = Replace(handle, saveExtent);
                }

                goto done;
            }
        }

    done:
        if (originalHeight > handle.MaxDepth)
        {
            originalHeight = handle.MaxDepth;
        }

        _ = Goto2(handle, originalHeight, originalLblk);
        return status;
    }

    private static Ext4PlannerExtentStatus ExtentBmap(
        Ext4PlannerExtentHandle handle,
        int bmapFlags,
        long block,
        ref int retFlags,
        ref int blocksAlloc,
        ref long physBlk)
    {
        var fs = handle.Fs;
        var ino = handle.InodeNumber;
        var inode = handle.Inode;
        var setFlags = (bmapFlags & BmapUninit) != 0 ? SetBmapUninit : 0;
        if ((bmapFlags & BmapSet) != 0)
        {
            return SetBmap(handle, block, physBlk, setFlags);
        }

        var status = Goto(handle, block);
        var extent = new Ext4PlannerExtent();
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            if (status == Ext4PlannerExtentStatus.NotFound)
            {
                extent.LogicalBlock = block;
                goto gotBlock;
            }

            return status;
        }

        status = Get(handle, OpCurrent, out extent);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        var offset = block - extent.LogicalBlock;
        if (block >= extent.LogicalBlock && offset <= extent.Length)
        {
            physBlk = extent.PhysicalBlock + offset;
            if ((extent.Flags & FlagUninit) != 0)
            {
                retFlags |= BmapRetUninit;
            }
        }

    gotBlock:
        if (physBlk == 0 && (bmapFlags & BmapAlloc) != 0)
        {
            var goal = 0L;
            var recursiveAlloc = 0;
            var recursiveFlags = 0;
            status = ExtentBmap(handle, 0, block - 1, ref recursiveFlags, ref recursiveAlloc, ref goal);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                goal = FindInodeGoal(fs, ino, inode, block);
            }

            var allocated = AllocateBlock(fs, goal);
            var clusterBits = (int)fs.SuperBlock.LogClusterSize - (int)fs.SuperBlock.LogBlockSize;
            if (clusterBits > 0)
            {
                var clusterRatio = 1L << clusterBits;
                allocated &= ~(clusterRatio - 1);
                allocated += (clusterRatio - 1) & block;
            }

            status = SetBmap(handle, block, allocated, setFlags);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                fs.BlockAllocStats(allocated, -1);
                return status;
            }

            var reloaded = fs.ReadInode(ino);
            inode.CopyFrom(reloaded);
            blocksAlloc++;
            physBlk = allocated;
        }

        return Ext4PlannerExtentStatus.Ok;
    }

    internal static int FileBlockOffsetTooBig(Ext4PlannerInode inode, long offset)
    {
        if (offset >= (1L << 32) - 1)
        {
            return 1;
        }

        return (inode.Flags & Ext4PlannerConstants.ExtentsFlag) != 0 ? 0 : 1;
    }

    /// <summary>Extent block mapping including block allocation and inode block accounting. <para>extent 块映射，含块分配与 inode 块计数。</para></summary>
    internal static Ext4PlannerExtentStatus Bmap(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode, int bmapFlags, long block, out int retFlags, ref long physBlk)
    {
        retFlags = 0;
        if ((bmapFlags & BmapSet) == 0)
        {
            physBlk = 0;
        }

        if (FileBlockOffsetTooBig(inode, block) != 0)
        {
            return Ext4PlannerExtentStatus.FileTooBig;
        }

        if ((inode.Flags & Ext4PlannerConstants.InlineDataFlag) != 0)
        {
            return Ext4PlannerExtentStatus.InlineDataNoBlock;
        }

        if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) == 0)
        {
            return Ext4PlannerExtentStatus.InodeNotExtent;
        }

        var status = Open(fs, ino, inode, out var handle);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            return status;
        }

        var blocksAlloc = 0;
        status = ExtentBmap(handle, bmapFlags, block, ref retFlags, ref blocksAlloc, ref physBlk);
        if (status == Ext4PlannerExtentStatus.Ok && (physBlk != 0) && (bmapFlags & BmapZero) != 0)
        {
            fs.ZeroBlocks(physBlk, 1);
        }

        if (status == Ext4PlannerExtentStatus.Ok && blocksAlloc != 0)
        {
            fs.IblkAddBlocks(inode, blocksAlloc);
            fs.WriteInode(ino, inode);
        }

        return status;
    }

    /// <summary>Finds the preferred physical block near an inode's existing mapping or group. <para>查找靠近 inode 既有映射或所在块组的优先物理块。</para></summary>
    internal static long FindInodeGoal(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode? inode, long lblk)
    {
        var noBlocks = false;
        if (inode is null || IsFastSymlink(inode) || (inode.Flags & Ext4PlannerConstants.InlineDataFlag) != 0)
        {
            noBlocks = true;
        }
        else if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) != 0)
        {
            var status = Open(fs, ino, inode, out var handle);
            if (status == Ext4PlannerExtentStatus.Ok)
            {
                status = Goto2(handle, 0, lblk);
                if (status == Ext4PlannerExtentStatus.Ok && Get(handle, OpCurrent, out var extent) == Ext4PlannerExtentStatus.Ok)
                {
                    return extent.PhysicalBlock + (lblk - extent.LogicalBlock);
                }
            }

            noBlocks = true;
        }
        else if (inode.GetBlockPointer(0) != 0)
        {
            return inode.GetBlockPointer(0);
        }
        else
        {
            noBlocks = true;
        }

        if (!noBlocks)
        {
            return inode!.GetBlockPointer(0);
        }

        var group = fs.GroupOfInode(ino);
        if (fs.LogGroupsPerFlex != 0)
        {
            group &= ~((1 << fs.LogGroupsPerFlex) - 1);
        }

        return fs.GroupFirstBlock(group);
    }

    internal static bool IsFastSymlink(Ext4PlannerInode inode)
    {
        if ((inode.Mode & 0xF000) != 0xA000)
        {
            return false;
        }

        return inode.Size != 0 && inode.Size < 60;
    }

    /// <summary>Maps one logical block of an inode through its extent tree. <para>通过 extent 树映射 inode 的一个逻辑块。</para></summary>
    internal static bool TryMapBlock(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode, long logical, out long physical, out bool uninitialized)
    {
        physical = 0;
        uninitialized = false;
        if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) == 0)
        {
            return false;
        }

        if (Open(fs, ino, inode, out var handle) != Ext4PlannerExtentStatus.Ok)
        {
            return false;
        }

        if (Goto(handle, logical) != Ext4PlannerExtentStatus.Ok)
        {
            return false;
        }

        if (Get(handle, OpCurrent, out var extent) != Ext4PlannerExtentStatus.Ok)
        {
            return false;
        }

        var offset = logical - extent.LogicalBlock;
        if (offset < 0 || offset >= extent.Length)
        {
            return false;
        }

        physical = extent.PhysicalBlock + offset;
        uninitialized = (extent.Flags & FlagUninit) != 0;
        return true;
    }
}

/// <summary>File write path over the extent block map. <para>基于 extent 块映射的文件写入路径。</para></summary>
internal sealed class Ext4PlannerFileHandle
{
    private readonly Ext4PlannerFileSystem _fs;
    private readonly uint _ino;
    private readonly Ext4PlannerInode _inode;
    private readonly byte[] _buffer;
    private long _position;
    private long _blockNumber;
    private long _physicalBlock;
    private bool _bufferValid;
    private bool _bufferDirty;

    private Ext4PlannerFileHandle(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode)
    {
        _fs = fs;
        _ino = ino;
        _inode = inode;
        _buffer = new byte[fs.BlockSize];
    }

    internal Ext4PlannerInode Inode => _inode;

    /// <summary>Opens an inode for writing. <para>打开 inode 以写入。</para></summary>
    internal static Ext4PlannerFileHandle Open(Ext4PlannerFileSystem fs, uint ino)
    {
        if (fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("Inline data files are not supported by the ext4 planner.");
        }

        var inode = fs.ReadInode(ino);
        return new Ext4PlannerFileHandle(fs, ino, inode);
    }

    /// <summary>Sets the next write position. <para>设置下一次写入位置。</para></summary>
    internal void Seek(long position)
    {
        _position = position;
    }

    private void Flush()
    {
        if (!_bufferValid || !_bufferDirty)
        {
            return;
        }

        if (_physicalBlock != 0 && (_inode.Flags & Ext4PlannerConstants.ExtentsFlag) != 0)
        {
            var check = 0L;
            var flags = 0;
            var status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, 0, _blockNumber, out flags, ref check);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                throw new InvalidOperationException($"Failed to map file block while flushing inode {_ino}.");
            }

            if ((flags & Ext4PlannerExtentTree.BmapRetUninit) != 0)
            {
                var physical = _physicalBlock;
                status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, Ext4PlannerExtentTree.BmapSet, _blockNumber, out _, ref physical);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    throw new InvalidOperationException($"Failed to initialize uninitialized extent for inode {_ino}.");
                }

                _physicalBlock = physical;
            }
        }

        if (_physicalBlock == 0)
        {
            var physical = 0L;
            var status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, Ext4PlannerExtentTree.BmapAlloc, _blockNumber, out _, ref physical);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                throw new InvalidOperationException($"Failed to allocate file block for inode {_ino}.");
            }

            _physicalBlock = physical;
        }

        _fs.WriteBlock(_physicalBlock, _buffer);
        _bufferDirty = false;
    }

    private void SyncBufferPosition()
    {
        var block = _position / _fs.BlockSize;
        if (block != _blockNumber)
        {
            Flush();
            _bufferValid = false;
        }

        _blockNumber = block;
    }

    private void LoadBuffer(bool dontFill)
    {
        if (_bufferValid)
        {
            return;
        }

        var physical = 0L;
        var flags = 0;
        var status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, 0, _blockNumber, out flags, ref physical);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new InvalidOperationException($"Failed to map file block {_blockNumber} of inode {_ino}.");
        }

        _physicalBlock = physical;
        if (!dontFill)
        {
            if (physical != 0 && (flags & Ext4PlannerExtentTree.BmapRetUninit) == 0)
            {
                _fs.ReadBlockInto(physical, _buffer);
            }
            else
            {
                Array.Clear(_buffer);
            }
        }

        _bufferValid = true;
    }

    /// <summary>Writes bytes at the current position. <para>在当前偏移写入字节。</para></summary>
    internal void Write(ReadOnlySpan<byte> data)
    {
        var blockSize = _fs.BlockSize;
        var offset = 0;
        var remaining = data.Length;
        var count = 0;
        while (remaining > 0)
        {
            SyncBufferPosition();
            var start = (int)(_position % blockSize);
            var chunk = Math.Min(blockSize - start, remaining);
            LoadBuffer(chunk == blockSize);
            _bufferDirty = true;
            data.Slice(offset, chunk).CopyTo(_buffer.AsSpan(start, chunk));
            if (_physicalBlock == 0)
            {
                var physical = 0L;
                var status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, Ext4PlannerExtentTree.BmapAlloc, _blockNumber, out _, ref physical);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    throw new InvalidOperationException($"Failed to allocate block {_blockNumber} for inode {_ino}.");
                }

                _physicalBlock = physical;
            }

            _position += chunk;
            offset += chunk;
            count += chunk;
            remaining -= chunk;
        }

        if (count != 0 && _inode.Size < _position)
        {
            SetSize(_position);
        }
    }

    private void SetSize(long size)
    {
        var blockSize = _fs.BlockSize;
        if (size != 0 && Ext4PlannerExtentTree.FileBlockOffsetTooBig(_inode, (size - 1) / blockSize) != 0)
        {
            throw new InvalidOperationException("File is too large for the ext4 block map.");
        }

        var truncateBlock = (size + blockSize - 1) >> _fs.BlockSizeBits;
        var oldSize = _inode.Size;
        var oldTruncate = (oldSize + blockSize - 1) >> _fs.BlockSizeBits;
        _fs.InodeSizeSet(_inode, size);
        _fs.WriteInode(_ino, _inode);
        ZeroPastOffset(size);
        if (truncateBlock < oldTruncate)
        {
            throw new FileSystemUnsupportedFeatureException("Shrinking a file through the ext4 planner file writer is not supported.");
        }
    }

    private void ZeroPastOffset(long offset)
    {
        var blockSize = _fs.BlockSize;
        var within = (int)(offset % blockSize);
        if (within == 0)
        {
            return;
        }

        SyncBufferPosition();
        var physical = 0L;
        var flags = 0;
        var status = Ext4PlannerExtentTree.Bmap(_fs, _ino, _inode, 0, offset / blockSize, out flags, ref physical);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new InvalidOperationException($"Failed to map the last file block of inode {_ino}.");
        }

        if (physical == 0 || (flags & Ext4PlannerExtentTree.BmapRetUninit) != 0)
        {
            return;
        }

        var block = _fs.ReadBlock(physical);
        Array.Clear(block, within, blockSize - within);
        _fs.WriteBlock(physical, block);
    }

    /// <summary>Flushes dirty data and releases the handle. <para>刷新脏数据并释放句柄。</para></summary>
    internal void Close()
    {
        Flush();
    }
}