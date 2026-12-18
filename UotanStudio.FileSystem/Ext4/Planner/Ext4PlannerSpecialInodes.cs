using System.Buffers.Binary;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Creates the special inodes (root, lost+found, reserved, bad blocks, resize, journal and orphan file) in layout order.
/// <para>按布局顺序创建特殊 inode（root、lost+found、保留 inode、坏块、resize、journal 与 orphan file）。</para></summary>
internal static class Ext4PlannerSpecialInodes
{
    private readonly record struct ExtentRec(uint Logical, int Length, long Physical);

    internal static void WriteInodeTables(Ext4PlannerFileSystem fs)
    {
        for (var i = 0; i < fs.GroupCount; i++)
        {
            fs.GroupDescriptors[i].Flags |= Ext4PlannerConstants.BgInodeZeroed;
            fs.SetGroupDescCsum(i);
        }

        if (fs.MetadataCsum)
        {
            for (uint ino = 1; ino < fs.FirstIno; ino++)
            {
                fs.WriteInodeFull(ino, new Ext4PlannerInode());
            }
        }
    }

    internal static void CreateRootDir(Ext4PlannerFileSystem fs)
    {
        MkDir(fs, Ext4PlannerConstants.RootInode, Ext4PlannerConstants.RootInode, null);
    }

    internal static void CreateLostAndFound(Ext4PlannerFileSystem fs)
    {
        fs.Umask = 0x3F;
        MkDir(fs, Ext4PlannerConstants.RootInode, 0, "lost+found");
        var ino = Lookup(fs, Ext4PlannerConstants.RootInode, "lost+found");
        if (ino is null)
        {
            throw new InvalidOperationException("Unable to look up /lost+found after creation.");
        }
        long lpfSize = 0;
        for (var i = 1; i < Ext4PlannerConstants.NdirBlocks; i++)
        {
            lpfSize += fs.BlockSize;
            if (lpfSize >= 16 * 1024 && lpfSize >= 2 * fs.BlockSize)
            {
                break;
            }
            ExpandDir(fs, ino.Value);
        }
    }

    internal static void ReserveInodes(Ext4PlannerFileSystem fs)
    {
        for (uint i = Ext4PlannerConstants.RootInode + 1; i < fs.FirstIno; i++)
        {
            fs.InodeAllocStats(i, 1, false);
        }
        fs.MarkIbDirty();
    }

