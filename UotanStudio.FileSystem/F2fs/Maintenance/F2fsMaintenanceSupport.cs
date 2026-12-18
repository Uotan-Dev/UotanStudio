using System.Text;
using UotanStudio.FileSystem.F2fs.Models;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal static class F2fsMaintenanceConstants
{
    internal const int BlockSize = 4096;

    internal const int BlocksPerSegment = 512;

    internal const int BlocksPerSegmentBits = 9;

    internal const int SegmentSize = BlockSize * BlocksPerSegment;

    internal const int NodeSize = 4096;

    internal const int NodeFooterOffset = 4072;

    internal const int NatEntryPerBlock = 455;

    internal const int NatEntrySize = 9;

    internal const int SitEntryPerBlock = 55;

    internal const int SitEntrySize = 74;

    internal const int SitValidMapSize = 64;

    internal const int DefAddrsPerInode = 923;

    internal const int AddrsPerBlock = 1018;

    internal const int DirectoryEntrySize = 11;

    internal const int SlotLength = 8;

    internal const int SlotsPerBlock = 214;

    internal const int DentryBitmapSize = 27;

    internal const int DentryReservedSize = 3;

    internal const int DentryEntriesOffset = DentryBitmapSize + DentryReservedSize;

    internal const int DentryNamesOffset = DentryEntriesOffset + SlotsPerBlock * DirectoryEntrySize;

    internal const int SummaryJournalSize = 507;

    internal const int SummaryEntriesPerBlock = 512;

    internal const int SummaryFooterSize = 5;

    internal const int SummaryJournalBase = BlockSize - SummaryFooterSize - SummaryJournalSize;

    internal const int NatJournalMaxEntries = (SummaryJournalSize - 2) / 13;

    internal const int SitJournalMaxEntries = (SummaryJournalSize - 2) / 78;

    internal const int NrCursegTypes = 6;

    internal const int NrCursegDataTypes = 3;

    internal const int MaxCachedSummaries = 8;

    internal const uint CheckpointMagic = 0xF2F52010u;

    internal const uint XattrMagic = 0xF2F52011u;

    internal const uint FlagOrphanPresent = 0x0000_0002;

    internal const uint FlagCompactSummary = 0x0000_0004;

    internal const uint FlagError = 0x0000_0008;

    internal const uint FlagFsckNeeded = 0x0000_0010;

    internal const uint FlagNatBits = 0x0000_0080;

    internal const uint FlagTrimmed = 0x0000_0100;

    internal const uint FlagNoCrcRecovery = 0x0000_0200;

    internal const uint FlagLargeNatBitmap = 0x0000_0400;

    internal const uint FlagDisabled = 0x0000_1000;

    internal const uint FlagQuotaNeedsFsck = 0x0000_4000;

    internal const int CpOffsetCheckpointVer = 0;

    internal const int CpOffsetUserBlockCount = 8;

    internal const int CpOffsetValidBlockCount = 16;

    internal const int CpOffsetRsvdSegmentCount = 24;

    internal const int CpOffsetOverprovSegmentCount = 28;

    internal const int CpOffsetFreeSegmentCount = 32;

    internal const int CpOffsetCurNodeSegno = 36;

    internal const int CpOffsetCurNodeBlkoff = 68;

    internal const int CpOffsetCurDataSegno = 84;

    internal const int CpOffsetCurDataBlkoff = 116;

    internal const int CpOffsetFlags = 132;

    internal const int CpOffsetPackTotalBlockCount = 136;

    internal const int CpOffsetPackStartSum = 140;

    internal const int CpOffsetValidNodeCount = 144;

    internal const int CpOffsetValidInodeCount = 148;

    internal const int CpOffsetNextFreeNid = 152;

    internal const int CpOffsetSitVerBitmapBytesize = 156;

    internal const int CpOffsetNatVerBitmapBytesize = 160;

    internal const int CpOffsetChecksumOffset = 164;

    internal const int CpOffsetElapsedTime = 168;

    internal const int CpOffsetAllocType = 176;

    internal const int CpOffsetVersionBitmap = 192;

    internal const uint MaxMaintenanceSegments = 65536;

    internal const int MaxDirectoryEntries = 2_000_000;

    internal const int MaxLiveNodes = 4_000_000;

    internal const int MaxTreeEntries = 1_000_000;

    internal const int MaxXattrBytes = 64 * 1024;

    internal const int MaxQuotaFileBytes = 64 * 1024 * 1024;

    internal const uint FlagUnmount = 0x0000_0001;

    internal static string SegmentTypeName(byte type) => type switch
    {
        0 => "hot-data",
        1 => "warm-data",
        2 => "cold-data",
        3 => "hot-node",
        4 => "warm-node",
        5 => "cold-node",
        _ => "unknown",
    };

    internal static string CompressionAlgorithmName(byte id) => id switch
    {
        0 => "lzo",
        1 => "lz4",
        2 => "zstd",
        3 => "lzorle",
        _ => "unknown",
    };

    internal static IReadOnlyList<string> FeatureNames(uint word)
    {
        (uint Bit, string Name)[] names =
        [
            (0x0001, "encrypt"),
            (0x0002, "blkzoned"),
            (0x0004, "atomic_write"),
            (0x0008, "extra_attr"),
            (0x0010, "project_quota"),
            (0x0020, "inode_checksum"),
            (0x0040, "flexible_inline_xattr"),
            (0x0080, "quota_inode"),
            (0x0100, "inode_crtime"),
            (0x0200, "lost_found"),
            (0x0400, "verity"),
            (0x0800, "superblock_checksum"),
            (0x1000, "casefold"),
            (0x2000, "compression"),
            (0x4000, "read_only"),
            (0x8000, "device_alias"),
        ];
        var result = new List<string>();
        foreach (var (bit, name) in names)
        {
            if ((word & bit) != 0)
            {
                result.Add(name);
            }
        }

        return result;
    }

    internal static IReadOnlyList<string> CheckpointFlagNames(uint word)
    {
        (uint Bit, string Name)[] names =
        [
            (0x0001, "unmount"),
            (0x0002, "orphan_present"),
            (0x0004, "compact_summary"),
            (0x0008, "error"),
            (0x0010, "fsck_needed"),
            (0x0020, "fastboot"),
            (0x0040, "crc_recovery"),
            (0x0080, "nat_bits"),
            (0x0100, "trimmed"),
            (0x0200, "no_crc_recovery"),
            (0x0400, "large_nat_bitmap"),
            (0x0800, "unknown_0800"),
            (0x1000, "checkpoint_disabled"),
            (0x2000, "unknown_2000"),
            (0x4000, "quota_needs_fsck"),
            (0x8000, "resizefs"),
        ];
        var result = new List<string>();
        foreach (var (bit, name) in names)
        {
            if ((word & bit) != 0)
            {
                result.Add(name);
            }
        }

        return result;
    }

    internal static bool TestMsbBit(int bit, ReadOnlySpan<byte> bitmap)
        => bit >= 0 && bit / 8 < bitmap.Length && (bitmap[bit / 8] & (1 << (7 - (bit & 7)))) != 0;

    internal static void SetMsbBit(int bit, Span<byte> bitmap)
    {
        var index = checked(bit / 8);
        if (index >= bitmap.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bit));
        }

        bitmap[index] |= (byte)(1 << (7 - (bit & 7)));
    }

    internal static void ClearMsbBit(int bit, Span<byte> bitmap)
    {
        var index = checked(bit / 8);
        if (index >= bitmap.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bit));
        }

        bitmap[index] &= (byte)~(1 << (7 - (bit & 7)));
    }

    internal static bool TestLeBit(int bit, ReadOnlySpan<byte> bitmap)
        => bit >= 0 && bit / 8 < bitmap.Length && (bitmap[bit / 8] & (1 << (bit & 7))) != 0;

    internal static void SetLeBit(int bit, Span<byte> bitmap)
    {
        var index = checked(bit / 8);
        if (index >= bitmap.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bit));
        }

        bitmap[index] |= (byte)(1 << (bit & 7));
    }

    internal static void ClearLeBit(int bit, Span<byte> bitmap)
    {
        var index = checked(bit / 8);
        if (index >= bitmap.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bit));
        }

        bitmap[index] &= (byte)~(1 << (bit & 7));
    }

    internal static int CountSetBits(ReadOnlySpan<byte> bitmap)
    {
        var count = 0;
        foreach (var value in bitmap)
        {
            count += System.Numerics.BitOperations.PopCount(value);
        }

        return count;
    }
}

