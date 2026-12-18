using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Builds the initialized filesystem model and applies the layout setup that precedes table allocation.
/// <para>构建已初始化的文件系统模型，并应用表分配之前的布局设置。</para></summary>
internal static class Ext4PlannerInitializer
{
    private static long DivCeil(long value, long divisor) => (value + divisor - 1) / divisor;

    private static int Log2(int value)
    {
        var result = 0;
        while ((1 << result) < value)
        {
            result++;
        }

        return result;
    }

    internal static int ProfileInodeRatio(long blocksCount, int blockSize)
    {
        var meg = (1024 * 1024) / blockSize;
        if (blocksCount < (3 * meg))
        {
            return 8192;
        }

        if (blocksCount < (512 * meg))
        {
            return 4096;
        }

        if (blocksCount < (4L * 1024 * 1024 * meg))
        {
            return 16384;
        }

        if (blocksCount < (16L * 1024 * 1024 * meg))
        {
            return 32768;
        }

        return 65536;
    }

    internal static int DefaultJournalSize(long numBlocks)
    {
        if (numBlocks < 2048)
        {
            return -1;
        }

        if (numBlocks < 32768)
        {
            return 1024;
        }

        if (numBlocks < 256 * 1024)
        {
            return 4096;
        }

        if (numBlocks < 512 * 1024)
        {
            return 8192;
        }

        if (numBlocks < 4096 * 1024)
        {
            return 16384;
        }

        if (numBlocks < 8192 * 1024)
        {
            return 32768;
        }

        if (numBlocks < 16384 * 1024)
        {
            return 65536;
        }

        if (numBlocks < 32768 * 1024)
        {
            return 131072;
        }

        return 262144;
    }

