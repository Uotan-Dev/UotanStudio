using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Mutable in-memory model of the on-disk ext4 superblock used by the planner.
/// <para>规划器使用的可变内存 ext4 超级块模型，与磁盘结构一一对应。</para></summary>
internal sealed class Ext4PlannerSuperBlock
{
    public uint InodesCount { get; set; }
    public uint BlocksCountLow { get; set; }
    public long BlocksCount
    {
        get => ((long)BlocksCountHigh << 32) | BlocksCountLow;
        set
        {
            BlocksCountLow = (uint)value;
            BlocksCountHigh = (uint)(value >> 32);
        }
    }
    public uint RBlocksCountLow { get; set; }
    public long RBlocksCount
    {
        get => ((long)RBlocksCountHigh << 32) | RBlocksCountLow;
        set
        {
            RBlocksCountLow = (uint)value;
            RBlocksCountHigh = (uint)(value >> 32);
        }
    }
    public uint FreeBlocksCountLow { get; set; }
    public long FreeBlocksCount
    {
        get => ((long)FreeBlocksCountHigh << 32) | FreeBlocksCountLow;
        set
        {
            FreeBlocksCountLow = (uint)value;
            FreeBlocksCountHigh = (uint)(value >> 32);
        }
    }
    public uint FreeInodesCount { get; set; }
    public uint FirstDataBlock { get; set; }
    public uint LogBlockSize { get; set; }
    public uint LogClusterSize { get; set; }
    public uint BlocksPerGroup { get; set; }
    public uint ClustersPerGroup { get; set; }
    public uint InodesPerGroup { get; set; }
    public uint Mtime { get; set; }
    public uint Wtime { get; set; }
    public byte WtimeHigh { get; set; }
    public ushort MntCount { get; set; }
    public short MaxMntCount { get; set; }
    public ushort Magic { get; set; }
    public ushort State { get; set; }
    public ushort Errors { get; set; }
    public ushort MinorRevLevel { get; set; }
    public uint Lastcheck { get; set; }
    public uint Checkinterval { get; set; }
    public uint CreatorOs { get; set; }
    public uint RevLevel { get; set; }
    public ushort DefResuid { get; set; }
    public ushort DefResgid { get; set; }
    public uint FirstIno { get; set; }
    public ushort InodeSize { get; set; }
    public ushort BlockGroupNr { get; set; }
    public uint FeatureCompat { get; set; }
    public uint FeatureIncompat { get; set; }
    public uint FeatureRoCompat { get; set; }
    public byte[] Uuid { get; set; } = new byte[16];
    public byte[] VolumeName { get; set; } = new byte[16];
    public byte[] LastMounted { get; set; } = new byte[64];
    public uint AlgorithmUsageBitmap { get; set; }
    public byte PreallocBlocks { get; set; }
    public byte PreallocDirBlocks { get; set; }
    public ushort ReservedGdtBlocks { get; set; }
    public byte[] JournalUuid { get; set; } = new byte[16];
    public uint JournalInum { get; set; }
    public uint JournalDev { get; set; }
    public uint LastOrphan { get; set; }
    public byte[] HashSeed { get; set; } = new byte[16];
    public byte DefHashVersion { get; set; }
    public byte JnlBackupType { get; set; }
    public ushort DescSize { get; set; }
    public uint DefaultMountOpts { get; set; }
    public uint FirstMetaBg { get; set; }
    public uint MkfsTime { get; set; }
    public uint[] JnlBlocks { get; } = new uint[17];
    public uint BlocksCountHigh { get; set; }
    public uint RBlocksCountHigh { get; set; }
    public uint FreeBlocksCountHigh { get; set; }
    public ushort MinExtraIsize { get; set; }
    public ushort WantExtraIsize { get; set; }
    public uint Flags { get; set; }
    public ushort RaidStride { get; set; }
    public ushort MmpUpdateInterval { get; set; }
    public ulong MmpBlock { get; set; }
    public uint RaidStripeWidth { get; set; }
    public byte LogGroupsPerFlex { get; set; }
    public byte ChecksumType { get; set; }
    public byte EncryptionLevel { get; set; }
    public byte ReservedPad { get; set; }
    public ulong KbytesWritten { get; set; }
    public uint SnapshotInum { get; set; }
    public uint SnapshotId { get; set; }
    public ulong SnapshotRBlocksCount { get; set; }
    public uint SnapshotList { get; set; }
    public uint ErrorCount { get; set; }
    public uint FirstErrorTime { get; set; }
    public uint FirstErrorIno { get; set; }
    public ulong FirstErrorBlock { get; set; }
    public byte[] FirstErrorFunc { get; set; } = new byte[32];
    public uint FirstErrorLine { get; set; }
    public uint LastErrorTime { get; set; }
    public uint LastErrorIno { get; set; }
    public uint LastErrorLine { get; set; }
    public ulong LastErrorBlock { get; set; }
    public byte[] LastErrorFunc { get; set; } = new byte[32];
    public byte[] MountOpts { get; set; } = new byte[64];
    public uint UsrQuotaInum { get; set; }
    public uint GrpQuotaInum { get; set; }
    public uint OverheadClusters { get; set; }
    public uint[] BackupBgs { get; } = new uint[2];
    public byte[] EncryptAlgos { get; set; } = new byte[4];
    public byte[] EncryptPwSalt { get; set; } = new byte[16];
    public uint LpfIno { get; set; }
    public uint PrjQuotaInum { get; set; }
    public uint ChecksumSeed { get; set; }
    public byte MtimeHigh { get; set; }
    public byte MkfsTimeHigh { get; set; }
    public byte LastcheckHigh { get; set; }
    public byte FirstErrorTimeHigh { get; set; }
    public byte LastErrorTimeHigh { get; set; }
    public byte FirstErrorErrcode { get; set; }
    public byte LastErrorErrcode { get; set; }
    public ushort Encoding { get; set; }
    public ushort EncodingFlags { get; set; }
    public uint OrphanFileInum { get; set; }
    public uint Checksum { get; set; }