internal sealed class F2fsIssueBuilder
{
    public required F2fsMaintenanceArea Area { get; init; }

    public required string Code { get; init; }

    public required F2fsMaintenanceSeverity Severity { get; init; }

    public required string Message { get; init; }

    public string? Path { get; init; }

    public uint? Inode { get; init; }

    public uint? Block { get; init; }

    public uint? Segment { get; init; }

    public bool Repaired { get; set; }

    public string? RepairAction { get; set; }

    public F2fsMaintenanceIssue ToPublic()
        => new()
        {
            Area = Area,
            Code = Code,
            Severity = Severity,
            Message = Message,
            Path = Path,
            Inode = Inode,
            Block = Block,
            Segment = Segment,
            Repaired = Repaired,
            RepairAction = RepairAction,
        };
}

internal sealed class F2fsIssueCollector
{
    private readonly List<F2fsIssueBuilder> _items = [];

    public IReadOnlyList<F2fsIssueBuilder> Items => _items;

    public F2fsIssueBuilder Add(F2fsMaintenanceArea area, string code, F2fsMaintenanceSeverity severity,
        string message, string? path = null, uint? inode = null, uint? block = null, uint? segment = null)
    {
        var item = new F2fsIssueBuilder
        {
            Area = area,
            Code = code,
            Severity = severity,
            Message = message,
            Path = path,
            Inode = inode,
            Block = block,
            Segment = segment,
        };
        _items.Add(item);
        return item;
    }

