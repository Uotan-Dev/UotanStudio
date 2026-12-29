using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Planner;

internal sealed class Ext4PlannerFileSystem
{
    internal const int FlagRw = 0x01;
    internal const int FlagChanged = 0x02;
    internal const int FlagDirty = 0x04;
    internal const int FlagIbDirty = 0x10;
    internal const int FlagBbDirty = 0x20;
    internal const int FlagSuperOnly = 0x800;
    internal const int FlagMasterSbOnly = 0x200;

    private readonly Dictionary<long, byte[]> blockStore = new();
    private readonly Ext4PlannerBitmap blockMap;
    private readonly Ext4PlannerBitmap inodeMap;
    private Ext4PlannerIoStats ioStats;
    private readonly uint[] inodeCacheIno = new uint[4];
    private readonly byte[][] inodeCacheBytes;
    private int inodeCacheLast = -1;
    private byte[] inodeCacheBuffer;
    private long inodeCacheBufferBlock = -1;
    private bool closed;
    private int fsFlags;

    internal Ext4PlannerFileSystem(Ext4PlannerSuperBlock superBlock, Ext4PlannerGroupDescriptor[] groupDescriptors, int inodeBlocksPerGroup, int inodeSize, int descSize, int descBlocks, uint firstIno, uint csumSeed, long now)
    {
        SuperBlock = superBlock;
        GroupDescriptors = groupDescriptors;
        BlockSize = 1024 << (int)superBlock.LogBlockSize;
        BlockSizeBits = (int)superBlock.LogBlockSize + 10;
        InodeSize = inodeSize;
        inodeCacheBytes = [new byte[inodeSize], new byte[inodeSize], new byte[inodeSize], new byte[inodeSize]];
        DescSize = descSize;
        DescBlocks = descBlocks;
        InodeBlocksPerGroup = inodeBlocksPerGroup;
        FirstIno = firstIno;
        CsumSeed = csumSeed;
        Now = now;
        FirstDataBlock = superBlock.FirstDataBlock;
        BlocksCount = superBlock.BlocksCount;
        InodesCount = superBlock.InodesCount;
        InodesPerGroup = superBlock.InodesPerGroup;
        BlocksPerGroup = superBlock.BlocksPerGroup;
        ClustersPerGroup = (int)superBlock.ClustersPerGroup;
        GroupCount = groupDescriptors.Length;
        Umask = 0x12;
        LogGroupsPerFlex = superBlock.LogGroupsPerFlex;
        var blockStart = FirstDataBlock;
        var blockRealEnd = ((long)ClustersPerGroup * GroupCount) - 1 + blockStart;
        blockMap = new Ext4PlannerBitmap(blockStart, BlocksCount - 1, blockRealEnd);
        var inodeRealEnd = (long)InodesPerGroup * GroupCount;
        inodeMap = new Ext4PlannerBitmap(1, InodesCount, inodeRealEnd);
        ioStats = new Ext4PlannerIoStats(BlockSize);
        inodeCacheBuffer = new byte[BlockSize];
        fsFlags = FlagRw;
    }

    public Ext4PlannerSuperBlock SuperBlock { get; }

    public Ext4PlannerGroupDescriptor[] GroupDescriptors { get; }

    public int BlockSize { get; }

    public int BlockSizeBits { get; }

    public int InodeSize { get; }

    public long BlocksCount { get; }

    public uint FirstDataBlock { get; }

    public uint InodesCount { get; }

    public uint InodesPerGroup { get; }

    public uint FirstIno { get; }

    public int DescSize { get; }

    public int DescBlocks { get; }

    public int InodeBlocksPerGroup { get; }

    public int GroupCount { get; }

    public uint BlocksPerGroup { get; }

    public int ClustersPerGroup { get; }

    public byte LogGroupsPerFlex { get; }

    public uint CsumSeed { get; internal set; }

    public long Now { get; }

    public int Umask { get; set; }

    public ushort WantExtraIsize => SuperBlock.WantExtraIsize;

    public ReadOnlySpan<byte> HashSeed => SuperBlock.HashSeed;

    public long BytesWritten => ioStats.BytesWritten;

    internal long LastCloseBytesWritten { get; private set; }

    internal void RecordZapSector(int nsect) => ioStats.RawWrite(512L * nsect);

    internal Ext4PlannerIoStats IoStats => ioStats;

    public bool HasGroupDescCsum => HasFeature(Ext4PlannerFeature.GdtCsum) || HasFeature(Ext4PlannerFeature.MetadataCsum);

    public bool HasFeature(Ext4PlannerFeature feature)
    {
        var bit = Ext4PlannerConstants.FeatureBit(feature);
        return feature switch
        {
            Ext4PlannerFeature.DirPrealloc or Ext4PlannerFeature.HasJournal or Ext4PlannerFeature.ExtAttr or Ext4PlannerFeature.ResizeInode or Ext4PlannerFeature.DirIndex or Ext4PlannerFeature.SparseSuper2 or Ext4PlannerFeature.FastCommit or Ext4PlannerFeature.OrphanFile => (SuperBlock.FeatureCompat & bit) != 0,
            Ext4PlannerFeature.Filetype or Ext4PlannerFeature.JournalNeedsRecovery or Ext4PlannerFeature.MetaBg or Ext4PlannerFeature.Extents or Ext4PlannerFeature.Bit64 or Ext4PlannerFeature.Mmp or Ext4PlannerFeature.FlexBg or Ext4PlannerFeature.EaInode or Ext4PlannerFeature.CsumSeed or Ext4PlannerFeature.Largedir or Ext4PlannerFeature.InlineData or Ext4PlannerFeature.Encrypt or Ext4PlannerFeature.Casefold => (SuperBlock.FeatureIncompat & bit) != 0,
            _ => (SuperBlock.FeatureRoCompat & bit) != 0,
        };
    }

