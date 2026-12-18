namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal static class Ext4MaintenanceConstants
{
    internal const ushort SuperblockMagic = 0xEF53;
    internal const int SuperblockOffset = 1024;
    internal const int SuperblockSize = 1024;
    internal const int MinimumImageBytes = 2048;

    internal const uint CompatDirPrealloc = 0x0001;
    internal const uint CompatHasJournal = 0x0004;
    internal const uint CompatExtAttr = 0x0008;
    internal const uint CompatResizeInode = 0x0010;
    internal const uint CompatDirIndex = 0x0020;
    internal const uint CompatSparseSuper2 = 0x0200;
    internal const uint CompatFastCommit = 0x0400;
    internal const uint CompatOrphanFile = 0x1000;

    internal const uint IncompatFiletype = 0x0002;
    internal const uint IncompatRecover = 0x0004;
    internal const uint IncompatJournalDev = 0x0008;
    internal const uint IncompatMetaBg = 0x0010;
    internal const uint IncompatExtents = 0x0040;
    internal const uint Incompat64Bit = 0x0080;
    internal const uint IncompatMmp = 0x0100;
    internal const uint IncompatFlexBg = 0x0200;
    internal const uint IncompatEaInode = 0x0400;
    internal const uint IncompatCsumSeed = 0x2000;
    internal const uint IncompatLargedir = 0x4000;
    internal const uint IncompatInlineData = 0x8000;
    internal const uint IncompatEncrypt = 0x10000;
    internal const uint IncompatCasefold = 0x20000;

    internal const uint RoCompatSparseSuper = 0x0001;
    internal const uint RoCompatLargeFile = 0x0002;
    internal const uint RoCompatHugeFile = 0x0008;
    internal const uint RoCompatGdtCsum = 0x0010;
    internal const uint RoCompatDirNlink = 0x0020;
    internal const uint RoCompatExtraIsize = 0x0040;
    internal const uint RoCompatQuota = 0x0100;
    internal const uint RoCompatBigalloc = 0x0200;
    internal const uint RoCompatMetadataCsum = 0x0400;
    internal const uint RoCompatReadOnly = 0x1000;
    internal const uint RoCompatProject = 0x2000;
    internal const uint RoCompatSharedBlocks = 0x4000;
    internal const uint RoCompatVerity = 0x8000;
    internal const uint RoCompatOrphanPresent = 0x10000;

    internal const ushort StateValid = 0x0001;
    internal const ushort StateError = 0x0002;
    internal const ushort StateOrphanRecovery = 0x0004;

    internal const ushort GroupFlagInodeUninit = 0x0001;
    internal const ushort GroupFlagBlockUninit = 0x0002;
    internal const ushort GroupFlagInodeZeroed = 0x0004;

    internal const uint InodeFlagIndex = 0x0000_1000;
    internal const uint InodeFlagExtents = 0x0008_0000;
    internal const uint InodeFlagInlineData = 0x1000_0000;
    internal const uint InodeFlagEaInode = 0x0020_0000;

    internal const ushort ModeFormatMask = 0xF000;
    internal const ushort ModeFifo = 0x1000;
    internal const ushort ModeCharacterDevice = 0x2000;
    internal const ushort ModeDirectory = 0x4000;
    internal const ushort ModeBlockDevice = 0x6000;
    internal const ushort ModeRegularFile = 0x8000;
    internal const ushort ModeSymbolicLink = 0xA000;
    internal const ushort ModeSocket = 0xC000;

    internal const byte DirTypeUnknown = 0;
    internal const byte DirTypeRegular = 1;
    internal const byte DirTypeDirectory = 2;
    internal const byte DirTypeCharacterDevice = 3;
    internal const byte DirTypeBlockDevice = 4;
    internal const byte DirTypeFifo = 5;
    internal const byte DirTypeSocket = 6;
    internal const byte DirTypeSymlink = 7;

    internal const byte DirTailFileType = 0xDE;
    internal const int DirEntryHeaderSize = 8;
    internal const int DirTailSize = 12;
    internal const int DirectoryNameMaxLength = 255;

    internal const ushort ExtentMagic = 0xF30A;
    internal const int ExtentHeaderSize = 12;
    internal const int ExtentEntrySize = 12;
    internal const int ExtentInodeRootCapacity = 4;
    internal const int ExtentMaxDepth = 5;
    internal const int ExtentMaxLength = 32768;
    internal const int ExtentMaxUnwrittenLength = 32767;

    internal const uint XattrMagic = 0xEA020000;
    internal const int XattrBlockHeaderSize = 32;
    internal const int XattrEntryHeaderSize = 16;
    internal const int XattrBlockChecksumOffset = 16;
    internal const int XattrBlockRefCountOffset = 4;
    internal const int XattrBlockBlocksOffset = 8;
    internal const int MaximumXattrValueSize = 64 * 1024;

    internal const uint JournalMagic = 0xC03B3998;

    internal const int MaximumGroupDescriptorTableBytes = 512 * 1024 * 1024;
    internal const int DefaultMaximumIssues = 100_000;
    internal const int DefaultMaximumDirectoryDepth = 256;
    internal const long DefaultMaximumDirectoryEntries = 10_000_000;

    internal static byte FileTypeFromMode(ushort mode) => (mode & ModeFormatMask) switch
    {
        ModeRegularFile => DirTypeRegular,
        ModeDirectory => DirTypeDirectory,
        ModeCharacterDevice => DirTypeCharacterDevice,
        ModeBlockDevice => DirTypeBlockDevice,
        ModeFifo => DirTypeFifo,
        ModeSocket => DirTypeSocket,
        ModeSymbolicLink => DirTypeSymlink,
        _ => DirTypeUnknown,
    };

    internal static bool IsValidModeType(ushort mode) => (mode & ModeFormatMask) is ModeFifo or ModeCharacterDevice
        or ModeDirectory or ModeBlockDevice or ModeRegularFile or ModeSymbolicLink or ModeSocket;
}