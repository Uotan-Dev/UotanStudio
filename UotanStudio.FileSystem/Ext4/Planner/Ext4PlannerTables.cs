namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Allocates block bitmaps, inode bitmaps and inode tables for every block group.
/// <para>为每个块组分配块位图、inode 位图与 inode 表。</para></summary>
internal static class Ext4PlannerTables
{
    private static long FlexBgOffset(Ext4PlannerFileSystem fs, int group, long startBlock, int remainingGroups, int elementSize, int flexBgSize, int lastGroup)
    {
        var flexBg = group / flexBgSize;
        var size = remainingGroups * elementSize;
        if (size > (int)(fs.BlocksPerGroup / 4))
        {
            size = (int)(fs.BlocksPerGroup / 4);
        }

        if (startBlock != 0 && startBlock < fs.BlocksCount
            && fs.TryGetFreeBlocks2(startBlock, startBlock + size, elementSize, out var firstFree))
        {
            return firstFree;
        }

        startBlock = fs.GroupFirstBlock(flexBgSize * flexBg);
        var lastBlock = fs.GroupLastBlock(lastGroup);
        if (fs.TryGetFreeBlocks2(startBlock, lastBlock, size, out firstFree))
        {
            return firstFree;
        }

        if (fs.TryGetFreeBlocks2(startBlock, lastBlock, elementSize, out firstFree))
        {
            return firstFree;
        }

        _ = fs.TryGetFreeBlocks2(0, lastBlock, elementSize, out firstFree);
        return firstFree;
    }

    internal static void AllocateGroupTable(Ext4PlannerFileSystem fs, int group)
    {
        var groupBlock = fs.GroupFirstBlock(group);
        var lastBlock = fs.GroupLastBlock(group);
        var gd = fs.GroupDescriptors[group];
        var flexBgSize = fs.FlexBgEnabled && fs.LogGroupsPerFlex != 0 ? 1 << fs.LogGroupsPerFlex : 0;
        var lastGroup = 0;
        var remainingGroups = 0;
        var tableOffset = 0;
        long startBlock = groupBlock;
        if (flexBgSize != 0)
        {
            lastGroup = group | (flexBgSize - 1);
            if (lastGroup > fs.GroupCount - 1)
            {
                lastGroup = fs.GroupCount - 1;
            }

            remainingGroups = lastGroup - group + 1;
        }

        if (fs.SuperBlock.RaidStride != 0 && flexBgSize == 0)
        {
            if (!fs.TryGetFreeBlocks2(groupBlock, lastBlock, 1, out startBlock))
            {
                throw new InvalidOperationException("Unable to allocate a block bitmap search start.");
            }

            startBlock += fs.InodeBlocksPerGroup;
            var span = lastBlock - startBlock + 1;
            if (span <= 0)
            {
                startBlock = groupBlock;
            }
            else
            {
                startBlock += ((long)fs.SuperBlock.RaidStride * group) % span;
                if (startBlock >= lastBlock)
                {
                    startBlock = groupBlock;
                }
            }
        }

        if (flexBgSize != 0)
        {
            long previousBlock = 0;
            tableOffset = flexBgSize;
            if (group % flexBgSize != 0)
            {
                previousBlock = fs.GroupDescriptors[group - 1].BlockBitmap + 1;
            }
            else if (lastGroup == fs.GroupCount - 1)
            {
                tableOffset = lastGroup & (flexBgSize - 1);
                tableOffset = tableOffset == 0 ? flexBgSize : tableOffset + 1;
            }

            startBlock = FlexBgOffset(fs, group, previousBlock, remainingGroups, 1, flexBgSize, lastGroup);
            lastBlock = fs.GroupLastBlock(lastGroup);
        }

        if (gd.BlockBitmap == 0)
        {
            if (!fs.TryGetFreeBlocks2(startBlock, lastBlock, 1, out var newBlock)
                && !fs.TryGetFreeBlocks2(groupBlock, lastBlock, 1, out newBlock))
            {
                throw new InvalidOperationException("Unable to allocate block bitmap.");
            }

            if (flexBgSize != 0)
            {
                fs.BlockAllocStats(newBlock, 1);
            }
            else
            {
                fs.MarkBlockBitmap(newBlock);
            }

            gd.BlockBitmap = newBlock;
        }

        if (flexBgSize != 0)
        {
            var previousBlock = group % flexBgSize != 0
                ? fs.GroupDescriptors[group - 1].InodeBitmap + 1
                : fs.GroupDescriptors[group].BlockBitmap + tableOffset;
            startBlock = FlexBgOffset(fs, group, previousBlock, remainingGroups, 1, flexBgSize, lastGroup);
            lastBlock = fs.GroupLastBlock(lastGroup);
        }

        if (gd.InodeBitmap == 0)
        {
            if (!fs.TryGetFreeBlocks2(startBlock, lastBlock, 1, out var newBlock)
                && !fs.TryGetFreeBlocks2(groupBlock, lastBlock, 1, out newBlock))
            {
                throw new InvalidOperationException("Unable to allocate inode bitmap.");
            }

            if (flexBgSize != 0)
            {
                fs.BlockAllocStats(newBlock, 1);
            }
            else
            {
                fs.MarkBlockBitmap(newBlock);
            }

            gd.InodeBitmap = newBlock;
        }

        if (flexBgSize != 0)
        {
            var previousBlock = group % flexBgSize != 0
                ? fs.GroupDescriptors[group - 1].InodeTable + fs.InodeBlocksPerGroup
                : fs.GroupDescriptors[group].InodeBitmap + tableOffset;
            groupBlock = FlexBgOffset(fs, group, previousBlock, remainingGroups, fs.InodeBlocksPerGroup, flexBgSize, lastGroup);
            lastBlock = fs.GroupLastBlock(lastGroup);
        }

        if (gd.InodeTable == 0)
        {
            if (!fs.TryGetFreeBlocks2(groupBlock, lastBlock, fs.InodeBlocksPerGroup, out var newBlock))
            {
                throw new InvalidOperationException("Unable to allocate inode table.");
            }

            if (flexBgSize != 0)
            {
                fs.BlockAllocStatsRange(newBlock, fs.InodeBlocksPerGroup, 1);
            }
            else
            {
                fs.MarkBlockBitmapRange(newBlock, fs.InodeBlocksPerGroup);
            }

            gd.InodeTable = newBlock;
        }

        fs.SetGroupDescCsum(group);
    }

    internal static void AllocateTables(Ext4PlannerFileSystem fs)
    {
        for (var group = 0; group < fs.GroupCount; group++)
        {
            AllocateGroupTable(fs, group);
        }
    }
}