    public bool MetadataCsum => HasFeature(Ext4PlannerFeature.MetadataCsum);

    public bool ExtentsEnabled => HasFeature(Ext4PlannerFeature.Extents);

    public bool InlineDataEnabled => HasFeature(Ext4PlannerFeature.InlineData);

    public bool FiletypeEnabled => HasFeature(Ext4PlannerFeature.Filetype);

    public bool DirIndexEnabled => HasFeature(Ext4PlannerFeature.DirIndex);

    public bool FlexBgEnabled => HasFeature(Ext4PlannerFeature.FlexBg);

    public bool SparseSuperEnabled => HasFeature(Ext4PlannerFeature.SparseSuper);

    public bool HasJournal => HasFeature(Ext4PlannerFeature.HasJournal);

    public bool TestFlag(int flag) => (fsFlags & flag) != 0;

    public void MarkSuperDirty() => fsFlags |= FlagDirty | FlagChanged;

    public void MarkBbDirty() => fsFlags |= FlagBbDirty | FlagChanged;

    public void MarkIbDirty() => fsFlags |= FlagIbDirty | FlagChanged;

    public long GroupFirstBlock(int group) => (long)group * BlocksPerGroup + FirstDataBlock;

    public long GroupLastBlock(int group)
    {
        var last = ((long)(group + 1) * BlocksPerGroup) + FirstDataBlock - 1;
        return Math.Min(last, BlocksCount - 1);
    }

    public long GroupBlocksCount(int group) => GroupLastBlock(group) - GroupFirstBlock(group) + 1;

    public int GroupOfBlock(long block) => (int)((block - FirstDataBlock) / BlocksPerGroup);

    public int GroupOfInode(uint ino) => (int)((ino - 1) / InodesPerGroup);

    public long NewBlock2(long goal) => NewBlock3(goal, out _);

    private long NewBlock3(long goal, out int group)
    {
        if (goal == 0 || goal >= BlocksCount)
        {
            goal = FirstDataBlock;
        }
        long found;
        if (!blockMap.FindFirstZero(goal, BlocksCount - 1, out found))
        {
            if (goal == FirstDataBlock || !blockMap.FindFirstZero(FirstDataBlock, goal - 1, out found))
            {
                throw new InvalidOperationException("No free block available in block bitmap.");
            }
        }
        group = GroupOfBlock(found);
        ClearBlockUninit(group);
        return found;
    }

    public void ClearBlockUninit(int group)
    {
        if (group < 0 || group >= GroupCount || !HasGroupDescCsum || (GroupDescriptors[group].Flags & Ext4PlannerConstants.BgBlockUninit) == 0)
        {
            return;
        }
        GroupDescriptors[group].Flags &= unchecked((ushort)~Ext4PlannerConstants.BgBlockUninit);
        SetGroupDescCsum(group);
        MarkSuperDirty();
        MarkBbDirty();
    }

    public bool TestBlockBitmap(long block) => blockMap.Test(block);

    public bool TestInodeBitmap(uint ino) => inodeMap.Test(ino);

    internal bool BlockMapFindFirstZero(long from, long to, out long found) => blockMap.FindFirstZero(from, to, out found);

    internal bool NewRange(long goal, long length, out long pblk, out long plen)
    {
        if (length <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }
        if (goal == 0 || goal >= BlocksCount)
        {
            goal = FirstDataBlock;
        }
        var start = goal;
        while (true)
        {
            if (!blockMap.FindFirstZero(start, BlocksCount - 1, out start))
            {
                if (start == FirstDataBlock)
                {
                    pblk = 0;
                    plen = 0;
                    return false;
                }
                start = FirstDataBlock;
                continue;
            }
            var b = Math.Min(start + length - 1, BlocksCount - 1);
            long end;
            if (!blockMap.FindFirstSet(start, b, out end))
            {
                end = b + 1;
            }
            pblk = start;
            plen = end - start;
            for (var bb = start; bb < end; bb += BlocksPerGroup)
            {
                ClearBlockUninit(GroupOfBlock(bb));
            }
            return true;
        }
    }

    public void MarkBlockBitmap(long block) => blockMap.Set(block);

    public void ClearBlockBitmap(long block) => blockMap.Clear(block);

    public void MarkBlockBitmapRange(long first, int count) => blockMap.SetRange(first, count);

    public void ClearBlockBitmapRange(long first, int count) => blockMap.ClearRange(first, count);

    public void MarkInodeBitmap(uint ino) => inodeMap.Set(ino);

    public void ClearInodeBitmap(uint ino) => inodeMap.Clear(ino);

    internal bool TryGetFreeBlocks2(long start, long finish, int num, out long found)
    {
        var b = start;
        if (b == 0)
        {
            b = FirstDataBlock;
        }
        if (finish == 0)
        {
            finish = start;
        }
        if (num == 0)
        {
            num = 1;
        }
        do
        {
            if (b + num - 1 >= BlocksCount)
            {
                if (finish > start)
                {
                    found = 0;
                    return false;
                }
                b = FirstDataBlock;
            }
            if (blockMap.TestFreeRange(b, num))
            {
                found = b;
                return true;
            }
            b++;
        }
        while (b != finish);
        found = 0;
        return false;
    }

