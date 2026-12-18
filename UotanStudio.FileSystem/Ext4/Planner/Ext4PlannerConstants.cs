namespace UotanStudio.FileSystem.Ext4.Planner;

internal enum Ext4PlannerFeature
{
    DirPrealloc,
    HasJournal,
    ExtAttr,
    ResizeInode,
    DirIndex,
    SparseSuper2,
    FastCommit,
    OrphanFile,
    SparseSuper,
    LargeFile,
    HugeFile,
    GdtCsum,
    DirNlink,
    ExtraIsize,
    Quota,
    Bigalloc,
    MetadataCsum,
    ReadOnly,
    Project,
    OrphanPresent,
    Filetype,
    JournalNeedsRecovery,
    MetaBg,
    Extents,
    Bit64,
    Mmp,
    FlexBg,
    EaInode,
    CsumSeed,
    Largedir,
    InlineData,
    Encrypt,
    Casefold,
    Verity,
    SharedBlocks,
}

internal static class Ext4PlannerConstants
{
    internal const int SuperblockOffset = 1024;
    internal const int SuperblockSize = 1024;
    internal const ushort SuperblockMagic = 0xEF53;
    internal const ushort ValidFsState = 0x0001;
    internal const ushort ErrorContinue = 1;
    internal const int DynamicRevision = 1;
    internal const int GoodOldInodeSize = 128;
    internal const uint GoodOldFirstIno = 11;
    internal const int LinuxCreatorOs = 0;
    internal const ushort DefaultInodeSize = 256;
    internal const int LargeInodeStructSize = 160;
    internal const int ExtentHeaderSize = 12;
    internal const int ExtentEntrySize = 12;
    internal const int DirEntryHeaderSize = 8;
    internal const int DirEntryTailSize = 12;
    internal const ushort ExtentMagic = 0xF30A;
    internal const int RootInode = 2;
    internal const int BadInode = 1;
    internal const int ResizeInode = 7;
    internal const int JournalInode = 8;
    internal const int NdirBlocks = 12;
    internal const int DindBlock = 13;
    internal const int NBlocks = 15;
    internal const int MinJournalBlocks = 1024;
    internal const int MaxJournalBlocks = 10240000;
    internal const uint OrphanBlockMagic = 0x0B10CA04;
    internal const uint ExtentsFlag = 0x00080000;
    internal const uint InlineDataFlag = 0x10000000;
    internal const uint IndexFlag = 0x00001000;
    internal const uint LinuxSIfDir = 0x4000;
    internal const uint LinuxSIfReg = 0x8000;
    internal const uint ModePermissionMask = 0xFFFF;
    internal const ushort BgInodeUninit = 0x0001;
    internal const ushort BgBlockUninit = 0x0002;
    internal const ushort BgInodeZeroed = 0x0004;
    internal const ushort FiletypeDir = 2;
    internal const ushort FiletypeRegFile = 1;
    internal const ushort FiletypeSymlink = 7;
    internal const byte DirNameLenCsumHigh = 0xDE;
    internal const byte DirNameLenCsumLow = 0x00;
    internal const int Ext4EpochBits = 2;
    internal const uint Ext4EpochMask = 0x3;
    internal const int Ext4NsecShift = 2;
    internal const int JournalSuperblockBlockIndex = 1;
    internal const uint Jbd2MagicNumber = 0xC03B3998;
    internal const uint Jbd2SuperblockV1 = 3;
    internal const uint Jbd2SuperblockV2 = 4;
    internal const int JnlBackupBlocks = 1;
    internal const int BlockBitmapOffset = 0;
    internal const int InodeBitmapOffset = 4;
    internal const int InodeTableOffset = 8;
    internal const int DescSize64 = 64;
    internal const int DescSize32 = 32;
    internal const int FlexBgDefaultSize = 16;
    internal const int ReservedRatioPercent = 5;

    internal const uint CompatDirPrealloc = 0x0001;
    internal const uint CompatImagicInodes = 0x0002;
    internal const uint CompatHasJournal = 0x0004;
    internal const uint CompatExtAttr = 0x0008;
    internal const uint CompatResizeInode = 0x0010;
    internal const uint CompatDirIndex = 0x0020;
    internal const uint CompatLazyBg = 0x0040;
    internal const uint CompatExcludeInode = 0x0080;
    internal const uint CompatExcludeBitmap = 0x0100;
    internal const uint CompatSparseSuper2 = 0x0200;
    internal const uint CompatFastCommit = 0x0400;
    internal const uint CompatStableInodes = 0x0800;
    internal const uint CompatOrphanFile = 0x1000;

    internal const uint IncompatCompression = 0x0001;
    internal const uint IncompatFiletype = 0x0002;
    internal const uint IncompatRecover = 0x0004;
    internal const uint IncompatJournalDev = 0x0008;
    internal const uint IncompatMetaBg = 0x0010;
    internal const uint IncompatExtents = 0x0040;
    internal const uint Incompat64Bit = 0x0080;
    internal const uint IncompatMmp = 0x0100;
    internal const uint IncompatFlexBg = 0x0200;
    internal const uint IncompatEaInode = 0x0400;
    internal const uint IncompatDirdata = 0x1000;
    internal const uint IncompatCsumSeed = 0x2000;
    internal const uint IncompatLargedir = 0x4000;
    internal const uint IncompatInlineData = 0x8000;
    internal const uint IncompatEncrypt = 0x10000;
    internal const uint IncompatCasefold = 0x20000;