    public IReadOnlyList<F2fsMaintenanceIssue> ToPublic() => [.. _items.Select(static item => item.ToPublic())];

    public int CountErrors() => _items.Count(static item => item.Severity == F2fsMaintenanceSeverity.Error);

    public int CountRepaired() => _items.Count(static item => item.Repaired);
}

internal readonly record struct F2fsMaintenanceNatEntry(byte Version, uint Ino, uint BlockAddress);

internal sealed class F2fsMaintenanceSegment
{
    public ushort ValidBlocks { get; set; }

    public byte Type { get; set; }

    public byte[] ValidMap { get; } = new byte[F2fsMaintenanceConstants.SitValidMapSize];

    public ulong ModificationTimestamp { get; set; }

    public bool HasJournalOverride { get; set; }

    public bool IsValidBlock(int offset)
        => offset >= 0 && offset < F2fsMaintenanceConstants.BlocksPerSegment
            && F2fsMaintenanceConstants.TestMsbBit(offset, ValidMap);

    public int CountValidBits() => F2fsMaintenanceConstants.CountSetBits(ValidMap);
}

internal sealed class F2fsMaintenanceNatJournalEntry
{
    public required uint Nid { get; init; }

    public required byte Version { get; init; }

    public required uint Ino { get; init; }

    public required uint BlockAddress { get; init; }
}

internal sealed class F2fsMaintenanceSitJournalEntry
{
    public required uint SegmentNumber { get; init; }

    public required ushort ValidBlocks { get; init; }

    public required byte Type { get; init; }

    public required byte[] ValidMap { get; init; }

    public required ulong ModificationTimestamp { get; init; }
}

internal sealed class F2fsMaintenanceCheckpointPack
{
    public required int Index { get; init; }

    public required ulong StartBlock { get; init; }

    public required byte[] Header { get; init; }

    public bool HasValidHeaderChecksum { get; init; }

    public bool HasValidTrailer { get; init; }