    public long GetFreeBlocks2(long start, long finish, int num)
    {
        var b = start;
        if (b == 0)
        {
            b = FirstDataBlock;
        }
        if (finish == 0)
        {
            finish = start;
        }
        if (num == 0)
        {
            num = 1;
        }
        do
        {
            if (b + num - 1 >= BlocksCount)
            {
                if (finish > start)
                {
                    throw new InvalidOperationException("No contiguous free block range available.");
                }
                b = FirstDataBlock;
            }
            if (blockMap.TestFreeRange(b, num))
            {
                return b;
            }
            b++;
        }
        while (b != finish);
        throw new InvalidOperationException("No contiguous free block range available.");
    }

    public void BlockAllocStats(long blk, int delta)
    {
        BlockAllocStatsRange(blk, 1, delta);
    }

    public void BlockAllocStatsRange(long blk, int num, int delta)
    {
        if (blk < FirstDataBlock || blk + num > BlocksCount)
        {
            throw new ArgumentOutOfRangeException(nameof(blk));
        }
        if (delta == 0)
        {
            return;
        }
        var direction = delta > 0 ? 1 : -1;
        if (direction > 0)
        {
            blockMap.SetRange(blk, num);
        }
        else
        {
            blockMap.ClearRange(blk, num);
        }
        var remaining = num;
        var current = blk;
        while (remaining > 0)
        {
            var group = GroupOfBlock(current);
            var last = GroupLastBlock(group);
            var n = (int)Math.Min(remaining, last - current + 1);
            var gd = GroupDescriptors[group];
            gd.FreeBlocksCount -= (long)direction * n;
            gd.Flags &= unchecked((ushort)~Ext4PlannerConstants.BgBlockUninit);
            SetGroupDescCsum(group);
            SuperBlock.FreeBlocksCount -= (long)direction * n;
            current += n;
            remaining -= n;
        }
        MarkSuperDirty();
        MarkBbDirty();
    }

    public uint NewInode(uint dir, ushort mode)
    {
        _ = mode;
        uint startInode = 0;
        int group;
        if (dir > 0)
        {
            group = (int)((dir - 1) / InodesPerGroup);
            startInode = (uint)((group * InodesPerGroup) + 1);
        }
        if (startInode < FirstIno)
        {
            startInode = FirstIno;
        }
        if (startInode > InodesCount)
        {
            throw new InvalidOperationException("No free inode available.");
        }
        var i = startInode;
        do
        {
            var inoInGroup = (i - 1) % InodesPerGroup;
            group = (int)((i - 1) / InodesPerGroup);
            CheckInodeUninit(group);
            var upto = i + (InodesPerGroup - inoInGroup);
            if (i < startInode && upto >= startInode)
            {
                upto = startInode - 1;
            }
            if (upto > InodesCount)
            {
                upto = InodesCount;
            }
            long firstZero;
            if (inodeMap.FindFirstZero(i, upto, out firstZero))
            {
                i = (uint)firstZero;
                break;
            }
            i = upto + 1;
            if (i > InodesCount)
            {
                i = FirstIno;
            }
        }
        while (i != startInode);
        if (inodeMap.Test(i))
        {
            throw new InvalidOperationException("No free inode available.");
        }
        return i;
    }

    private void CheckInodeUninit(int group)
    {
        if (group < 0 || group >= GroupCount || !HasGroupDescCsum || (GroupDescriptors[group].Flags & Ext4PlannerConstants.BgInodeUninit) == 0)
        {
            return;
        }
        var ino = (uint)((group * InodesPerGroup) + 1);
        for (var i = 0; i < InodesPerGroup; i++, ino++)
        {
            inodeMap.Clear(ino);
        }
        GroupDescriptors[group].Flags &= unchecked((ushort)~Ext4PlannerConstants.BgInodeUninit);
        GroupDescriptors[group].Flags &= unchecked((ushort)~Ext4PlannerConstants.BgBlockUninit);
        SetGroupDescCsum(group);
        MarkIbDirty();
        MarkSuperDirty();
    }

    public void InodeAllocStats(uint ino, int inuse, bool isDir)
    {
        if (ino > InodesCount)
        {
            throw new ArgumentOutOfRangeException(nameof(ino));
        }
        var group = GroupOfInode(ino);
        if (inuse > 0)
        {
            inodeMap.Set(ino);
        }
        else
        {
            inodeMap.Clear(ino);
        }
        var gd = GroupDescriptors[group];
        gd.FreeInodesCount -= inuse;
        if (isDir)
        {
            gd.UsedDirsCount += inuse;
        }
        gd.Flags &= unchecked((ushort)~Ext4PlannerConstants.BgInodeUninit);
        if (HasGroupDescCsum)
        {
            var firstUnusedInode = InodesPerGroup - gd.ItableUnused + ((long)group * InodesPerGroup) + 1;
            if (ino >= firstUnusedInode)
            {
                gd.ItableUnused = ((long)group * InodesPerGroup) + InodesPerGroup - ino;
            }
            SetGroupDescCsum(group);
        }
        SuperBlock.FreeInodesCount -= (uint)inuse;
        MarkSuperDirty();
        MarkIbDirty();
    }