    internal static void CreateBadBlockInode(Ext4PlannerFileSystem fs)
    {
        fs.MarkInodeBitmap(Ext4PlannerConstants.BadInode);
        fs.InodeAllocStats(Ext4PlannerConstants.BadInode, 1, false);
        var inode = fs.ReadInode(Ext4PlannerConstants.BadInode);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, fs.Now);
        if (inode.GetTimeClamped(Ext4PlannerTimeKind.Ctime) == 0)
        {
            inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, fs.Now);
        }
        inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, fs.Now);
        fs.IblkSet(inode, 0);
        fs.InodeSizeSet(inode, 0);
        fs.WriteInode(Ext4PlannerConstants.BadInode, inode);
    }

    internal static void CreateResizeInode(Ext4PlannerFileSystem fs)
    {
        var super = fs.SuperBlock;
        uint ino = Ext4PlannerConstants.ResizeInode;
        var inode = fs.ReadInode(ino);
        if (inode.Mode != 0 || inode.GetBlockPointer(13) != 0)
        {
            throw new InvalidOperationException("The resize inode is already initialized.");
        }

        var addressesPerBlock = fs.BlockSize / 4;
        long superBlock = super.FirstDataBlock;
        if (fs.BlockSize == 1024 && superBlock == 0)
        {
            superBlock = 1;
        }

        var goal = superBlock + fs.DescBlocks + super.ReservedGdtBlocks + 2 + fs.InodeBlocksPerGroup;
        var doubleIndirectBlock = Ext4PlannerExtentTree.AllocateBlock(fs, goal);
        var doubleIndirect = new byte[fs.BlockSize];
        inode.Mode = (ushort)(Ext4PlannerConstants.LinuxSIfReg | 0x180);
        inode.Uid = 0;
        inode.Gid = 0;
        inode.LinksCount = 1;
        inode.SetBlockPointer(13, (uint)doubleIndirectBlock);
        fs.IblkSet(inode, 1);
        var inodeSize = ((long)addressesPerBlock * addressesPerBlock + addressesPerBlock + Ext4PlannerConstants.NdirBlocks) * fs.BlockSize;
        fs.InodeSizeSet(inode, inodeSize);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, fs.Now);
        for (long reservedOffset = 0; reservedOffset < super.ReservedGdtBlocks; reservedOffset++)
        {
            var descriptorOffset = (int)((fs.DescBlocks + reservedOffset) % addressesPerBlock);
            var descriptorBlock = superBlock + 1 + fs.DescBlocks + reservedOffset;
            var slot = descriptorOffset * 4;
            var existing = BinaryPrimitives.ReadUInt32LittleEndian(doubleIndirect.AsSpan(slot, 4));
            if (existing == 0)
            {
                if (descriptorBlock > uint.MaxValue)
                {
                    throw new NotSupportedException("Reserved descriptor blocks exceed the 32-bit block-pointer range.");
                }

                BinaryPrimitives.WriteUInt32LittleEndian(doubleIndirect.AsSpan(slot, 4), (uint)descriptorBlock);
                fs.IblkAddBlocks(inode, 1);
            }
            else if (existing != descriptorBlock)
            {
                throw new FileSystemCorruptedException("The resize inode double-indirect table does not match the reserved descriptor layout.");
            }

            var descriptorBuffer = new byte[fs.BlockSize];
            var backupIndex = 0;
            foreach (var group in EnumerateBackupGroups(fs))
            {
                var expected = descriptorBlock + ((long)group * super.BlocksPerGroup);
                var offset = backupIndex * 4;
                if (offset + 4 > fs.BlockSize)
                {
                    throw new FileSystemCorruptedException("Reserved descriptor backups exceed one descriptor block.");
                }

                if (expected > uint.MaxValue)
                {
                    throw new NotSupportedException("Reserved descriptor backups exceed the 32-bit block-pointer range.");
                }

                var stored = BinaryPrimitives.ReadUInt32LittleEndian(descriptorBuffer.AsSpan(offset, 4));
                if (stored == 0)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(descriptorBuffer.AsSpan(offset, 4), (uint)expected);
                    fs.IblkAddBlocks(inode, 1);
                }
                else if (stored != expected)
                {
                    throw new FileSystemCorruptedException("The resize inode backup table does not match the reserved descriptor layout.");
                }

                backupIndex++;
            }

            fs.WriteBlock(descriptorBlock, descriptorBuffer);
        }

        fs.WriteBlock(doubleIndirectBlock, doubleIndirect);
        fs.WriteNewInode(ino, inode);
    }

    private static IEnumerable<int> EnumerateBackupGroups(Ext4PlannerFileSystem fs)
    {
        var super = fs.SuperBlock;
        if ((super.FeatureCompat & Ext4PlannerConstants.CompatSparseSuper2) != 0)
        {
            if (super.BackupBgs[0] != 0 && super.BackupBgs[0] < (uint)fs.GroupCount && super.BackupBgs[0] != 0)
            {
                yield return (int)super.BackupBgs[0];
            }

            if (super.BackupBgs[1] != 0 && super.BackupBgs[1] < (uint)fs.GroupCount)
            {
                yield return (int)super.BackupBgs[1];
            }

            yield break;
        }

        if ((super.FeatureRoCompat & Ext4PlannerConstants.RoCompatSparseSuper) == 0)
        {
            for (var group = 1; group < fs.GroupCount; group++)
            {
                yield return group;
            }

            yield break;
        }

        var three = 1;
        var five = 5;
        var seven = 7;
        while (true)
        {
            int minimum;
            int multiplier;
            if (five < three)
            {
                minimum = five;
                multiplier = 5;
            }
            else
            {
                minimum = three;
                multiplier = 3;
            }

            if (seven < minimum)
            {
                minimum = seven;
                multiplier = 7;
            }

            if (minimum >= fs.GroupCount)
            {
                yield break;
            }

            yield return minimum;
            var next = (long)multiplier * minimum;
            if (next > int.MaxValue)
            {
                yield break;
            }

            if (multiplier == 3)
            {
                three = (int)next;
            }
            else if (multiplier == 5)
            {
                five = (int)next;
            }
            else
            {
                seven = (int)next;
            }
        }
    }

    internal static void CreateOrphanFile(Ext4PlannerFileSystem fs)
    {
        var super = fs.SuperBlock;
        uint ino;
        if (super.OrphanFileInum != 0)
        {
            throw new InvalidOperationException("The orphan file inode is already initialized.");
        }

        ino = fs.NewInode(Ext4PlannerConstants.RootInode, (ushort)(Ext4PlannerConstants.LinuxSIfReg | 0x180));
        fs.InodeAllocStats(ino, 1, false);
        var numBlocks = DefaultOrphanFileBlocks(super.BlocksCount);
        var inode = new Ext4PlannerInode
        {
            Mode = (ushort)(Ext4PlannerConstants.LinuxSIfReg | 0x180),
            LinksCount = 1,
            Flags = Ext4PlannerConstants.ExtentsFlag,
        };
        var status = Ext4PlannerExtentTree.Open(fs, ino, inode, out var handle);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new FileSystemCorruptedException($"Unable to initialize the extent tree of orphan file inode {ino}.");
        }

        long lastBlock = 0;
        Span<byte> inodeBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(inodeBytes, ino);
        Span<byte> generationBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(generationBytes, inode.Generation);
        Span<byte> blockBytes = stackalloc byte[8];
        for (var index = 0; index < numBlocks; index++)
        {
            var block = Ext4PlannerExtentTree.AllocateBlock(fs, lastBlock);
            status = Ext4PlannerExtentTree.SetBmap(handle, index, block, 0);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                throw new FileSystemCorruptedException($"Unable to map orphan file block {index} for inode {ino}.");
            }

            var buffer = new byte[fs.BlockSize];
            var tailOffset = fs.BlockSize - 8;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(tailOffset, 4), Ext4PlannerConstants.OrphanBlockMagic);
            if (fs.MetadataCsum)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(blockBytes, (ulong)block);
                var crc = Crc32c.Compute(inodeBytes, fs.CsumSeed);
                crc = Crc32c.Compute(generationBytes, crc);
                crc = Crc32c.Compute(blockBytes, crc);
                crc = Crc32c.Compute(buffer.AsSpan(0, tailOffset), crc);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(tailOffset + 4, 4), crc);
            }

            fs.WriteBlock(block, buffer);
            lastBlock = block;
        }

        fs.IblkSet(inode, numBlocks);
        fs.InodeSizeSet(inode, (long)fs.BlockSize * numBlocks);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, fs.Now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, fs.Now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, fs.Now);
        fs.WriteNewInode(ino, inode);
        super.OrphanFileInum = ino;
        super.FeatureCompat |= Ext4PlannerConstants.CompatOrphanFile;
        fs.MarkSuperDirty();
    }

    private static int DefaultOrphanFileBlocks(long filesystemBlocks)
    {
        long blocks;
        if (filesystemBlocks < 128 * 1024)
        {
            blocks = 32;
        }
        else if (filesystemBlocks < 2 * 1024 * 1024)
        {
            blocks = filesystemBlocks / 4096;
        }
        else
        {
            blocks = 512;
        }

        return (int)blocks;
    }

    internal static void CreateJournal(Ext4PlannerFileSystem fs, int journalBlocks)
    {
        var super = fs.SuperBlock;
        uint ino = Ext4PlannerConstants.JournalInode;
        var inode = fs.ReadInode(ino);
        if (inode.Blocks512 > 0)
        {
            throw new InvalidOperationException("Journal inode already has blocks allocated.");
        }
        var goal = GetMidpointJournalBlock(fs);
        if (fs.ExtentsEnabled)
        {
            inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
        }
        fs.IblkAddBlocks(inode, 0);
        var inodeSize = (long)fs.BlockSize * journalBlocks;
        inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, fs.Now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, fs.Now);
        inode.LinksCount = 1;
        inode.Mode = (ushort)(Ext4PlannerConstants.LinuxSIfReg | 0x180);
        fs.InodeSizeSet(inode, inodeSize);
        if ((inode.Flags & Ext4PlannerConstants.ExtentsFlag) == 0)
        {
            throw new NotSupportedException("The planner journal requires extents.");
        }
        ExtentFallocate(fs, ino, inode, goal, 0, journalBlocks);
        fs.WriteNewInode(ino, inode);
        var firstPhysical = ExtentFirstPhysical(fs, inode);
        var journalSuper = BuildJournalSuperblock(fs, inode, journalBlocks);
        fs.WriteBlock(firstPhysical, journalSuper);
        for (var i = 0; i < 15; i++)
        {
            super.JnlBlocks[i] = inode.GetBlockPointer(i);
        }
        super.JnlBlocks[15] = inode.SizeHigh;
        super.JnlBlocks[16] = inode.SizeLow;
        super.JnlBackupType = Ext4PlannerConstants.JnlBackupBlocks;
        super.JournalInum = (uint)ino;
        super.JournalDev = 0;
        Array.Clear(super.JournalUuid);
        super.FeatureCompat |= Ext4PlannerConstants.CompatHasJournal;
        fs.MarkSuperDirty();
    }

    private static long GetMidpointJournalBlock(Ext4PlannerFileSystem fs)
    {
        var super = fs.SuperBlock;
        var group = fs.GroupOfBlock((fs.BlocksCount - super.FirstDataBlock) / 2);
        var logFlex = 1 << super.LogGroupsPerFlex;
        int start;
        if (super.LogGroupsPerFlex != 0 && group > logFlex)
        {
            group &= ~(logFlex - 1);
            while (group < fs.GroupCount && fs.GroupDescriptors[group].FreeBlocksCount == 0)
            {
                group++;
            }
            if (group == fs.GroupCount)
            {
                group = 0;
            }
            start = group;
        }
        else
        {
            start = group > 0 ? group - 1 : group;
        }
        var end = group + 1 < fs.GroupCount ? group + 1 : group;
        group = start;
        for (var i = start + 1; i <= end; i++)
        {
            if (fs.GroupDescriptors[i].FreeBlocksCount > fs.GroupDescriptors[group].FreeBlocksCount)
            {
                group = i;
            }
        }
        return fs.GroupFirstBlock(group);
    }

    private static void ExtentFallocate(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode, long goal, long start, long len)
    {
        EnsureInlineExtentHeader(fs, inode);
        long allocGoal;
        if (goal == ~0L)
        {
            goal = fs.FindInodeGoal(ino, inode, start);
            if (!fs.BlockMapFindFirstZero(goal, fs.BlocksCount - 1, out allocGoal))
            {
                throw new InvalidOperationException("No free block available for journal allocation.");
            }
        }
        else
        {
            if (!fs.BlockMapFindFirstZero(goal, fs.BlocksCount - 1, out allocGoal))
            {
                throw new InvalidOperationException("No free block available for journal allocation.");
            }
        }
        allocGoal += start;
        var rangeStart = start;
        var remaining = len;
        var pblk = allocGoal;
        const int maxInitLen = 32768;
        while (remaining > 0)
        {
            var fillable = (int)Math.Min(remaining, maxInitLen);
            if (!fs.NewRange(pblk, fillable, out var allocated, out var plen))
            {
                throw new InvalidOperationException("Unable to allocate journal range.");
            }
            var blocks = plen;
            fs.BlockAllocStatsRange(allocated, (int)blocks, 1);
            fs.IblkAddBlocks(inode, blocks);
            InsertExtentSorted(fs, ino, inode, rangeStart, blocks, allocated, false);
            fs.ZeroBlocks(allocated, (int)blocks);
            remaining -= blocks;
            rangeStart += blocks;
            pblk = allocated + blocks;
            if (pblk >= fs.BlocksCount)
            {
                pblk = fs.FirstDataBlock;
            }
        }
    }

    private static void EnsureInlineExtentHeader(Ext4PlannerFileSystem fs, Ext4PlannerInode inode)
    {
        var i0 = inode.GetBlockPointer(0);
        if (i0 != 0)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(0, 2)) != Ext4PlannerConstants.ExtentMagic)
            {
                throw new InvalidOperationException("Inode has non-extent block pointers.");
            }
            return;
        }
        var max = (60 - Ext4PlannerConstants.ExtentHeaderSize) / Ext4PlannerConstants.ExtentEntrySize;
        BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(0, 2), Ext4PlannerConstants.ExtentMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(4, 2), (ushort)max);
        BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(6, 2), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(inode.IBlock.AsSpan(8, 4), 0);
        inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
    }

    private static List<ExtentRec> ParseInlineExtents(Ext4PlannerInode inode)
    {
        var list = new List<ExtentRec>();
        if (BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(0, 2)) != Ext4PlannerConstants.ExtentMagic)
        {
            return list;
        }
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(2, 2));
        var depth = BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(6, 2));
        if (depth != 0)
        {
            throw new NotSupportedException("Extent tree depth greater than zero is not supported in the special-inode inline helpers.");
        }
        for (var i = 0; i < entries; i++)
        {
            var offset = Ext4PlannerConstants.ExtentHeaderSize + (i * Ext4PlannerConstants.ExtentEntrySize);
            if (offset + 12 > 60)
            {
                break;
            }
            var lblk = BinaryPrimitives.ReadUInt32LittleEndian(inode.IBlock.AsSpan(offset, 4));
            var len = BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(offset + 4, 2)) & 0x7FFF;
            var hi = BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(offset + 6, 2));
            var low = BinaryPrimitives.ReadUInt32LittleEndian(inode.IBlock.AsSpan(offset + 8, 4));
            list.Add(new ExtentRec(lblk, len, ((long)hi << 32) | low));
        }
        return list;
    }

    private static void StoreInlineExtents(Ext4PlannerInode inode, List<ExtentRec> extents)
    {
        var max = BinaryPrimitives.ReadUInt16LittleEndian(inode.IBlock.AsSpan(4, 2));
        if (extents.Count > max)
        {
            throw new NotSupportedException("Extent tree node split is required but not supported in the special-inode inline helpers.");
        }
        BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(2, 2), (ushort)extents.Count);
        inode.IBlock.AsSpan(Ext4PlannerConstants.ExtentHeaderSize, 60 - Ext4PlannerConstants.ExtentHeaderSize).Clear();
        for (var i = 0; i < extents.Count; i++)
        {
            var offset = Ext4PlannerConstants.ExtentHeaderSize + (i * Ext4PlannerConstants.ExtentEntrySize);
            var extent = extents[i];
            BinaryPrimitives.WriteUInt32LittleEndian(inode.IBlock.AsSpan(offset, 4), extent.Logical);
            BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(offset + 4, 2), (ushort)(extent.Length & 0x7FFF));
            BinaryPrimitives.WriteUInt16LittleEndian(inode.IBlock.AsSpan(offset + 6, 2), (ushort)(extent.Physical >> 32));
            BinaryPrimitives.WriteUInt32LittleEndian(inode.IBlock.AsSpan(offset + 8, 4), (uint)extent.Physical);
        }
    }

    private static void InsertExtentSorted(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode, long logical, long length, long physical, bool mergeAdjacent)
    {
        var extents = ParseInlineExtents(inode);
        if (extents.Count == 0)
        {
            extents.Add(new ExtentRec((uint)logical, (int)length, physical));
        }
        else
        {
            var merged = false;
            if (mergeAdjacent)
            {
                for (var i = 0; i < extents.Count; i++)
                {
                    var e = extents[i];
                    if (logical == e.Logical + e.Length && physical == e.Physical + e.Length && e.Length < 32767)
                    {
                        extents[i] = new ExtentRec(e.Logical, e.Length + 1, e.Physical);
                        merged = true;
                        break;
                    }
                }
            }
            if (!merged)
            {
                var insertAt = extents.Count;
                for (var i = 0; i < extents.Count; i++)
                {
                    if (logical < extents[i].Logical)
                    {
                        insertAt = i;
                        break;
                    }
                }
                extents.Insert(insertAt, new ExtentRec((uint)logical, (int)length, physical));
            }
        }
        StoreInlineExtents(inode, extents);
        fs.WriteInode(ino, inode);
    }

    private static long ExtentFirstPhysical(Ext4PlannerFileSystem fs, Ext4PlannerInode inode)
    {
        _ = fs;
        var extents = ParseInlineExtents(inode);
        if (extents.Count == 0)
        {
            throw new InvalidOperationException("Inode has no extents.");
        }
        foreach (var extent in extents)
        {
            if (extent.Logical == 0)
            {
                return extent.Physical;
            }
        }
        return extents[0].Physical;
    }

    private static byte[] BuildJournalSuperblock(Ext4PlannerFileSystem fs, Ext4PlannerInode inode, int journalBlocks)
    {
        _ = inode;
        var buf = new byte[fs.BlockSize];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x00, 4), Ext4PlannerConstants.Jbd2MagicNumber);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x04, 4), Ext4PlannerConstants.Jbd2SuperblockV2);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x0C, 4), (uint)fs.BlockSize);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x10, 4), (uint)journalBlocks);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x14, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x18, 4), 1);
        fs.SuperBlock.Uuid.AsSpan(0, 16).CopyTo(buf.AsSpan(0x30, 16));
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x40, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0x54, 4), 0);
        return buf;
    }

    internal static uint? Lookup(Ext4PlannerFileSystem fs, uint dirIno, string name)
    {
        var inode = fs.ReadInode(dirIno);
        var extents = ParseInlineExtents(inode);
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(name);
        foreach (var extent in extents)
        {
            for (var i = 0; i < extent.Length; i++)
            {
                var phys = extent.Physical + i;
                var block = fs.ReadBlock(phys);
                var offset = 0;
                while (offset + 8 <= fs.BlockSize)
                {
                    var recLen = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(offset + 4, 2));
                    if (recLen < 8 || (recLen & 3) != 0 || offset + recLen > fs.BlockSize)
                    {
                        break;
                    }
                    var ino = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset, 4));
                    var nameLen = block[offset + 6];
                    if (ino != 0 && nameLen == nameBytes.Length && block.AsSpan(offset + 8, nameLen).SequenceEqual(nameBytes))
                    {
                        return ino;
                    }
                    offset += recLen;
                }
            }
        }
        return null;
    }

    private static bool Link(Ext4PlannerFileSystem fs, uint dirIno, string name, uint targetIno, ushort fileType)
    {
        var inode = fs.ReadInode(dirIno);
        var extents = ParseInlineExtents(inode);
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(name);
        foreach (var extent in extents)
        {
            for (var i = 0; i < extent.Length; i++)
            {
                var phys = extent.Physical + i;
                var block = fs.ReadBlock(phys);
                var result = Ext4PlannerDirectory.LinkInBlock(
                    block,
                    fs.BlockSize,
                    nameBytes,
                    targetIno,
                    (byte)fileType,
                    fs.FiletypeEnabled,
                    fs.MetadataCsum,
                    dirIno,
                    inode.Generation,
                    fs.CsumSeed);
                if (result.Changed)
                {
                    WriteDirBlock(fs, phys, block);
                }

                if (result.Linked)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static byte[] BuildNewDirectoryBlock(Ext4PlannerFileSystem fs, uint dirIno, uint parentIno)
        => Ext4PlannerDirectory.BuildNewDirectoryBlock(fs.BlockSize, dirIno, parentIno, fs.FiletypeEnabled, fs.MetadataCsum);

    private static void SetDirectoryBlockChecksum(Ext4PlannerFileSystem fs, byte[] block, uint directoryIno, uint generation)
    {
        if (!Ext4PlannerDirectory.SetDirBlockChecksum(block, fs.BlockSize, directoryIno, generation, fs.CsumSeed, fs.MetadataCsum))
        {
            throw new FileSystemCorruptedException($"Directory inode {directoryIno} has no space for a metadata checksum.");
        }
    }

    private static void WriteDirBlock(Ext4PlannerFileSystem fs, long phys, byte[] block)
    {
        fs.WriteBlock(phys, block);
    }

    private static void MkDir(Ext4PlannerFileSystem fs, uint parent, uint inum, string? name)
    {
        var ino = inum;
        if (ino == 0)
        {
            ino = fs.NewInode(parent, (ushort)(Ext4PlannerConstants.LinuxSIfDir | 0x1ED));
        }
        var inode = new Ext4PlannerInode();
        var blk = fs.NewBlock2(fs.FindInodeGoal(ino, inode, 0));
        var block = BuildNewDirectoryBlock(fs, ino, parent);
        Ext4PlannerInode? parentInode = null;
        if (parent != ino)
        {
            parentInode = fs.ReadInode(parent);
        }
        inode.Mode = (ushort)(Ext4PlannerConstants.LinuxSIfDir | (0x1FF & ~fs.Umask));
        inode.Uid = 0;
        inode.Gid = 0;
        if (fs.ExtentsEnabled)
        {
            inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
        }
        else
        {
            inode.SetBlockPointer(0, (uint)blk);
        }
        inode.Size = fs.BlockSize;
        fs.IblkSet(inode, 1);
        inode.LinksCount = 2;
        SetDirectoryBlockChecksum(fs, block, ino, inode.Generation);
        fs.WriteNewInode(ino, inode);
        WriteDirBlock(fs, blk, block);
        if (fs.ExtentsEnabled)
        {
            EnsureInlineExtentHeader(fs, inode);
            InsertExtentSorted(fs, ino, inode, 0, 1, blk, false);
        }
        fs.BlockAllocStats(blk, 1);
        fs.InodeAllocStats(ino, 1, true);
        if (name is not null && parentInode is not null)
        {
            if (Lookup(fs, parent, name) is not null)
            {
                throw new InvalidOperationException($"Directory entry '{name}' already exists.");
            }
            if (!Link(fs, parent, name, ino, Ext4PlannerConstants.FiletypeDir))
            {
                throw new NotSupportedException("Directory expansion while linking is not supported for the parent directory.");
            }
            var reloaded = fs.ReadInode(parent);
            reloaded.LinksCount++;
            fs.WriteInode(parent, reloaded);
        }
        _ = parentInode;
    }

    private static void ExpandDir(Ext4PlannerFileSystem fs, uint dirIno)
    {
        var inode = fs.ReadInode(dirIno);
        var extents = ParseInlineExtents(inode);
        var lastExtent = extents.OrderBy(static e => e.Logical).LastOrDefault();
        if (extents.Count == 0)
        {
            throw new NotSupportedException("Expanding a directory without data blocks is not supported.");
        }
        var newBlk = fs.NewBlock2(lastExtent.Physical + lastExtent.Length - 1);
        fs.BlockAllocStats(newBlk, 1);
        var dirBlock = BuildNewDirectoryBlock(fs, 0, 0);
        SetDirectoryBlockChecksum(fs, dirBlock, dirIno, inode.Generation);
        WriteDirBlock(fs, newBlk, dirBlock);
        var nextLogical = lastExtent.Logical + (uint)lastExtent.Length;
        InsertExtentSorted(fs, dirIno, inode, nextLogical, 1, newBlk, true);
        var reloaded = fs.ReadInode(dirIno);
        fs.InodeSizeSet(reloaded, reloaded.Size + fs.BlockSize);
        fs.IblkAddBlocks(reloaded, 1);
        fs.WriteInode(dirIno, reloaded);
    }

    internal static void ApplyRootConfiguration(Ext4PlannerFileSystem fs, Ext4PlannerOptions options)
    {
        var blockNum = fs.GroupDescriptors[fs.GroupOfInode(Ext4PlannerConstants.RootInode)].InodeTable + (((Ext4PlannerConstants.RootInode - 1) % fs.InodesPerGroup) * (long)fs.InodeSize >> fs.BlockSizeBits);
        var offset = (int)((((Ext4PlannerConstants.RootInode - 1) % fs.InodesPerGroup) * (long)fs.InodeSize) & (fs.BlockSize - 1));
        var block = fs.DirectReadBlock(blockNum);
        var inode = Ext4PlannerInode.ReadFrom(block.AsSpan(offset, fs.InodeSize), fs.InodeSize);
        var changed = false;
        var time = (uint)options.FakeTime;
        if (inode.Atime != time || inode.Ctime != time || inode.Mtime != time)
        {
            inode.Atime = time;
            inode.Ctime = time;
            inode.Mtime = time;
            changed = true;
        }
        if (inode.Uid != options.RootUid || inode.Gid != options.RootGid)
        {
            inode.Uid = options.RootUid;
            inode.Gid = options.RootGid;
            changed = true;
        }
        var newMode = (ushort)((inode.Mode & 0xF000) | (options.RootMode & 0xFFFF));
        if (inode.Mode != newMode)
        {
            inode.Mode = newMode;
            changed = true;
        }
        if (!changed)
        {
            return;
        }
        var bytes = new byte[fs.InodeSize];
        inode.WriteFull(bytes, fs.InodeSize);
        if (fs.MetadataCsum)
        {
            Ext4PlannerChecksums.SetInodeChecksum(bytes, fs.InodeSize, Ext4PlannerConstants.RootInode, fs.CsumSeed);
        }

        bytes.CopyTo(block.AsSpan(offset, fs.InodeSize));
        fs.DirectWriteBlock(blockNum, block);
    }
}