    public bool IsStructurallyPlausible { get; init; }

    public ulong Version { get; init; }

    public uint Flags { get; init; }

    public uint TotalBlocks { get; init; }

    public uint StartSummary { get; init; }

    public uint ChecksumOffset { get; init; }

    public string? InvalidReason { get; init; }

    public bool IsUsable => IsStructurallyPlausible && HasValidHeaderChecksum && HasValidTrailer;

    public bool IsRecoverable => IsStructurallyPlausible;

    public F2fsCheckpoint ToCheckpoint() => F2fsCheckpoint.FromBytes(Header);
}

internal sealed class F2fsMaintenanceGeometryData
{
    public required byte[] SuperblockBytes { get; init; }

    public required F2fsSuperblock Superblock { get; init; }

    public required byte[] SuperblockBlock { get; init; }

    public required bool UsedSecondCopy { get; init; }

    public required bool FirstCopyValid { get; init; }

    public required bool SecondCopyValid { get; init; }

    public required bool CopiesMatch { get; init; }

    public int CurrentBlockSize => 1 << (int)Superblock.LogBlocksize;

    public int BlocksPerSegment => 1 << (int)Superblock.LogBlocksPerSeg;

    public ulong DeclaredImageBytes => checked(Superblock.BlockCount * (ulong)CurrentBlockSize);

    public ulong EndMainBlock => checked((ulong)Superblock.MainBlkaddr + (ulong)Superblock.SegmentCountMain * (ulong)BlocksPerSegment);

    public ulong SitBlocksPerCopy => checked((ulong)(Superblock.SegmentCountSit / 2) * (ulong)BlocksPerSegment);

    public ulong NatBlocksPerCopy => checked((ulong)(Superblock.SegmentCountNat / 2) * (ulong)BlocksPerSegment);

    public uint SitVersionBitmapBytes => checked((uint)(SitBlocksPerCopy / 8));

    public uint NatVersionBitmapBytes => checked((uint)(NatBlocksPerCopy / 8));

    public ulong MaxNid => checked(NatBlocksPerCopy * F2fsMaintenanceConstants.NatEntryPerBlock);

    public F2fsGeometryInfo ToPublic()
        => new()
        {
            BlockSize = CurrentBlockSize,
            SegmentSize = checked((long)CurrentBlockSize * BlocksPerSegment),
            ImageBytes = DeclaredImageBytes,
            BlockCount = Superblock.BlockCount,
            SectionCount = Superblock.SectionCount,
            SegmentCount = Superblock.SegmentCount,
            SegmentCountCkpt = Superblock.SegmentCountCkpt,
            SegmentCountSit = Superblock.SegmentCountSit,
            SegmentCountNat = Superblock.SegmentCountNat,
            SegmentCountSsa = Superblock.SegmentCountSsa,
            SegmentCountMain = Superblock.SegmentCountMain,
            Segment0BlockAddress = Superblock.Segment0Blkaddr,
            CheckpointBlockAddress = Superblock.CpBlkaddr,
            SitBlockAddress = Superblock.SitBlkaddr,
            NatBlockAddress = Superblock.NatBlkaddr,
            SsaBlockAddress = Superblock.SsaBlkaddr,
            MainBlockAddress = Superblock.MainBlkaddr,
            CheckpointPayloadBlocks = Superblock.CpPayload,
            RootInode = Superblock.RootIno,
            NodeInode = Superblock.NodeIno,
            MetaInode = Superblock.MetaIno,
            Uuid = new Guid(Superblock.Uuid, bigEndian: true),
            VolumeName = Superblock.VolumeName,
            MajorVersion = Superblock.MajorVersion,
            MinorVersion = Superblock.MinorVersion,
            FeatureWord = Superblock.Feature,
            Features = F2fsMaintenanceConstants.FeatureNames(Superblock.Feature),
            Encoding = Superblock.Encoding,
            EncodingFlags = Superblock.EncodingFlags,
            Version = Encoding.UTF8.GetString(Superblock.Version).TrimEnd('\0'),
        };
}