    private static bool BgHasSuperForSuper(Ext4PlannerSuperBlock super, int group)
    {
        if (group == 0)
        {
            return true;
        }

        if ((super.FeatureCompat & Ext4PlannerConstants.CompatSparseSuper2) != 0)
        {
            return group == super.BackupBgs[0] || group == super.BackupBgs[1];
        }

        if (group <= 1 || (super.FeatureRoCompat & Ext4PlannerConstants.RoCompatSparseSuper) == 0)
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

    /// <summary>Builds the initialized filesystem and applies the layout setup that precedes table allocation.
    /// <para>构建已初始化的文件系统，并应用表分配之前的布局设置。</para></summary>
    internal static Ext4PlannerFileSystem Initialize(Ext4PlannerOptions options, out int journalBlocks)
    {
        options.Validate();
        var features = options.ResolveFeatures();
        var flexSize = options.ResolveFlexBgSize(features, out var flexEnabled);
        var blockSize = options.BlockSize;
        var inodeSize = options.InodeSize;
        var logBlockSize = Log2(blockSize) - 10;
        var paramBlocks = options.ResolveBlocksCount();
        var inodeRatio = options.InodeRatio > 0 ? options.InodeRatio : ProfileInodeRatio(paramBlocks, blockSize);
        if (inodeRatio < blockSize)
        {
            inodeRatio = blockSize;
        }

        long computedInodes = (paramBlocks * blockSize) / inodeRatio;
        if (options.InodesCount != 0)
        {
            computedInodes = options.InodesCount;
        }

        if (computedInodes <= 0 || computedInodes > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(options.InodesCount));
        }

        var paramInodes = (uint)computedInodes;
        if ((ulong)paramInodes * (ulong)inodeSize >= (ulong)paramBlocks * (ulong)blockSize)
        {
            throw new InvalidOperationException("Inode count times inode size is too large for the filesystem size.");
        }

        var now = options.FakeTime;
        var extraIsize = inodeSize >= 160 ? 32 : 0;
        var super = new Ext4PlannerSuperBlock
        {
            Magic = Ext4PlannerConstants.SuperblockMagic,
            State = Ext4PlannerConstants.ValidFsState,
            LogBlockSize = (uint)logBlockSize,
            LogClusterSize = (uint)logBlockSize,
            FirstDataBlock = (uint)(blockSize == 1024 ? 1 : 0),
            MaxMntCount = 0,
            Errors = Ext4PlannerConstants.ErrorContinue,
            FeatureCompat = features.Compat,
            FeatureIncompat = features.Incompat,
            FeatureRoCompat = features.RoCompat,
            DefaultMountOpts = 0x0C,
            RevLevel = Ext4PlannerConstants.DynamicRevision,
            FirstIno = Ext4PlannerConstants.GoodOldFirstIno,
            InodeSize = (ushort)inodeSize,
            MinExtraIsize = (ushort)extraIsize,
            WantExtraIsize = (ushort)extraIsize,
            Checkinterval = 0,
            CreatorOs = Ext4PlannerConstants.LinuxCreatorOs,
            LogGroupsPerFlex = (byte)(flexEnabled ? Log2(flexSize) : 0),
            BlocksCount = paramBlocks,
            InodesCount = paramInodes,
            DescSize = (ushort)(features.Has64Bit ? Ext4PlannerConstants.DescSize64 : 0),
            DefResuid = options.ReservedUid,
            DefResgid = options.ReservedGid,
            RaidStride = (ushort)options.RaidStride,
            RaidStripeWidth = options.RaidStripeWidth,
        };
        super.SetMkfsTime(now);
        super.SetLastcheck(now);
        var paramRBlocks = (long)(options.ReservedBlocksPercent * paramBlocks / 100.0);
        if (paramRBlocks >= paramBlocks)
        {
            throw new InvalidOperationException("Reserved blocks count must be smaller than the filesystem size.");
        }

        var reservedRatio = 100.0 * paramRBlocks / paramBlocks;
        long blocksPerGroup = Math.Min((long)blockSize * 8, 65528L);
        var descSize = features.Has64Bit ? Ext4PlannerConstants.DescSize64 : Ext4PlannerConstants.DescSize32;
        int groupCount = 0;
        int descBlocks = 0;
        int inodeBlocksPerGroup = 0;
        uint inodesPerGroup = 0;
        var currentBlocks = paramBlocks;
        while (true)
        {
            super.BlocksPerGroup = (uint)blocksPerGroup;
            super.ClustersPerGroup = (uint)blocksPerGroup;
            super.BlocksCount = currentBlocks;
            super.RBlocksCount = paramRBlocks;
            super.InodesCount = paramInodes;
            groupCount = (int)DivCeil(super.BlocksCount - super.FirstDataBlock, super.BlocksPerGroup);
            if (groupCount == 0)
            {
                throw new InvalidOperationException("Filesystem is too small.");
            }

            var descPerBlock = blockSize / descSize;
            descBlocks = (int)DivCeil(groupCount, descPerBlock);
            super.InodesCount = paramInodes;
            var ipg = (uint)DivCeil(super.InodesCount, groupCount);
            if (ipg > (uint)(blockSize * 8))
            {
                if (blocksPerGroup >= 256)
                {
                    blocksPerGroup -= 8;
                    currentBlocks = paramBlocks;
                    continue;
                }

                throw new InvalidOperationException("Too many inodes requested.");
            }

            if (features.HasSparseSuper2)
            {
                var firstBackup = Math.Min(1, groupCount - 1);
                var secondBackup = groupCount - 1;
                if (firstBackup == secondBackup)
                {
                    secondBackup = 0;
                }

                if (firstBackup > secondBackup)
                {
                    (firstBackup, secondBackup) = (secondBackup, firstBackup);
                }

                super.BackupBgs[0] = (uint)firstBackup;
                super.BackupBgs[1] = (uint)secondBackup;
            }

            var maxInodesPerGroup = (uint)(65536 - (blockSize / inodeSize));
            if (ipg > maxInodesPerGroup)
            {
                ipg = maxInodesPerGroup;
            }

            while (true)
            {
                super.InodesPerGroup = ipg;
                inodeBlocksPerGroup = (int)(((long)super.InodesPerGroup * inodeSize + blockSize - 1) / blockSize);
                super.InodesPerGroup = (uint)(((long)inodeBlocksPerGroup * blockSize) / inodeSize);
                if (super.InodesPerGroup < 8)
                {
                    super.InodesPerGroup = 8;
                }

                super.InodesPerGroup &= ~7u;
                inodeBlocksPerGroup = (int)(((long)super.InodesPerGroup * inodeSize + blockSize - 1) / blockSize);
                if ((ulong)super.InodesPerGroup * (ulong)groupCount > uint.MaxValue)
                {
                    ipg--;
                    continue;
                }

                super.InodesCount = super.InodesPerGroup * (uint)groupCount;
                if (super.InodesCount < super.FirstIno + 1)
                {
                    ipg += 8;
                    continue;
                }

                inodesPerGroup = super.InodesPerGroup;
                break;
            }

            long reservedGdt = 0;
            if (features.HasResizeInode)
            {
                long maxBlocks = 0xFFFFFFFFL;
                if (super.BlocksCount < maxBlocks / 1024)
                {
                    maxBlocks = super.BlocksCount * 1024;
                }

                var rsvGroups = DivCeil(maxBlocks - super.FirstDataBlock, super.BlocksPerGroup);
                var gdpb = blockSize / descSize;
                var rsvGdb = DivCeil(rsvGroups, gdpb) - descBlocks;
                if (rsvGdb > blockSize / 4)
                {
                    rsvGdb = blockSize / 4;
                }

                reservedGdt = Math.Max(0, rsvGdb);
            }

            super.ReservedGdtBlocks = (ushort)reservedGdt;
            if (super.ReservedGdtBlocks > blockSize / 4)
            {
                throw new InvalidOperationException("Reserved GDT blocks exceed the limit.");
            }

            if (super.ReservedGdtBlocks + descBlocks > (super.BlocksPerGroup * 3 / 4))
            {
                throw new NotSupportedException("The requested geometry requires meta_bg, which the planner does not support.");
            }

            long overhead = 3L + inodeBlocksPerGroup + super.ReservedGdtBlocks;
            overhead += descBlocks;
            if (overhead > super.BlocksPerGroup)
            {
                throw new InvalidOperationException("Too many inodes requested for the block group.");
            }

            overhead = 2L + inodeBlocksPerGroup;
            var hasBg = features.HasSparseSuper2 || BgHasSuperForSuper(super, groupCount - 1);
            if (hasBg)
            {
                overhead += 1 + descBlocks + super.ReservedGdtBlocks;
            }

            var rem = (uint)((super.BlocksCount - super.FirstDataBlock) % super.BlocksPerGroup);
            if (groupCount == 1 && rem != 0 && rem < overhead)
            {
                throw new InvalidOperationException("Filesystem is too small for its metadata.");
            }

            if (rem != 0 && rem < overhead + 50)
            {
                if (currentBlocks <= rem)
                {
                    throw new InvalidOperationException("Filesystem is too small for its metadata.");
                }

                currentBlocks -= rem;
                paramRBlocks = (long)(reservedRatio * currentBlocks / 100.0);
                if (paramRBlocks >= currentBlocks)
                {
                    throw new InvalidOperationException("Reserved blocks count must be smaller than the filesystem size.");
                }

                continue;
            }

            break;
        }

        super.FreeInodesCount = super.InodesCount;
        super.KbytesWritten = features.HasFlexBg || features.HasHugeFile || features.HasGdtCsum
            || features.HasDirNlink || features.HasMetadataCsum || features.HasExtraIsize ? 1UL : 0UL;
        var groupDescriptors = new Ext4PlannerGroupDescriptor[groupCount];
        for (var i = 0; i < groupCount; i++)
        {
            groupDescriptors[i] = new Ext4PlannerGroupDescriptor();
        }

        var fs = new Ext4PlannerFileSystem(super, groupDescriptors, inodeBlocksPerGroup, inodeSize, descSize, descBlocks, super.FirstIno, 0, now);
        long freeBlocks = 0;
        var csumFlag = fs.HasGroupDescCsum;
        var reservedInos = super.FirstIno;
        for (var i = 0; i < groupCount; i++)
        {
            fs.ReserveSuperAndBgd(i);
            var numblocks = fs.CountUsedBlocks(fs.GroupFirstBlock(i), fs.GroupLastBlock(i));
            var gd = fs.GroupDescriptors[i];
            if (csumFlag)
            {
                if (i != groupCount - 1 && numblocks == 0)
                {
                    gd.Flags |= Ext4PlannerConstants.BgBlockUninit;
                }

                gd.Flags |= Ext4PlannerConstants.BgInodeUninit;
                var inodes = super.InodesPerGroup;
                if (reservedInos != 0)
                {
                    if (inodes > reservedInos)
                    {
                        inodes -= reservedInos;
                        reservedInos = 0;
                    }
                    else
                    {
                        reservedInos -= inodes;
                        inodes = 0;
                    }
                }

                gd.ItableUnused = inodes;
            }

            if (super.LogGroupsPerFlex == 0)
            {
                numblocks += 2 + inodeBlocksPerGroup;
            }

            var grpFreeBlocks = fs.GroupBlocksCount(i) - numblocks;
            freeBlocks += grpFreeBlocks;
            gd.FreeBlocksCount = grpFreeBlocks;
            gd.FreeInodesCount = super.InodesPerGroup;
            gd.UsedDirsCount = 0;
            fs.SetGroupDescCsum(i);
        }

        super.FreeBlocksCount = freeBlocks;
        super.Flags |= Ext4PlannerConstants.FlagsSignedHash;
        fs.MarkSuperDirty();
        fs.MarkBbDirty();
        fs.MarkIbDirty();

        if (features.HasJournal)
        {
            if (options.JournalBlocks > 0)
            {
                journalBlocks = options.JournalBlocks;
                if ((uint)journalBlocks > super.FreeBlocksCount / 2)
                {
                    throw new InvalidOperationException("Total journal size is too big for the filesystem.");
                }
            }
            else
            {
                journalBlocks = DefaultJournalSize(super.BlocksCount);
                if (journalBlocks < 0)
                {
                    throw new NotSupportedException("Filesystem is too small for a journal; disable has_journal for a journal-less layout.");
                }
            }
        }
        else
        {
            journalBlocks = 0;
        }

        if (!features.HasSparseSuper2)
        {
            Array.Clear(super.BackupBgs);
        }

        fs.RecordZapSector(6);
        super.Uuid = (byte[])options.Uuid.Clone();
        if (features.HasCsumSeed)
        {
            super.ChecksumSeed = Crc32c.Compute(options.Uuid, 0xFFFFFFFFu);
        }

        fs.CsumSeed = features.HasCsumSeed
            ? super.ChecksumSeed
            : features.HasMetadataCsum || features.HasIncompat(Ext4PlannerConstants.IncompatEaInode)
                ? Crc32c.Compute(options.Uuid, 0xFFFFFFFFu)
                : 0;
        if (features.HasMetadataCsum)
        {
            super.ChecksumType = 1;
        }

        super.HashSeed = (byte[])options.HashSeed.Clone();
        super.DefHashVersion = 1;
        super.MaxMntCount = -1;
        var labelBytes = System.Text.Encoding.UTF8.GetBytes(options.VolumeLabel ?? string.Empty);
        Array.Clear(super.VolumeName, 0, super.VolumeName.Length);
        Array.Copy(labelBytes, super.VolumeName, Math.Min(labelBytes.Length, super.VolumeName.Length));
        var mountBytes = System.Text.Encoding.UTF8.GetBytes(options.MountPoint ?? string.Empty);
        Array.Clear(super.LastMounted, 0, super.LastMounted.Length);
        Array.Copy(mountBytes, super.LastMounted, Math.Min(mountBytes.Length, super.LastMounted.Length));
        _ = inodesPerGroup;
        return fs;
    }
}