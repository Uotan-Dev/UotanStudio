namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Fixed on-disk geometry and constants of the F2FS format, restricted to 4 KiB blocks with one segment per section and one section per zone.
/// <para>F2FS 格式的固定磁盘几何与常量，限定为 4 KiB 块、每 section 一个 segment、每 zone 一个 section。</para>
/// </summary>
internal static class F2fsPlannerConstants
{
    internal const int BlockSize = 4096;

    internal const int BlockSizeBits = 12;

    internal const int SectorSize = 512;

    internal const int SectorsPerBlock = 8;

    internal const int BlocksPerSegment = 512;

    internal const int BlocksPerSegmentBits = 9;

    internal const int SegmentSize = BlockSize * BlocksPerSegment;

    internal const int SegmentsPerSection = 1;

    internal const int SectionsPerZone = 1;

    internal const int SuperblockOffset = 1024;

    internal const int SuperblockSize = 3072;

    internal const int SuperblockMagicOffset = 0;

    internal const int SuperblockChecksumOffset = 3068;

    internal const int VolumeNameChars = 512;

    internal const int MaxExtensions = 64;

    internal const int ExtensionLength = 8;

    internal const int VersionLength = 256;

    internal const int VersionNameLength = 252;

    internal const int MaxPathLength = 64;

    internal const int MaxDevices = 8;

    internal const int MaxQuotas = 3;

    internal const int QuotaUsrBit = 1;

    internal const int QuotaGrpBit = 2;

    internal const int QuotaPrjBit = 4;

    internal const int QuotaDataBlocks = 2;

    internal const int QuotaFileSize = 1024 * 6;

    internal const int QuotaInfoOffset = 8;

    internal const int QuotaBlockOffset = 5136;

    internal const uint QuotaGraceSeconds = 604800;

    internal const int CheckpointSize = 4096;

    internal const int CheckpointBitmapOffset = 192;

    internal const int CheckpointMinimumChecksumOffset = 192;

    internal const int CheckpointChecksumOffset = 4092;

    internal const int MinNatBitmapSize = 64;

    internal const int MaximumBitmapSizeInCheckpoint = 3900;

    internal const int MaximumSitBitmapSizeInCheckpoint = MaximumBitmapSizeInCheckpoint - MinNatBitmapSize;

    internal const int MaximumSitBitmapSize = 298 * BlocksPerSegment / 8;

    internal const int DefaultNatEntryRatio = 20;

    internal const int NatBitsBytesShift = 5;

    internal const int SitEntryPerBlock = 55;

    internal const int SitValidMapSize = 64;

    internal const int SitEntrySize = 74;

    internal const int NatEntryPerBlock = 455;

    internal const int NatEntrySize = 9;

    internal const int SummaryEntrySize = 7;

    internal const int SummaryEntriesPerBlock = 512;

    internal const int SummaryFooterSize = 5;

    internal const int SummaryJournalSize = BlockSize - SummaryFooterSize - SummaryEntriesPerBlock * SummaryEntrySize;

    internal const int MaxCachedSummaries = 8;

    internal const int NatJournalEntries = (SummaryJournalSize - 2) / 13;

    internal const int SitJournalEntries = (SummaryJournalSize - 2) / 78;

    internal const int NrCursegTypes = 6;

    internal const int NrCursegDataTypes = 3;

    internal const int NrCursegNodeTypes = 3;

    internal const int MaxActiveLogs = 16;

    internal const int MaxActiveNodeLogs = 8;

    internal const int MaxActiveDataLogs = 8;

    internal const int F2fsMinSegments = 9;

    internal const long F2fsMaxSegments = (16L * 1024 * 1024) / 2;

    internal const long MaximumDeviceBytes = F2fsMaxSegments * 2 * 1024 * 1024;

    internal const int NodeSize = 4096;

    internal const int NodeFooterOffset = 4072;

    internal const int NodeFooterSize = 24;

    internal const int InodeAddrOffset = 360;

    internal const int DefAddrsPerInode = 923;

    internal const int DefNidsPerInode = 5;

    internal const int ExtraIsizeOffset = 360;

    internal const int InodeChecksumOffset = 368;

    internal const int InodeProjIdOffset = 364;

    internal const int InodeCrtimeOffset = 372;

    internal const int InodeComprBlocksOffset = 384;

    internal const int InodeExtraEndOffset = 396;

    internal const int InodeGenerationOffset = 68;

    internal const int InodeNameOffset = 92;

    internal const int InodeNameLength = 255;

    internal const int FooterNidOffset = 4072;

    internal const int FooterInoOffset = 4076;

    internal const int FooterFlagOffset = 4080;

    internal const int FooterCpVersionOffset = 4084;

    internal const int FooterNextBlkaddrOffset = 4092;

    internal const int DentrySlotsPerBlock = 214;

    internal const int DentrySize = 11;

    internal const int DentrySlotLength = 8;

    internal const int DentryBitmapSize = 27;

    internal const int DentryReservedSize = 3;

    internal const int DentryEntriesOffset = DentryBitmapSize + DentryReservedSize;

    internal const int DentryNamesOffset = DentryEntriesOffset + DentrySlotsPerBlock * DentrySize;

    internal const ushort ModeRootDirectory = 0x41ED;

    internal const ushort ModeQuotaFile = 0x8180;

    internal const ushort ModeLostFound = 0x41C0;

    internal const uint InodeFlagImmutable = 0x10;

    internal const uint InodeFlagNoAtime = 0x80;

    internal const byte InlineExtraAttr = 0x20;

    internal const byte FileTypeRegularFile = 1;

    internal const byte FileTypeDirectory = 2;

    internal const string LostFoundName = "lost+found";

    internal const uint RootIno = 3;

    internal const uint NodeIno = 1;

    internal const uint MetaIno = 2;

    internal const int FirstFreeNid = 4;

    internal const uint SuperblockMagic = 0xF2F52010u;

    internal const ushort SuperblockMajorVersion = 1;

    internal const ushort SuperblockMinorVersion = 16;

    internal const uint UintMax = uint.MaxValue;

    internal const uint UintAllOnesCrcSeed = 0xFFFFFFFFu;

    internal const uint FakeSeedCheckpointVersion = 0x7A21C57Fu;

    internal const ushort EncodingUtf8 = 1;

    internal const ushort EncodingStrictModeFlag = 1;

    internal const ulong ReadOnlyZoneAlignStartOffset = 2UL * BlockSize;

    internal static readonly uint[] QuotaMagics = [0xD9C01F11u, 0xD9C01927u, 0xD9C03F14u];

    internal static readonly string[] DefaultMediaExtensions =
    [
        "mp", "wm", "og", "jp", "avi", "m4v", "m4p", "mkv", "mov", "webm",
        "wav", "m4a", "3gp", "opus", "flac", "gif", "png", "svg", "webp",
        "jar", "deb", "iso", "gz", "xz", "zst", "pdf", "pyc", "ttc", "ttf", "exe",
        "apk", "cnt", "exo", "odex", "vdex", "so",
    ];

    internal static readonly string[] DefaultHotExtensions = ["db", "vmdk", "vdi", "qcow2"];

    internal static readonly string[] DefaultAndroidHotExtensions = ["db"];
}