    public long FindInodeGoal(uint ino, Ext4PlannerInode? inode, long lblk)
    {
        if (inode is not null && !IsFastSymlink(inode) && (inode.Flags & Ext4PlannerConstants.InlineDataFlag) == 0)
        {
            if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) != 0)
            {
                if (TryLookupExtent(inode, lblk, out var pblk))
                {
                    return pblk;
                }
            }
            else if (inode.GetBlockPointer(0) != 0)
            {
                return inode.GetBlockPointer(0);
            }
        }
        var group = GroupOfInode(ino);
        if (LogGroupsPerFlex != 0)
        {
            group &= ~((1 << LogGroupsPerFlex) - 1);
        }
        return GroupFirstBlock(group);
    }

    public static bool IsFastSymlink(Ext4PlannerInode inode)
    {
        if ((inode.Mode & 0xF000) != 0xA000)
        {
            return false;
        }
        return inode.Size != 0 && inode.Size < 60;
    }

    private bool TryLookupExtent(Ext4PlannerInode inode, long lblk, out long pblk)
    {
        pblk = 0;
        return TryLookupExtentNode(inode.IBlock, lblk, 0, out pblk);
    }

    private bool TryLookupExtentNode(ReadOnlySpan<byte> node, long lblk, int depthGuard, out long pblk)
    {
        pblk = 0;
        if (depthGuard > 8 || node.Length < 12 || BinaryPrimitives.ReadUInt16LittleEndian(node[0..]) != Ext4PlannerConstants.ExtentMagic)
        {
            return false;
        }
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(node[2..]);
        var depth = BinaryPrimitives.ReadUInt16LittleEndian(node[6..]);
        for (var i = 0; i < entries; i++)
        {
            if (depth == 0)
            {
                var offset = 12 + (i * 12);
                if (offset + 12 > node.Length)
                {
                    return false;
                }
                var first = BinaryPrimitives.ReadUInt32LittleEndian(node[offset..]);
                var len = BinaryPrimitives.ReadUInt16LittleEndian(node[(offset + 4)..]);
                len &= 0x7FFF;
                var startHi = BinaryPrimitives.ReadUInt16LittleEndian(node[(offset + 6)..]);
                var startLow = BinaryPrimitives.ReadUInt32LittleEndian(node[(offset + 8)..]);
                if (lblk >= first && lblk < first + len)
                {
                    pblk = ((long)startHi << 32) | startLow;
                    pblk += lblk - first;
                    return true;
                }
            }
            else
            {
                var offset = 12 + (i * 12);
                if (offset + 12 > node.Length)
                {
                    return false;
                }
                var first = BinaryPrimitives.ReadUInt32LittleEndian(node[offset..]);
                var leafLow = BinaryPrimitives.ReadUInt32LittleEndian(node[(offset + 4)..]);
                var leafHi = BinaryPrimitives.ReadUInt16LittleEndian(node[(offset + 8)..]);
                var nextFirst = i + 1 < entries ? BinaryPrimitives.ReadUInt32LittleEndian(node[(12 + ((i + 1) * 12))..]) : uint.MaxValue;
                if (lblk >= first && lblk < nextFirst)
                {
                    var child = ((long)leafHi << 32) | leafLow;
                    if (child <= 0 || child >= BlocksCount)
                    {
                        return false;
                    }
                    var block = DirectReadBlock(child);
                    return TryLookupExtentNode(block, lblk, depthGuard + 1, out pblk);
                }
            }
        }
        return false;
    }

    public void SetGroupDescCsum(int group)
    {
        if (!HasGroupDescCsum)
        {
            return;
        }
        var gd = GroupDescriptors[group];
        Span<byte> packed = stackalloc byte[64];
        if (MetadataCsum)
        {
            gd.Checksum = 0;
            gd.WriteTo(packed, DescSize);
            gd.Checksum = Ext4PlannerChecksums.GroupDescriptorMetadataChecksum(group, packed, DescSize, CsumSeed);
        }
        else
        {
            gd.WriteTo(packed, DescSize);
            gd.Checksum = Ext4PlannerChecksums.GroupDescriptorChecksum(group, packed, DescSize, SuperBlock.Uuid);
        }
    }

    public void SuperAndBgdLoc2(int group, out long superBlk, out long oldDescBlk, out long newDescBlk, out int usedBlks)
    {
        long groupBlock = GroupFirstBlock(group);
        if (groupBlock == 0 && BlockSize == 1024)
        {
            groupBlock = 1;
        }
        var metaBg = HasFeature(Ext4PlannerFeature.MetaBg);
        var oldDescBlocks = metaBg ? (long)SuperBlock.FirstMetaBg : DescBlocks + (long)SuperBlock.ReservedGdtBlocks;
        var hasSuper = BgHasSuper(group);
        superBlk = 0;
        oldDescBlk = 0;
        newDescBlk = 0;
        usedBlks = 0;
        if (hasSuper)
        {
            superBlk = groupBlock;
            usedBlks++;
        }
        var metaBgSize = BlockSize / DescSize;
        var metaBgGroup = group / metaBgSize;
        if (!metaBg || metaBgGroup < SuperBlock.FirstMetaBg)
        {
            if (hasSuper)
            {
                oldDescBlk = groupBlock + 1;
                usedBlks += (int)oldDescBlocks;
            }
        }
        else if ((group % metaBgSize) == 0 || (group % metaBgSize) == 1 || (group % metaBgSize) == metaBgSize - 1)
        {
            newDescBlk = groupBlock + (hasSuper ? 1 : 0);
            usedBlks++;
        }
    }

    public bool BgHasSuper(int group)
    {
        if (group == 0)
        {
            return true;
        }
        if (HasFeature(Ext4PlannerFeature.SparseSuper2))
        {
            return group == SuperBlock.BackupBgs[0] || group == SuperBlock.BackupBgs[1];
        }
        if (group <= 1 || !SparseSuperEnabled)
        {
            return true;
        }
        if ((group & 1) == 0)
        {
            return false;
        }
        return TestRoot(group, 3) || TestRoot(group, 5) || TestRoot(group, 7);
    }

    private static bool TestRoot(int a, int b)
    {
        while (true)
        {
            if (a < b)
            {
                return false;
            }
            if (a == b)
            {
                return true;
            }
            if (a % b != 0)
            {
                return false;
            }
            a /= b;
        }
    }

    public int CountUsedBlocks(long first, long last)
    {
        var count = 0;
        for (var b = first; b <= last; b++)
        {
            if (blockMap.Test(b))
            {
                count++;
            }
        }
        return count;
    }

    public long CountUsedClusters(long first, long last)
    {
        long count = 0;
        for (var b = first; b <= last; b++)
        {
            if (blockMap.Test(b))
            {
                count++;
            }
        }
        return count;
    }

    public void ReserveSuperAndBgd(int group)
    {
        SuperAndBgdLoc2(group, out var superBlk, out var oldDescBlk, out var newDescBlk, out _);
        var metaBg = HasFeature(Ext4PlannerFeature.MetaBg);
        var oldDescBlocks = metaBg ? (long)SuperBlock.FirstMetaBg : DescBlocks + (long)SuperBlock.ReservedGdtBlocks;
        if (superBlk != 0 || group == 0)
        {
            blockMap.Set(superBlk);
        }
        if (oldDescBlk != 0)
        {
            var numBlocks = (long)oldDescBlocks;
            if (oldDescBlk + numBlocks >= BlocksCount)
            {
                numBlocks = BlocksCount - oldDescBlk;
            }
            blockMap.SetRange(oldDescBlk, numBlocks);
        }
        if (newDescBlk != 0)
        {
            blockMap.Set(newDescBlk);
        }
    }

    public void WriteBlockRangeZero(long block, int count)
    {
        for (long i = 0; i < count; i++)
        {
            blockStore.Remove(block + i);
        }
    }

    public byte[] DirectReadBlock(long block)
    {
        if (block < 0 || block >= BlocksCount)
        {
            throw new ArgumentOutOfRangeException(nameof(block));
        }
        if (blockStore.TryGetValue(block, out var data))
        {
            return (byte[])data.Clone();
        }
        return new byte[BlockSize];
    }

    public void DirectWriteBlock(long block, ReadOnlySpan<byte> data)
    {
        if (block < 0 || block >= BlocksCount)
        {
            throw new ArgumentOutOfRangeException(nameof(block));
        }
        if (data.Length != BlockSize)
        {
            throw new ArgumentException("Block data must equal the filesystem block size.", nameof(data));
        }
        if (IsAllZero(data))
        {
            blockStore.Remove(block);
            return;
        }
        blockStore[block] = data.ToArray();
    }

    private static bool IsAllZero(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            if (value != 0)
            {
                return false;
            }
        }
        return true;
    }

    public byte[] ReadBlock(long block)
    {
        var data = DirectReadBlock(block);
        ioStats.ReadBlock(block);
        return data;
    }

    public void ReadBlockInto(long block, Span<byte> destination) => ReadBlock(block).AsSpan().CopyTo(destination);

    public void WriteBlock(long block, ReadOnlySpan<byte> data)
    {
        DirectWriteBlock(block, data);
        ioStats.WriteBlock(block);
    }

    public void ZeroBlocks(long block, int count)
    {
        if (count <= 0)
        {
            return;
        }
        for (long i = 0; i < count; i++)
        {
            if (blockStore.ContainsKey(block + i))
            {
                blockStore.Remove(block + i);
            }
        }
    }

    public void IblkSet(Ext4PlannerInode inode, long blocks)
    {
        var value = blocks;
        if (!HasFeature(Ext4PlannerFeature.HugeFile) || (inode.Flags & 0x00040000) == 0)
        {
            value *= BlockSize / 512;
        }
        inode.Blocks512 = value;
    }

    public void IblkAddBlocks(Ext4PlannerInode inode, long numBlocks)
    {
        var b = inode.Blocks512;
        var value = numBlocks;
        if (!HasFeature(Ext4PlannerFeature.HugeFile) || (inode.Flags & 0x00040000) == 0)
        {
            value *= BlockSize / 512;
        }
        b += value;
        if (HasFeature(Ext4PlannerFeature.HugeFile))
        {
            inode.Blocks512 = b;
        }
        else if (b > 0xFFFFFFFFL)
        {
            throw new InvalidOperationException("Inode block count overflow.");
        }
        else
        {
            inode.Blocks = (uint)b;
        }
    }

    public void InodeSizeSet(Ext4PlannerInode inode, long size)
    {
        if (size < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
        if (size >= 0x80000000L)
        {
            var mode = inode.Mode & 0xF000;
            if (mode == Ext4PlannerConstants.LinuxSIfReg)
            {
                if (!HasFeature(Ext4PlannerFeature.LargeFile))
                {
                    SuperBlock.FeatureRoCompat |= Ext4PlannerConstants.RoCompatLargeFile;
                    MarkSuperDirty();
                }
            }
            else if (mode == Ext4PlannerConstants.LinuxSIfDir)
            {
                if (!HasFeature(Ext4PlannerFeature.Largedir))
                {
                    SuperBlock.FeatureIncompat |= Ext4PlannerConstants.IncompatLargedir;
                    MarkSuperDirty();
                }
            }
            else
            {
                throw new InvalidOperationException("Only regular files may exceed 4GB.");
            }
        }
        inode.Size = size;
    }

    private (long Block, int Offset) LocateInode(uint ino)
    {
        if (ino == 0 || ino > InodesCount)
        {
            throw new ArgumentOutOfRangeException(nameof(ino));
        }
        var group = (int)((ino - 1) / InodesPerGroup);
        var offset = (long)((ino - 1) % InodesPerGroup) * InodeSize;
        var block = offset >> BlockSizeBits;
        var blockNr = GroupDescriptors[group].InodeTable + block;
        return (blockNr, (int)(offset & (BlockSize - 1)));
    }

    private byte[] ReadInodeBytes(uint ino)
    {
        for (var i = 0; i < inodeCacheIno.Length; i++)
        {
            if (inodeCacheIno[i] == ino)
            {
                return (byte[])inodeCacheBytes[i].Clone();
            }
        }
        var (blockNr, offset) = LocateInode(ino);
        if (GroupDescriptors[GroupOfInode(ino)].InodeTable == 0)
        {
            throw new InvalidOperationException("Inode table is not allocated.");
        }
        if (inodeCacheBufferBlock != blockNr)
        {
            inodeCacheBuffer = ReadBlock(blockNr);
            inodeCacheBufferBlock = blockNr;
        }
        var bytes = new byte[InodeSize];
        inodeCacheBuffer.AsSpan(offset, InodeSize).CopyTo(bytes);
        var slot = (inodeCacheLast + 1) % inodeCacheIno.Length;
        inodeCacheLast = slot;
        inodeCacheIno[slot] = ino;
        inodeCacheBytes[slot] = (byte[])bytes.Clone();
        return bytes;
    }

    public Ext4PlannerInode ReadInode(uint ino)
    {
        return Ext4PlannerInode.ReadFrom(ReadInodeBytes(ino), InodeSize);
    }

    public Ext4PlannerInode ReadInodeFull(uint ino) => ReadInode(ino);

    private void UpdateInodeCacheOnWrite(uint ino, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < inodeCacheIno.Length; i++)
        {
            if (inodeCacheIno[i] == ino)
            {
                bytes.CopyTo(inodeCacheBytes[i]);
                break;
            }
        }
    }

    private void StoreInodeBytes(uint ino, ReadOnlySpan<byte> bytes)
    {
        var (blockNr, offset) = LocateInode(ino);
        if (GroupDescriptors[GroupOfInode(ino)].InodeTable == 0)
        {
            throw new InvalidOperationException("Inode table is not allocated.");
        }
        if (inodeCacheBufferBlock != blockNr)
        {
            inodeCacheBuffer = ReadBlock(blockNr);
            inodeCacheBufferBlock = blockNr;
        }
        bytes.CopyTo(inodeCacheBuffer.AsSpan(offset, InodeSize));
        WriteBlock(blockNr, inodeCacheBuffer);
        fsFlags |= FlagChanged;
    }

    /// <summary>Overlays only the 128-byte base inode onto the on-disk inode, preserving extra bytes and tail. <para>仅覆盖磁盘 inode 的 128 字节基本区，保留扩展区与尾部。</para></summary>
    public void WriteInode(uint ino, Ext4PlannerInode inode)
    {
        var existing = ReadInodeBytes(ino);
        var bytes = new byte[InodeSize];
        existing.AsSpan(0, InodeSize).CopyTo(bytes);
        inode.WriteBase128(bytes);
        if (MetadataCsum)
        {
            Ext4PlannerChecksums.SetInodeChecksum(bytes, InodeSize, ino, CsumSeed);
        }

        UpdateInodeCacheOnWrite(ino, bytes);
        StoreInodeBytes(ino, bytes);
    }

    public void WriteInodeFull(uint ino, Ext4PlannerInode inode)
    {
        var bytes = new byte[InodeSize];
        inode.WriteFull(bytes, InodeSize);
        if (MetadataCsum)
        {
            Ext4PlannerChecksums.SetInodeChecksum(bytes, InodeSize, ino, CsumSeed);
        }

        UpdateInodeCacheOnWrite(ino, bytes);
        StoreInodeBytes(ino, bytes);
    }

    /// <summary>Fills base times if zero, zeroes the large-inode area, sets extra_isize and crtime, then writes the full inode. <para>填充为零的基本时间，清零扩展区域，设置 extra_isize 和创建时间后写入完整 inode。</para></summary>
    public void WriteNewInode(uint ino, Ext4PlannerInode inode)
    {
        if (inode.GetTimeClamped(Ext4PlannerTimeKind.Atime) == 0)
        {
            inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, Now);
        }
        if (inode.GetTimeClamped(Ext4PlannerTimeKind.Ctime) == 0)
        {
            inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, Now);
        }
        if (inode.GetTimeClamped(Ext4PlannerTimeKind.Mtime) == 0)
        {
            inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, Now);
        }
        var baseBytes = new byte[128];
        inode.WriteBase128(baseBytes);
        var fullBytes = new byte[InodeSize];
        baseBytes.AsSpan(0, Math.Min(128, InodeSize)).CopyTo(fullBytes);
        var large = Ext4PlannerInode.ReadFrom(fullBytes, InodeSize);
        large.ExtraIsize = (ushort)(Math.Min(InodeSize, Ext4PlannerConstants.LargeInodeStructSize) - Ext4PlannerConstants.GoodOldInodeSize);
        large.Crtime = (uint)Now;
        large.CrtimeExtra = 0;
        large.WriteFull(fullBytes, InodeSize);
        if (MetadataCsum)
        {
            Ext4PlannerChecksums.SetInodeChecksum(fullBytes, InodeSize, ino, CsumSeed);
        }

        UpdateInodeCacheOnWrite(ino, fullBytes);
        StoreInodeBytes(ino, fullBytes);
    }

    public void WriteBitmaps()
    {
        var doInode = (fsFlags & FlagIbDirty) != 0;
        var doBlock = (fsFlags & FlagBbDirty) != 0;
        if (!doInode && !doBlock)
        {
            return;
        }
        var csumFlag = HasGroupDescCsum;
        var blockNbytes = ClustersPerGroup / 8;
        var inodeNbytes = (int)((InodesPerGroup + 7) / 8);
        var blockBuf = new byte[BlockSize];
        var inodeBuf = new byte[BlockSize];
        if (doBlock)
        {
            Array.Fill(blockBuf, (byte)0xFF);
        }
        if (doInode)
        {
            Array.Fill(inodeBuf, (byte)0xFF);
        }
        long blkItr = FirstDataBlock;
        uint inoItr = 1;
        for (var i = 0; i < GroupCount; i++)
        {
            if (doBlock)
            {
                if (!(csumFlag && (GroupDescriptors[i].Flags & Ext4PlannerConstants.BgBlockUninit) != 0))
                {
                    blockMap.GetPackedBits(blkItr, blockNbytes << 3, blockBuf.AsSpan(0, blockNbytes));
                    if (i == GroupCount - 1)
                    {
                        var nbits = (int)(((BlocksCount - FirstDataBlock) % BlocksPerGroup));
                        if (nbits != 0)
                        {
                            for (var j = nbits; j < BlockSize * 8; j++)
                            {
                                blockBuf[j >> 3] |= (byte)(1 << (j & 7));
                            }
                        }
                    }
                    if (MetadataCsum)
                    {
                        var crc = Ext4PlannerChecksums.BitmapChecksum(blockBuf, blockNbytes, CsumSeed);
                        GroupDescriptors[i].BlockBitmapCsumLow = (ushort)(crc & 0xFFFF);
                        if (DescSize >= Ext4PlannerConstants.DescSize64)
                        {
                            GroupDescriptors[i].BlockBitmapCsumHigh = (ushort)(crc >> 16);
                        }
                    }

                    SetGroupDescCsum(i);
                    fsFlags |= FlagDirty;
                    var blk = GroupDescriptors[i].BlockBitmap;
                    if (blk != 0 && blk < BlocksCount)
                    {
                        WriteBlock(blk, blockBuf);
                    }
                }
                blkItr += blockNbytes << 3;
            }
            if (!doInode)
            {
                continue;
            }
            if (!(csumFlag && (GroupDescriptors[i].Flags & Ext4PlannerConstants.BgInodeUninit) != 0))
            {
                inodeMap.GetPackedBits(inoItr, inodeNbytes << 3, inodeBuf.AsSpan(0, inodeNbytes));
                if (MetadataCsum)
                {
                    var crc = Ext4PlannerChecksums.BitmapChecksum(inodeBuf, inodeNbytes, CsumSeed);
                    GroupDescriptors[i].InodeBitmapCsumLow = (ushort)(crc & 0xFFFF);
                    if (DescSize >= Ext4PlannerConstants.DescSize64)
                    {
                        GroupDescriptors[i].InodeBitmapCsumHigh = (ushort)(crc >> 16);
                    }
                }

                SetGroupDescCsum(i);
                fsFlags |= FlagDirty;
                var blk = GroupDescriptors[i].InodeBitmap;
                if (blk != 0 && blk < BlocksCount)
                {
                    WriteBlock(blk, inodeBuf);
                }
            }
            inoItr += (uint)(inodeNbytes << 3);
        }
        if (doBlock)
        {
            fsFlags &= ~FlagBbDirty;
        }
        if (doInode)
        {
            fsFlags &= ~FlagIbDirty;
        }
    }

    private byte[][] BuildGroupDescriptorBlocks()
    {
        var blocks = new byte[DescBlocks][];
        for (var i = 0; i < DescBlocks; i++)
        {
            blocks[i] = new byte[BlockSize];
        }
        var perBlock = BlockSize / DescSize;
        for (var g = 0; g < GroupCount; g++)
        {
            var blockIndex = g / perBlock;
            var offset = (g % perBlock) * DescSize;
            GroupDescriptors[g].WriteTo(blocks[blockIndex].AsSpan(offset, DescSize), DescSize);
        }
        return blocks;
    }

    private byte[] BuildSuperblockImage(ushort blockGroupNr)
    {
        var image = new byte[Ext4PlannerConstants.SuperblockSize];
        SuperBlock.WriteTo(image, blockGroupNr);
        return image;
    }

    private void StoreSuperblockImage(long block, int offset, byte[] image)
    {
        var data = DirectReadBlock(block);
        image.CopyTo(data.AsSpan(offset, image.Length));
        blockStore[block] = data;
    }

    /// <summary>Writes bitmaps, accounts bytes written into s_kbytes_written, then flushes superblocks and descriptors. <para>写入位图，更新 s_kbytes_written，再刷出超级块与描述符。</para></summary>
    public void Close()
    {
        if (closed)
        {
            return;
        }
        CloseInternal();
        closed = true;
    }

    /// <summary>Closes the populate stage using its own io statistics. <para>按填充阶段独立的 I/O 统计结束该阶段。</para></summary>
    internal void CloseAndroidStage()
    {
        if (closed)
        {
            return;
        }
        CloseInternal();
        closed = true;
    }

    /// <summary>Starts the populate stage with fresh io statistics, inode cache and bitmap reads. <para>重置 I/O 统计与 inode 缓存，读取位图并开始填充阶段。</para></summary>
    internal void BeginAndroidStage()
    {
        ioStats = new Ext4PlannerIoStats(BlockSize);
        Array.Clear(inodeCacheIno);
        inodeCacheLast = -1;
        inodeCacheBufferBlock = -1;
        inodeCacheBuffer = new byte[BlockSize];
        fsFlags = FlagRw | FlagMasterSbOnly;
        closed = false;
        var csumFlag = HasGroupDescCsum;
        for (var i = 0; i < GroupCount; i++)
        {
            var gd = GroupDescriptors[i];
            var blk = gd.BlockBitmap;
            if (!(csumFlag && (gd.Flags & Ext4PlannerConstants.BgBlockUninit) != 0) && blk != 0 && blk < BlocksCount)
            {
                ReadBlock(blk);
            }
            var inodeBlk = gd.InodeBitmap;
            if (!(csumFlag && (gd.Flags & Ext4PlannerConstants.BgInodeUninit) != 0) && inodeBlk != 0 && inodeBlk < BlocksCount)
            {
                ReadBlock(inodeBlk);
            }
        }
    }

    private void CloseInternal()
    {
        if ((fsFlags & FlagIbDirty) != 0 || (fsFlags & FlagBbDirty) != 0)
        {
            WriteBitmaps();
        }
        var stats = ioStats.BytesWritten;
        LastCloseBytesWritten = stats;
        if (SuperBlock.KbytesWritten != 0 && stats > 0)
        {
            SuperBlock.KbytesWritten += (ulong)(stats >> 10);
            var metaBlks = DescBlocks + 1;
            if ((fsFlags & FlagSuperOnly) == 0)
            {
                SuperBlock.KbytesWritten += (ulong)(metaBlks / (BlockSize / 1024));
            }
            if ((fsFlags & FlagDirty) == 0)
            {
                fsFlags |= FlagSuperOnly | FlagDirty;
            }
        }
        if ((fsFlags & FlagDirty) != 0)
        {
            Flush2();
        }
    }

    private void Flush2()
    {
        var fsState = SuperBlock.State;
        var featureIncompat = SuperBlock.FeatureIncompat;
        SuperBlock.SetWtime(Now);
        SuperBlock.BlockGroupNr = 0;
        SuperBlock.State &= unchecked((ushort)~Ext4PlannerConstants.ValidFsState);
        SuperBlock.FeatureIncompat &= ~Ext4PlannerConstants.IncompatRecover;
        var oldDescBlocks = DescBlocks;
        var gdtBlocks = BuildGroupDescriptorBlocks();
        var superOnlyFlag = (fsFlags & FlagSuperOnly) != 0;
        var masterSbOnly = (fsFlags & FlagMasterSbOnly) != 0;
        for (var i = 0; i < GroupCount; i++)
        {
            SuperAndBgdLoc2(i, out var superBlk, out var oldDescBlk, out var newDescBlk, out _);
            if (!masterSbOnly && i > 0 && superBlk != 0)
            {
                var sgrp = (ushort)Math.Min(i, 0xFFFF);
                var backupImage = BuildSuperblockImage(sgrp);
                ioStats.WriteSuperblockDirect(backupImage);
                StoreSuperblockImage(superBlk, 0, backupImage);
            }
            if (superOnlyFlag)
            {
                continue;
            }
            if (oldDescBlk != 0 && (!masterSbOnly || i == 0))
            {
                ioStats.WriteBlocks(oldDescBlk, oldDescBlocks);
                for (var b = 0; b < oldDescBlocks; b++)
                {
                    var data = b < gdtBlocks.Length ? gdtBlocks[b] : new byte[BlockSize];
                    DirectWriteBlock(oldDescBlk + b, data);
                }
            }
            if (newDescBlk != 0 && HasFeature(Ext4PlannerFeature.MetaBg))
            {
                var metaBg = i / (BlockSize / DescSize);
                var data = metaBg < gdtBlocks.Length ? gdtBlocks[metaBg] : new byte[BlockSize];
                WriteBlock(newDescBlk, data);
            }
        }
        ioStats.FlushAll(false);
        SuperBlock.BlockGroupNr = 0;
        SuperBlock.State = fsState;
        SuperBlock.FeatureIncompat = featureIncompat;
        var primaryImage = BuildSuperblockImage(0);
        ioStats.WriteSuperblockDirect(primaryImage);
        var primaryBlock = Ext4PlannerConstants.SuperblockOffset / BlockSize;
        var primaryOffset = Ext4PlannerConstants.SuperblockOffset % BlockSize;
        StoreSuperblockImage(primaryBlock, primaryOffset, primaryImage);
        ioStats.FlushAll(false);
        fsFlags &= ~FlagDirty;
    }

    public bool TryGetWrittenBlock(long block, out byte[] data)
    {
        if (blockStore.TryGetValue(block, out var stored))
        {
            data = (byte[])stored.Clone();
            return true;
        }
        data = new byte[BlockSize];
        return false;
    }

    public IEnumerable<KeyValuePair<long, byte[]>> EnumerateWrittenBlocks() => blockStore;
}