    internal const uint RoCompatSparseSuper = 0x0001;
    internal const uint RoCompatLargeFile = 0x0002;
    internal const uint RoCompatBtreeDir = 0x0004;
    internal const uint RoCompatHugeFile = 0x0008;
    internal const uint RoCompatGdtCsum = 0x0010;
    internal const uint RoCompatDirNlink = 0x0020;
    internal const uint RoCompatExtraIsize = 0x0040;
    internal const uint RoCompatQuota = 0x0100;
    internal const uint RoCompatBigalloc = 0x0200;
    internal const uint RoCompatMetadataCsum = 0x0400;
    internal const uint RoCompatReplica = 0x0800;
    internal const uint RoCompatReadOnly = 0x1000;
    internal const uint RoCompatProject = 0x2000;
    internal const uint RoCompatSharedBlocks = 0x4000;
    internal const uint RoCompatVerity = 0x8000;
    internal const uint RoCompatOrphanPresent = 0x10000;

    internal const uint FlagsSignedHash = 0x0001;
    internal const uint FlagsUnsignedHash = 0x0002;

    internal const uint FeatureCompatMask = CompatDirPrealloc | CompatHasJournal | CompatExtAttr | CompatResizeInode | CompatDirIndex | CompatSparseSuper2 | CompatFastCommit | CompatOrphanFile;
    internal const uint FeatureIncompatMask = IncompatFiletype | IncompatRecover | IncompatJournalDev | IncompatMetaBg | IncompatExtents | Incompat64Bit | IncompatMmp | IncompatFlexBg | IncompatEaInode | IncompatCsumSeed | IncompatLargedir | IncompatInlineData | IncompatEncrypt | IncompatCasefold;
    internal const uint FeatureRoCompatMask = RoCompatSparseSuper | RoCompatLargeFile | RoCompatHugeFile | RoCompatGdtCsum | RoCompatDirNlink | RoCompatExtraIsize | RoCompatQuota | RoCompatBigalloc | RoCompatMetadataCsum | RoCompatReadOnly | RoCompatProject | RoCompatSharedBlocks | RoCompatVerity | RoCompatOrphanPresent;

    internal const uint FixedCompatFeatures = CompatHasJournal | CompatExtAttr | CompatDirIndex;
    internal const uint FixedIncompatFeatures = IncompatFiletype | IncompatExtents;
    internal const uint FixedRoCompatFeatures = RoCompatSparseSuper | RoCompatLargeFile | RoCompatHugeFile | RoCompatGdtCsum | RoCompatDirNlink | RoCompatExtraIsize;

    internal static uint FeatureBit(Ext4PlannerFeature feature) => feature switch
    {
        Ext4PlannerFeature.DirPrealloc => CompatDirPrealloc,
        Ext4PlannerFeature.HasJournal => CompatHasJournal,
        Ext4PlannerFeature.ExtAttr => CompatExtAttr,
        Ext4PlannerFeature.ResizeInode => CompatResizeInode,
        Ext4PlannerFeature.DirIndex => CompatDirIndex,
        Ext4PlannerFeature.SparseSuper2 => CompatSparseSuper2,
        Ext4PlannerFeature.FastCommit => CompatFastCommit,
        Ext4PlannerFeature.OrphanFile => CompatOrphanFile,
        Ext4PlannerFeature.SparseSuper => RoCompatSparseSuper,
        Ext4PlannerFeature.LargeFile => RoCompatLargeFile,
        Ext4PlannerFeature.HugeFile => RoCompatHugeFile,
        Ext4PlannerFeature.GdtCsum => RoCompatGdtCsum,
        Ext4PlannerFeature.DirNlink => RoCompatDirNlink,
        Ext4PlannerFeature.ExtraIsize => RoCompatExtraIsize,
        Ext4PlannerFeature.Quota => RoCompatQuota,
        Ext4PlannerFeature.Bigalloc => RoCompatBigalloc,
        Ext4PlannerFeature.MetadataCsum => RoCompatMetadataCsum,
        Ext4PlannerFeature.ReadOnly => RoCompatReadOnly,
        Ext4PlannerFeature.Project => RoCompatProject,
        Ext4PlannerFeature.SharedBlocks => RoCompatSharedBlocks,
        Ext4PlannerFeature.Verity => RoCompatVerity,
        Ext4PlannerFeature.OrphanPresent => RoCompatOrphanPresent,
        Ext4PlannerFeature.Filetype => IncompatFiletype,
        Ext4PlannerFeature.JournalNeedsRecovery => IncompatRecover,
        Ext4PlannerFeature.MetaBg => IncompatMetaBg,
        Ext4PlannerFeature.Extents => IncompatExtents,
        Ext4PlannerFeature.Bit64 => Incompat64Bit,
        Ext4PlannerFeature.Mmp => IncompatMmp,
        Ext4PlannerFeature.FlexBg => IncompatFlexBg,
        Ext4PlannerFeature.EaInode => IncompatEaInode,
        Ext4PlannerFeature.CsumSeed => IncompatCsumSeed,
        Ext4PlannerFeature.Largedir => IncompatLargedir,
        Ext4PlannerFeature.InlineData => IncompatInlineData,
        Ext4PlannerFeature.Encrypt => IncompatEncrypt,
        Ext4PlannerFeature.Casefold => IncompatCasefold,
        _ => 0,
    };
}