    public void SetMkfsTime(long seconds)
    {
        MkfsTime = (uint)seconds;
        MkfsTimeHigh = (byte)((seconds >> 32) & Ext4PlannerConstants.Ext4EpochMask);
    }

    public void SetLastcheck(long seconds)
    {
        Lastcheck = (uint)seconds;
        LastcheckHigh = (byte)((seconds >> 32) & Ext4PlannerConstants.Ext4EpochMask);
    }

    public void SetWtime(long seconds)
    {
        Wtime = (uint)seconds;
        WtimeHigh = (byte)((seconds >> 32) & Ext4PlannerConstants.Ext4EpochMask);
    }

    /// <summary>Serializes the superblock into a 1024-byte buffer without computing its checksum.
    /// <para>将超级块序列化到 1024 字节缓冲区，不计算校验和。</para></summary>
    public void WriteTo(Span<byte> dest, ushort blockGroupNr)
    {
        dest[..Ext4PlannerConstants.SuperblockSize].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x000..], InodesCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x004..], BlocksCountLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x008..], RBlocksCountLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x00C..], FreeBlocksCountLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x010..], FreeInodesCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x014..], FirstDataBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x018..], LogBlockSize);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x01C..], LogClusterSize);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x020..], BlocksPerGroup);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x024..], ClustersPerGroup);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x028..], InodesPerGroup);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x02C..], Mtime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x030..], Wtime);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x034..], MntCount);
        BinaryPrimitives.WriteInt16LittleEndian(dest[0x036..], MaxMntCount);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x038..], Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x03A..], State);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x03C..], Errors);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x03E..], MinorRevLevel);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x040..], Lastcheck);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x044..], Checkinterval);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x048..], CreatorOs);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x04C..], RevLevel);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x050..], DefResuid);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x052..], DefResgid);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x054..], FirstIno);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x058..], InodeSize);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x05A..], blockGroupNr);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x05C..], FeatureCompat);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x060..], FeatureIncompat);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x064..], FeatureRoCompat);
        Uuid.AsSpan(0, 16).CopyTo(dest[0x068..]);
        VolumeName.AsSpan(0, 16).CopyTo(dest[0x078..]);
        LastMounted.AsSpan(0, 64).CopyTo(dest[0x088..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x0C8..], AlgorithmUsageBitmap);
        dest[0x0CC] = PreallocBlocks;
        dest[0x0CD] = PreallocDirBlocks;
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x0CE..], ReservedGdtBlocks);
        JournalUuid.AsSpan(0, 16).CopyTo(dest[0x0D0..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x0E0..], JournalInum);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x0E4..], JournalDev);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x0E8..], LastOrphan);
        HashSeed.AsSpan(0, 16).CopyTo(dest[0x0EC..]);
        dest[0x0FC] = DefHashVersion;
        dest[0x0FD] = JnlBackupType;
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x0FE..], DescSize);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x100..], DefaultMountOpts);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x104..], FirstMetaBg);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x108..], MkfsTime);
        for (var i = 0; i < 17; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(dest[(0x10C + (i * 4))..], JnlBlocks[i]);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x150..], BlocksCountHigh);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x154..], RBlocksCountHigh);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x158..], FreeBlocksCountHigh);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x15C..], MinExtraIsize);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x15E..], WantExtraIsize);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x160..], Flags);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x164..], RaidStride);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x166..], MmpUpdateInterval);
        BinaryPrimitives.WriteUInt64LittleEndian(dest[0x168..], MmpBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x170..], RaidStripeWidth);
        dest[0x174] = LogGroupsPerFlex;
        dest[0x175] = ChecksumType;
        dest[0x176] = EncryptionLevel;
        dest[0x177] = ReservedPad;
        BinaryPrimitives.WriteUInt64LittleEndian(dest[0x178..], KbytesWritten);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x180..], SnapshotInum);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x184..], SnapshotId);
        BinaryPrimitives.WriteUInt64LittleEndian(dest[0x188..], SnapshotRBlocksCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x190..], SnapshotList);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x194..], ErrorCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x198..], FirstErrorTime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x19C..], FirstErrorIno);
        BinaryPrimitives.WriteUInt64LittleEndian(dest[0x1A0..], FirstErrorBlock);
        FirstErrorFunc.AsSpan(0, 32).CopyTo(dest[0x1A8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x1C8..], FirstErrorLine);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x1CC..], LastErrorTime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x1D0..], LastErrorIno);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x1D4..], LastErrorLine);
        BinaryPrimitives.WriteUInt64LittleEndian(dest[0x1D8..], LastErrorBlock);
        LastErrorFunc.AsSpan(0, 32).CopyTo(dest[0x1E0..]);
        MountOpts.AsSpan(0, 64).CopyTo(dest[0x200..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x240..], UsrQuotaInum);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x244..], GrpQuotaInum);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x248..], OverheadClusters);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x24C..], BackupBgs[0]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x250..], BackupBgs[1]);
        EncryptAlgos.AsSpan(0, 4).CopyTo(dest[0x254..]);
        EncryptPwSalt.AsSpan(0, 16).CopyTo(dest[0x258..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x268..], LpfIno);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x26C..], PrjQuotaInum);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x270..], ChecksumSeed);
        dest[0x274] = WtimeHigh;
        dest[0x275] = MtimeHigh;
        dest[0x276] = MkfsTimeHigh;
        dest[0x277] = LastcheckHigh;
        dest[0x278] = FirstErrorTimeHigh;
        dest[0x279] = LastErrorTimeHigh;
        dest[0x27A] = FirstErrorErrcode;
        dest[0x27B] = LastErrorErrcode;
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x27C..], Encoding);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x27E..], EncodingFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x280..], OrphanFileInum);
        if ((FeatureRoCompat & Ext4PlannerConstants.RoCompatMetadataCsum) != 0)
        {
            Checksum = Ext4PlannerChecksums.SuperblockChecksum(dest);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x3FC..], Checksum);
    }
}