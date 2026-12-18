using System.Buffers.Binary;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed class F2fsMaintenanceVolume
{
    private const int BlockSize = F2fsMaintenanceConstants.BlockSize;

    private readonly Stream _stream;

    private readonly Dictionary<ulong, byte[]> _natBlockCache = new();

    private readonly Dictionary<int, F2fsMaintenanceNatJournalEntry> _natJournal = new();

    private readonly Dictionary<uint, F2fsMaintenanceSitJournalEntry> _sitJournal = new();

    private readonly List<uint> _orphanInodes = [];

    private F2fsMaintenanceVolume(Stream stream, bool writable, F2fsIssueCollector issues)
    {
        _stream = stream;
        Writable = writable;
        Issues = issues;
        ImageLength = stream.Length;
    }

    public F2fsIssueCollector Issues { get; }

    public Stream Stream => _stream;

    public long ImageLength { get; }

    public bool Writable { get; }

    public F2fsMaintenanceGeometryData? Geometry { get; private set; }

    public bool HasUsableSuperblock { get; private set; }

    public bool HasUsableCheckpoint { get; private set; }

    public F2fsMaintenanceCheckpointPack? SelectedPack { get; private set; }

    public F2fsCheckpoint? Checkpoint { get; private set; }

    public byte[] CheckpointBlock => SelectedPack?.Header ?? [];



    public byte[] SitVersionBitmap { get; private set; } = [];

    public byte[] NatVersionBitmap { get; private set; } = [];

    public F2fsMaintenanceSegment[] Segments { get; private set; } = [];

    public int NatJournalCount => _natJournal.Count;

    public int SitJournalCount => _sitJournal.Count;

    public IReadOnlyList<uint> OrphanInodes => _orphanInodes;

    public bool SuperblockNeedsRewrite { get; set; }

    public bool CheckpointNeedsRewrite { get; set; }

    public int SuperblockCopyCount { get; private set; }

    public bool SuperblockCopiesDiffer { get; private set; }

    public int SelectedSuperblockCopy { get; private set; }

    public bool CheckpointPack0Invalid { get; private set; }

    public bool CheckpointPack1Invalid { get; private set; }

    public bool CheckpointRecovered { get; private set; }

    public bool UsesCompactSummary => SelectedPack is not null
        && (SelectedPack.Flags & F2fsMaintenanceConstants.FlagCompactSummary) != 0;

    public int SummaryBlockCount
    {
        get
        {
            var pack = SelectedPack;
            if (pack is null || pack.StartSummary >= pack.TotalBlocks)
            {
                return 0;
            }

            return checked((int)(pack.TotalBlocks - pack.StartSummary - 1));
        }
    }

    public static F2fsMaintenanceVolume Open(Stream stream, bool writable, F2fsIssueCollector issues)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(issues);
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("F2FS maintenance stream must be readable and seekable.", nameof(stream));
        }

        var volume = new F2fsMaintenanceVolume(stream, writable, issues);
        volume.LoadSuperblock();
        if (!volume.HasUsableSuperblock)
        {
            return volume;
        }

        volume.LoadCheckpoint();
        if (!volume.HasUsableCheckpoint)
        {
            return volume;
        }

        volume.LoadSitSegments();
        volume.LoadOrphans();
        return volume;
    }

    public ulong ImageBlockCount => ImageLength <= 0 ? 0UL : checked((ulong)(ImageLength / BlockSize));

    public uint BlocksPerSegment => (uint)(Geometry?.BlocksPerSegment ?? F2fsMaintenanceConstants.BlocksPerSegment);

    public ulong NatBlocksPerCopy => Geometry?.NatBlocksPerCopy ?? 0UL;

    public ulong MaxNid => Geometry?.MaxNid ?? 0UL;

    public ulong EndMainBlock => Geometry?.EndMainBlock ?? 0UL;

    public uint MainBlockAddress => Geometry?.Superblock.MainBlkaddr ?? 0u;

    public bool ReadBlockInto(ulong blockAddress, Span<byte> destination)
    {
        if (destination.Length < BlockSize)
        {
            throw new ArgumentException("Block destination buffer is too small.", nameof(destination));
        }

        destination[..BlockSize].Clear();
        if (blockAddress > (ulong)long.MaxValue / BlockSize)
        {
            return false;
        }

        var offset = checked((long)blockAddress * BlockSize);
        if (offset < 0 || offset >= ImageLength)
        {
            return false;
        }

        var length = (int)Math.Min(BlockSize, ImageLength - offset);
        _stream.Position = offset;
        var read = 0;
        while (read < length)
        {
            var n = _stream.Read(destination.Slice(read, length - read));
            if (n <= 0)
            {
                break;
            }

            read += n;
        }

        return read == BlockSize;
    }

    public byte[] ReadBlockBytes(ulong blockAddress)
    {
        var buffer = new byte[BlockSize];
        ReadBlockInto(blockAddress, buffer);
        return buffer;
    }

    public void WriteBlock(ulong blockAddress, ReadOnlySpan<byte> source)
    {
        if (!Writable)
        {
            throw new InvalidOperationException("F2FS maintenance volume is not writable.");
        }

        if (source.Length < BlockSize)
        {
            throw new ArgumentException("Block source buffer is too small.", nameof(source));
        }

        var offset = checked((long)blockAddress * BlockSize);
        if (offset < 0 || offset + BlockSize > ImageLength)
        {
            throw new FileSystemCorruptedException($"F2FS block {blockAddress} lies outside the image.");
        }

        _stream.Position = offset;
        _stream.Write(source[..BlockSize]);
        _natBlockCache.Clear();
    }

    public bool TryReadBytesAt(long offset, int length, out byte[] data)
    {
        data = [];
        if (offset < 0 || length < 0 || offset > ImageLength || length > ImageLength - offset)
        {
            return false;
        }

        var buffer = new byte[length];
        _stream.Position = offset;
        _stream.ReadExactly(buffer);
        data = buffer;
        return true;
    }

    public void Flush() => _stream.Flush();

    public uint CurrentNatBlockAddress(ulong natBlockOffset, bool secondCopy = false)
    {
        var geometry = RequireGeometry();
        var segmentOffset = natBlockOffset / (ulong)geometry.BlocksPerSegment;
        var inSegment = natBlockOffset % (ulong)geometry.BlocksPerSegment;
        var useSecond = secondCopy || F2fsMaintenanceConstants.TestMsbBit(
            checked((int)natBlockOffset), NatVersionBitmap);
        return checked(geometry.Superblock.NatBlkaddr
            + (uint)(segmentOffset * (ulong)geometry.BlocksPerSegment * 2 + inSegment)
            + (useSecond ? (uint)geometry.BlocksPerSegment : 0u));
    }

    public uint CurrentSitBlockAddress(ulong sitBlockOffset, bool secondCopy = false)
    {
        var geometry = RequireGeometry();
        var useSecond = secondCopy || F2fsMaintenanceConstants.TestMsbBit(
            checked((int)sitBlockOffset), SitVersionBitmap);
        return checked(geometry.Superblock.SitBlkaddr
            + (uint)sitBlockOffset
            + (useSecond ? (uint)geometry.SitBlocksPerCopy : 0u));
    }

    public bool TryReadNatEntry(uint nid, out F2fsMaintenanceNatEntry entry)
    {
        entry = default;
        if (nid >= MaxNid)
        {
            return false;
        }

        if (_natJournal.TryGetValue(checked((int)nid), out var journal))
        {
            entry = new F2fsMaintenanceNatEntry(journal.Version, journal.Ino, journal.BlockAddress);
            return true;
        }

        var natBlockOffset = nid / (ulong)F2fsMaintenanceConstants.NatEntryPerBlock;
        var blockAddress = CurrentNatBlockAddress(natBlockOffset);
        if (!_natBlockCache.TryGetValue(blockAddress, out var block))
        {
            block = ReadBlockBytes(blockAddress);
            if (_natBlockCache.Count >= 64)
            {
                _natBlockCache.Clear();
            }

            _natBlockCache[blockAddress] = block;
        }

        var offset = checked((int)(nid % F2fsMaintenanceConstants.NatEntryPerBlock) * F2fsMaintenanceConstants.NatEntrySize);
        entry = new F2fsMaintenanceNatEntry(
            block[offset],
            BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 1)),
            BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + 5)));
        return true;
    }

    public bool TryGetNatJournalEntry(uint nid, out F2fsMaintenanceNatJournalEntry entry)
    {
        if (_natJournal.TryGetValue(checked((int)nid), out var value))
        {
            entry = value;
            return true;
        }

        entry = null!;
        return false;
    }

    public IReadOnlyDictionary<int, F2fsMaintenanceNatJournalEntry> NatJournal => _natJournal;

    public IReadOnlyDictionary<uint, F2fsMaintenanceSitJournalEntry> SitJournal => _sitJournal;

    public ulong EndCheckpointBlock => checked(SelectedPack!.StartBlock + SelectedPack.TotalBlocks);

    private F2fsMaintenanceGeometryData RequireGeometry()
        => Geometry ?? throw new InvalidOperationException("The F2FS superblock was not loaded.");

    private void LoadSuperblock()
    {
        if (ImageLength < 2048)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, "SuperblockMissing", F2fsMaintenanceSeverity.Error,
                $"Image is too small to contain an F2FS superblock ({ImageLength} bytes).");
            return;
        }

        var copies = new (bool Magic, bool GeometryUsable, bool CrcValid, byte[] Block, byte[] Region, byte[] RawRegion, F2fsSuperblock? Sb, List<(string Code, string Message)> Problems, List<(string Code, string Message)> GeometryProblems, List<(string Code, string Message)> CrcProblems)[2];
        var imageBlocks = ImageLength <= 0 ? 0UL : checked((ulong)(ImageLength / BlockSize));
        for (var index = 0; index < 2; index++)
        {
            var block = new byte[BlockSize];
            if (index == 0)
            {
                ReadBlockInto(0, block);
            }
            else if (ImageLength > BlockSize)
            {
                ReadBlockInto(1, block);
            }

            var rawRegion = block.AsSpan(F2fsSuperblock.SuperblockOffset, F2fsSuperblock.SuperblockSize).ToArray();
            var region = (byte[])rawRegion.Clone();
            var magic = F2fsSuperblock.HasMagic(block);
            F2fsSuperblock? sb = null;
            var geometryUsable = false;
            var crcValid = false;
            var problems = new List<(string Code, string Message)>();
            var geometryProblems = new List<(string Code, string Message)>();
            var crcProblems = new List<(string Code, string Message)>();
            if (magic)
            {
                try
                {
                    sb = F2fsSuperblock.FromBytes(region);
                    geometryUsable = TryNormalizeGeometry(region, sb, imageBlocks, out var normalizedRegion,
                        out var normalizedSb, geometryProblems);
                    if (geometryUsable && normalizedRegion is not null && normalizedSb is not null)
                    {
                        region = normalizedRegion;
                        sb = normalizedSb;
                    }

                    problems.AddRange(geometryProblems);
                    var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4));
                    var checksumFeature = (sb.Feature & 0x0800) != 0;
                    if (storedCrc == 0 && !checksumFeature)
                    {
                        crcValid = true;
                    }
                    else
                    {
                        var computed = F2fsPlannerChecksum.Crc32(F2fsSuperblock.Magic, region.AsSpan(0, F2fsSuperblock.SuperblockSize - 4));
                        crcValid = computed == storedCrc;
                        if (!crcValid)
                        {
                            crcProblems.Add(("SuperblockChecksumMismatch",
                                $"Superblock copy {index} checksum mismatch: stored=0x{storedCrc:X8}, computed=0x{computed:X8}."));
                            problems.AddRange(crcProblems);
                        }
                    }
                }
                catch (Exception ex) when (ex is FormatException or FileSystemException)
                {
                    problems.Add(("SuperblockInvalid", $"Superblock copy {index} cannot be parsed: {ex.Message}"));
                    sb = null;
                }
            }
            else
            {
                problems.Add(("SuperblockMagicMissing", $"Superblock copy {index} does not contain the F2FS magic at offset {F2fsSuperblock.SuperblockOffset}."));
            }

            copies[index] = (magic, geometryUsable, crcValid, block, region, rawRegion, sb, problems, geometryProblems, crcProblems);
            if (magic && geometryUsable)
            {
                SuperblockCopyCount++;
            }
        }

        var first = copies[0];
        var second = copies[1];
        var firstUsable = first.Magic && first.Sb is not null && first.GeometryUsable;
        var secondUsable = second.Magic && second.Sb is not null && second.GeometryUsable;
        var copiesMatch = first.RawRegion.AsSpan().SequenceEqual(second.RawRegion);
        SuperblockCopiesDiffer = !copiesMatch;
        if (firstUsable && secondUsable && !copiesMatch)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, "SuperblockCopiesDiffer", F2fsMaintenanceSeverity.Error,
                "The two superblock copies differ.");
            SuperblockNeedsRewrite = true;
        }

        int chosen;
        if (firstUsable && secondUsable)
        {
            var firstScore = (first.GeometryProblems.Count == 0 ? 2 : 0) + (first.CrcValid ? 1 : 0);
            var secondScore = (second.GeometryProblems.Count == 0 ? 2 : 0) + (second.CrcValid ? 1 : 0);
            chosen = secondScore > firstScore ? 1 : 0;
        }
        else if (secondUsable)
        {
            chosen = 1;
        }
        else if (firstUsable)
        {
            chosen = 0;
        }
        else
        {
            foreach (var problem in first.Problems.Count > 0 ? first.Problems : second.Problems)
            {
                Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error, problem.Message);
            }

            if (first.Problems.Count == 0 && second.Problems.Count > 0)
            {
                foreach (var problem in second.Problems)
                {
                    Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error, problem.Message);
                }
            }

            Issues.Add(F2fsMaintenanceArea.Superblock, "SuperblockUnusable", F2fsMaintenanceSeverity.Error,
                "No usable F2FS superblock copy was found.");
            return;
        }

        SelectedSuperblockCopy = chosen;
        var selected = copies[chosen];
        var other = copies[1 - chosen];
        if (!other.Magic || other.Sb is null || !other.GeometryUsable)
        {
            foreach (var problem in other.Problems)
            {
                Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error,
                    problem.Message);
            }

            SuperblockNeedsRewrite = true;
        }
        else if (SuperblockCopiesDiffer)
        {
            foreach (var problem in other.Problems)
            {
                Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error,
                    problem.Message);
            }

            SuperblockNeedsRewrite = true;
        }

        foreach (var problem in selected.GeometryProblems)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error, problem.Message);
        }

        if (selected.GeometryProblems.Count > 0)
        {
            SuperblockNeedsRewrite = true;
        }

        foreach (var problem in selected.CrcProblems)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, problem.Code, F2fsMaintenanceSeverity.Error, problem.Message);
            SuperblockNeedsRewrite = true;
        }

        if (selected.Sb is null)
        {
            return;
        }

        var declaredBlocks = checked(selected.Sb.BlockCount);
        if (selected.Sb.SegmentCount > F2fsMaintenanceConstants.MaxMaintenanceSegments
            || declaredBlocks > checked((ulong)F2fsMaintenanceConstants.MaxMaintenanceSegments
                * (ulong)(1 << (int)selected.Sb.LogBlocksPerSeg) * 2))
        {
            throw new FileSystemUnsupportedFeatureException(
                $"F2FS maintenance supports at most {F2fsMaintenanceConstants.MaxMaintenanceSegments} segments.");
        }

        Geometry = new F2fsMaintenanceGeometryData
        {
            SuperblockBytes = selected.Region,
            Superblock = selected.Sb,
            SuperblockBlock = selected.Block,
            UsedSecondCopy = chosen == 1,
            FirstCopyValid = firstUsable,
            SecondCopyValid = secondUsable,
            CopiesMatch = copiesMatch,
        };
        HasUsableSuperblock = true;
        var declaredSize = Geometry.DeclaredImageBytes;
        if (declaredSize > (ulong)ImageLength)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, "ImageTruncated", F2fsMaintenanceSeverity.Error,
                $"Image length {ImageLength} is smaller than the declared filesystem size {declaredSize} bytes.");
            HasUsableSuperblock = false;
            return;
        }

        if (selected.Sb.Uuid.Length != 16)
        {
            Issues.Add(F2fsMaintenanceArea.Superblock, "SuperblockUuidInvalid", F2fsMaintenanceSeverity.Warning,
                "The superblock UUID length is not 16 bytes.");
        }
    }

    private static bool TryNormalizeGeometry(byte[] region, F2fsSuperblock sb, ulong imageBlocks,
        out byte[]? normalizedRegion, out F2fsSuperblock? normalized, List<(string Code, string Message)> problems)
    {
        normalizedRegion = null;
        normalized = null;
        if (sb.MagicValue != F2fsSuperblock.Magic)
        {
            problems.Add(("SuperblockMagicInvalid", "The superblock magic is invalid."));
            return false;
        }

        if (sb.LogBlocksize != 12 || sb.LogSectorsize != 9 || sb.LogSectorsPerBlock != 3
            || sb.LogBlocksPerSeg != 9 || sb.SegsPerSec != 1 || sb.SecsPerZone != 1)
        {
            problems.Add(("SuperblockGeometryUnsupported",
                $"Unsupported geometry: log_blocksize={sb.LogBlocksize}, log_sectorsize={sb.LogSectorsize}, log_sectors_per_block={sb.LogSectorsPerBlock}, log_blocks_per_seg={sb.LogBlocksPerSeg}, segs_per_sec={sb.SegsPerSec}, secs_per_zone={sb.SecsPerZone}."));
            return false;
        }

        const uint blocksPerSeg = F2fsMaintenanceConstants.BlocksPerSegment;
        var work = (byte[])region.Clone();
        var changed = false;

        void Patch32(int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(work.AsSpan(offset), value);
            changed = true;
        }

        void Patch64(int offset, ulong value)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(work.AsSpan(offset), value);
            changed = true;
        }

        var ckpt = sb.SegmentCountCkpt;
        if (ckpt < 2)
        {
            problems.Add(("SuperblockCheckpointSegmentCountInvalid",
                $"Checkpoint segment count {ckpt} is below two."));
            ckpt = 2;
            Patch32(52, ckpt);
        }

        var sit = sb.SegmentCountSit;
        if (sit == 0)
        {
            problems.Add(("SuperblockGeometryInvalid", "The SIT segment count is zero."));
            return false;
        }

        if ((sit & 1) != 0)
        {
            problems.Add(("SuperblockGeometryInvalid", "The SIT segment count must be even to hold two copies."));
            sit = unchecked(sit + 1);
            Patch32(56, sit);
        }

        var nat = sb.SegmentCountNat;
        if (nat == 0)
        {
            problems.Add(("SuperblockGeometryInvalid", "The NAT segment count is zero."));
            return false;
        }

        if ((nat & 1) != 0)
        {
            problems.Add(("SuperblockGeometryInvalid", "The NAT segment count must be even to hold two copies."));
            nat = unchecked(nat + 1);
            Patch32(60, nat);
        }

        var ssa = sb.SegmentCountSsa;
        var main = sb.SegmentCountMain;
        if (main == 0)
        {
            problems.Add(("SuperblockGeometryInvalid", "The main-area segment count is zero."));
            return false;
        }

        var segment0 = sb.Segment0Blkaddr;
        var defaultSegment0 = (sb.Feature & 0x4000) != 0 ? 2u : F2fsMaintenanceConstants.SegmentSize / F2fsMaintenanceConstants.BlockSize;
        if (segment0 < 2 || segment0 > imageBlocks)
        {
            segment0 = unchecked((uint)Math.Min((ulong)defaultSegment0, imageBlocks));
            if (segment0 < 2)
            {
                problems.Add(("SuperblockGeometryInvalid", $"Invalid segment start block {sb.Segment0Blkaddr}."));
                return false;
            }

            problems.Add(("SuperblockAreaAddressesInvalid", $"Invalid segment start block {sb.Segment0Blkaddr}."));
            Patch32(72, segment0);
        }

        var checkpointBlock = sb.CpBlkaddr;
        if (checkpointBlock != segment0)
        {
            problems.Add(("SuperblockAreaAddressesInvalid",
                $"Checkpoint area block {checkpointBlock} does not match segment start {segment0}."));
            checkpointBlock = segment0;
            Patch32(76, checkpointBlock);
        }

        ulong expectedSit = (ulong)checkpointBlock + (ulong)ckpt * blocksPerSeg;
        ulong expectedNat = expectedSit + (ulong)sit * blocksPerSeg;
        ulong expectedSsa = expectedNat + (ulong)nat * blocksPerSeg;
        ulong expectedMain = expectedSsa + (ulong)ssa * blocksPerSeg;
        if (expectedMain > uint.MaxValue || expectedMain > imageBlocks)
        {
            problems.Add(("SuperblockGeometryInvalid", "Metadata area layout exceeds the image."));
            return false;
        }

        if (sb.SitBlkaddr != expectedSit || sb.NatBlkaddr != expectedNat
            || sb.SsaBlkaddr != expectedSsa || sb.MainBlkaddr != expectedMain)
        {
            problems.Add(("SuperblockAreaAddressesInvalid",
                "Metadata area start blocks are not contiguous from the segment start."));
            Patch32(80, (uint)expectedSit);
            Patch32(84, (uint)expectedNat);
            Patch32(88, (uint)expectedSsa);
            Patch32(92, (uint)expectedMain);
        }

        var segmentCount = checked((uint)((ulong)ckpt + sit + nat + ssa + main));
        if (sb.SegmentCount != segmentCount || sb.SectionCount != main)
        {
            problems.Add(("SuperblockSegmentCountMismatch",
                $"Segment counts do not add up: total={sb.SegmentCount}, metadata=ckpt+{sit}+{nat}+{ssa}, main={main}, sections={sb.SectionCount}."));
            Patch32(48, segmentCount);
            Patch32(44, main);
        }

        var endBlock = checked((ulong)segment0 + (ulong)segmentCount * blocksPerSeg);
        if (endBlock > imageBlocks)
        {
            problems.Add(("ImageTruncated",
                $"Image holds {imageBlocks} blocks but the segment geometry requires {endBlock} blocks."));
            return false;
        }

        var blockCount = sb.BlockCount;
        if (blockCount < endBlock || blockCount > imageBlocks)
        {
            problems.Add(("SuperblockBlockCountMismatch",
                $"Block count {blockCount} does not match the image geometry ({endBlock}..{imageBlocks})."));
            blockCount = imageBlocks;
            Patch64(36, blockCount);
        }

        if (sb.RootIno < F2fsNode.ReservedNodeCount)
        {
            problems.Add(("SuperblockRootInvalid", $"Root inode {sb.RootIno} lies inside the reserved node range."));
            Patch32(96, F2fsNode.ReservedNodeCount);
        }

        if (sb.CpPayload >= blocksPerSeg - 2)
        {
            problems.Add(("SuperblockCheckpointPayloadInvalid",
                $"Checkpoint payload block count {sb.CpPayload} is too large for a checkpoint segment."));
            Patch32(1664, 0);
        }

        if (!changed)
        {
            normalizedRegion = region;
            normalized = sb;
            return true;
        }

        normalizedRegion = work;
        try
        {
            normalized = F2fsSuperblock.FromBytes(work);
        }
        catch (Exception ex) when (ex is FormatException or FileSystemException)
        {
            problems.Add(("SuperblockInvalid", $"Normalized superblock cannot be parsed: {ex.Message}"));
            return false;
        }

        return true;
    }

    private void LoadCheckpoint()
    {
        var geometry = RequireGeometry();
        var sb = geometry.Superblock;
        var pack0 = ReadCheckpointPack((ulong)sb.CpBlkaddr, 0);
        var pack1 = ReadCheckpointPack(checked((ulong)sb.CpBlkaddr + (uint)geometry.BlocksPerSegment), 1);
        var packs = new[] { pack0, pack1 };
        foreach (var pack in packs)
        {
            if (pack.IsUsable)
            {
                continue;
            }

            if (pack.InvalidReason is not null)
            {
                Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointPackInvalid", F2fsMaintenanceSeverity.Error,
                    $"Checkpoint pack {pack.Index + 1} is invalid: {pack.InvalidReason}", block: (uint)pack.StartBlock);
            }

            if (pack.Index == 0)
            {
                CheckpointPack0Invalid = true;
            }
            else
            {
                CheckpointPack1Invalid = true;
            }
        }

        F2fsMaintenanceCheckpointPack? selected;
        if (pack0.IsUsable && pack1.IsUsable)
        {
            selected = pack1.Version > pack0.Version ? pack1 : pack0;
        }
        else if (pack0.IsUsable)
        {
            selected = pack0;
        }
        else if (pack1.IsUsable)
        {
            selected = pack1;
        }
        else
        {
            var candidate0 = pack0.IsRecoverable ? pack0 : null;
            var candidate1 = pack1.IsRecoverable ? pack1 : null;
            if (candidate0 is null && candidate1 is null)
            {
                Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointUnusable", F2fsMaintenanceSeverity.Error,
                    "Neither F2FS checkpoint pack is structurally usable.");
                return;
            }

            if (candidate0 is not null && candidate1 is not null)
            {
                selected = candidate1.Version > candidate0.Version ? candidate1 : candidate0;
            }
            else
            {
                selected = candidate0 ?? candidate1!;
            }

            CheckpointRecovered = true;
            CheckpointNeedsRewrite = true;
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointRecovered", F2fsMaintenanceSeverity.Error,
                $"No checkpoint pack has valid checksums; pack {selected.Index + 1} was used for recovery.",
                block: (uint)selected.StartBlock);
        }

        SelectedPack = selected;
        Checkpoint = selected.ToCheckpoint();
        CheckpointNeedsRewrite |= !selected.IsUsable || CheckpointPack0Invalid || CheckpointPack1Invalid;
        ValidateCheckpointLayout(selected);
        if (!HasUsableCheckpoint && SelectedPack is not null)
        {
            HasUsableCheckpoint = true;
        }
    }

    private F2fsMaintenanceCheckpointPack ReadCheckpointPack(ulong startBlock, int index)
    {
        var header = new byte[BlockSize];
        var headerReadable = ReadBlockInto(startBlock, header);
        if (!headerReadable)
        {
            return new F2fsMaintenanceCheckpointPack
            {
                Index = index,
                StartBlock = startBlock,
                Header = header,
                InvalidReason = "the header block is outside the image",
            };
        }

        var total = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackTotalBlockCount));
        var startSummary = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackStartSum));
        var checksumOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetChecksumOffset));
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetFlags));
        var version = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCheckpointVer));
        var geometry = RequireGeometry();
        var imageBlocks = (ulong)ImageLength / BlockSize;
        var structural = total >= 3 && total <= (uint)geometry.BlocksPerSegment
            && startSummary >= 1 && startSummary < total
            && checksumOffset >= F2fsMaintenanceConstants.CpOffsetVersionBitmap
            && checksumOffset <= BlockSize - 4
            && startBlock + total <= imageBlocks
            && startBlock + total <= (ulong)geometry.Superblock.CpBlkaddr + (ulong)geometry.Superblock.SegmentCountCkpt * (ulong)geometry.BlocksPerSegment;
        if (!structural)
        {
            return new F2fsMaintenanceCheckpointPack
            {
                Index = index,
                StartBlock = startBlock,
                Header = header,
                Version = version,
                Flags = flags,
                TotalBlocks = total,
                StartSummary = startSummary,
                ChecksumOffset = checksumOffset,
                InvalidReason = $"pack metadata is inconsistent (total_blocks={total}, start_summary={startSummary}, checksum_offset={checksumOffset})",
            };
        }

        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan((int)checksumOffset));
        var computedCrc = F2fsPlannerChecksum.CheckpointChecksum(header);
        var headerCrcValid = storedCrc == computedCrc;
        var trailerBlock = ReadBlockBytes(startBlock + total - 1);
        var trailerVersion = BinaryPrimitives.ReadUInt64LittleEndian(trailerBlock.AsSpan(F2fsMaintenanceConstants.CpOffsetCheckpointVer));
        var trailerOffset = BinaryPrimitives.ReadUInt32LittleEndian(trailerBlock.AsSpan(F2fsMaintenanceConstants.CpOffsetChecksumOffset));
        var trailerValid = false;
        var trailerDetail = "trailer checksum offset invalid";
        if (trailerOffset >= F2fsMaintenanceConstants.CpOffsetVersionBitmap && trailerOffset <= BlockSize - 4)
        {
            var trailerCrc = F2fsPlannerChecksum.CheckpointChecksum(trailerBlock);
            var trailerStored = BinaryPrimitives.ReadUInt32LittleEndian(trailerBlock.AsSpan((int)trailerOffset));
            trailerValid = trailerCrc == trailerStored && trailerVersion == version;
            trailerDetail = trailerVersion == version
                ? (trailerCrc == trailerStored ? "ok" : "trailer checksum mismatch")
                : "trailer version does not match the header";
        }

        string? reason = null;
        if (!headerCrcValid)
        {
            reason = $"header checksum mismatch (stored=0x{storedCrc:X8}, computed=0x{computedCrc:X8})";
        }
        else if (!trailerValid)
        {
            reason = trailerDetail;
        }

        return new F2fsMaintenanceCheckpointPack
        {
            Index = index,
            StartBlock = startBlock,
            Header = header,
            HasValidHeaderChecksum = headerCrcValid,
            HasValidTrailer = trailerValid,
            IsStructurallyPlausible = true,
            Version = version,
            Flags = flags,
            TotalBlocks = total,
            StartSummary = startSummary,
            ChecksumOffset = checksumOffset,
            InvalidReason = reason,
        };
    }

    private void ValidateCheckpointLayout(F2fsMaintenanceCheckpointPack pack)
    {
        var geometry = RequireGeometry();
        var sb = geometry.Superblock;
        var cpPayload = sb.CpPayload;
        var compact = (pack.Flags & F2fsMaintenanceConstants.FlagCompactSummary) != 0;
        var expectedSummaryBlocks = compact ? 4u : 6u;
        var summaryBlocks = pack.TotalBlocks > pack.StartSummary + 1 ? pack.TotalBlocks - pack.StartSummary - 1 : 0u;
        if (pack.StartSummary < 1 + cpPayload)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointSummaryStartInvalid", F2fsMaintenanceSeverity.Error,
                $"Checkpoint summary start {pack.StartSummary} overlaps the checkpoint payload of {cpPayload} blocks.",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        if (summaryBlocks != expectedSummaryBlocks)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointSummaryLayoutInvalid", F2fsMaintenanceSeverity.Error,
                $"Checkpoint pack has {summaryBlocks} summary blocks; {expectedSummaryBlocks} were expected for its flags.",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        var orphanBlocks = pack.StartSummary > 1 + cpPayload ? pack.StartSummary - 1 - cpPayload : 0u;
        if ((pack.Flags & F2fsMaintenanceConstants.FlagOrphanPresent) != 0 && orphanBlocks == 0)
        {
            Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanFlagWithoutBlocks", F2fsMaintenanceSeverity.Error,
                "Checkpoint advertises orphan blocks but the checkpoint pack reserves none.",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        if ((pack.Flags & F2fsMaintenanceConstants.FlagUnmount) == 0)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointNotUnmounted", F2fsMaintenanceSeverity.Warning,
                "Checkpoint does not carry the unmount flag; pending state is rolled forward.", block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        if ((pack.Flags & (F2fsMaintenanceConstants.FlagError | F2fsMaintenanceConstants.FlagFsckNeeded
                | F2fsMaintenanceConstants.FlagQuotaNeedsFsck)) != 0)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointErrorFlags", F2fsMaintenanceSeverity.Warning,
                $"Checkpoint carries maintenance flags 0x{pack.Flags & (F2fsMaintenanceConstants.FlagError | F2fsMaintenanceConstants.FlagFsckNeeded | F2fsMaintenanceConstants.FlagQuotaNeedsFsck):X8}.",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        var expectedSitBytes = geometry.SitVersionBitmapBytes;
        var expectedNatBytes = geometry.NatVersionBitmapBytes;
        var sitBytes = BinaryPrimitives.ReadUInt32LittleEndian(pack.Header.AsSpan(F2fsMaintenanceConstants.CpOffsetSitVerBitmapBytesize));
        var natBytes = BinaryPrimitives.ReadUInt32LittleEndian(pack.Header.AsSpan(F2fsMaintenanceConstants.CpOffsetNatVerBitmapBytesize));
        if (sitBytes != expectedSitBytes || natBytes != expectedNatBytes)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointBitmapSizeMismatch", F2fsMaintenanceSeverity.Error,
                $"Checkpoint version bitmap sizes ({sitBytes}/{natBytes}) do not match the geometry ({expectedSitBytes}/{expectedNatBytes}).",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        var largeNat = (pack.Flags & F2fsMaintenanceConstants.FlagLargeNatBitmap) != 0;
        var availableBytes = checked((long)(cpPayload + 1) * BlockSize);
        long natRelative;
        long sitRelative;
        if (largeNat)
        {
            var checksumExtra = pack.ChecksumOffset == F2fsMaintenanceConstants.CpOffsetVersionBitmap ? 4 : 0;
            natRelative = F2fsMaintenanceConstants.CpOffsetVersionBitmap + checksumExtra;
            sitRelative = natRelative + expectedNatBytes;
        }
        else if (cpPayload > 0)
        {
            natRelative = F2fsMaintenanceConstants.CpOffsetVersionBitmap;
            sitRelative = BlockSize;
        }
        else
        {
            sitRelative = F2fsMaintenanceConstants.CpOffsetVersionBitmap;
            natRelative = sitRelative + expectedSitBytes;
        }

        var bitmapEnd = Math.Max(sitRelative + expectedSitBytes, natRelative + expectedNatBytes);
        var bitmapFits = natRelative >= 0 && sitRelative >= 0 && bitmapEnd <= availableBytes
            && (!largeNat || natRelative + expectedNatBytes <= availableBytes);
        if (!bitmapFits)
        {
            Issues.Add(F2fsMaintenanceArea.Checkpoint, "CheckpointBitmapAreaOverflow", F2fsMaintenanceSeverity.Error,
                "Checkpoint version bitmaps do not fit inside the checkpoint header and payload blocks.",
                block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
        }

        var packByteStart = checked((long)pack.StartBlock * BlockSize);
        SitVersionBitmap = new byte[expectedSitBytes];
        NatVersionBitmap = new byte[expectedNatBytes];
        if (bitmapFits)
        {
            if (!TryReadBytesAt(packByteStart + sitRelative, (int)expectedSitBytes, out var sitData))
            {
                Array.Clear(SitVersionBitmap);
                CheckpointNeedsRewrite = true;
            }
            else
            {
                sitData.CopyTo(SitVersionBitmap, 0);
            }

            if (!TryReadBytesAt(packByteStart + natRelative, (int)expectedNatBytes, out var natData))
            {
                Array.Clear(NatVersionBitmap);
                CheckpointNeedsRewrite = true;
            }
            else
            {
                natData.CopyTo(NatVersionBitmap, 0);
            }
        }

        if (pack.StartSummary >= 1 && pack.StartSummary < pack.TotalBlocks)
        {
            ReadJournals(pack, compact);
        }

        if (pack.StartSummary >= 1)
        {
            var summaryStart = pack.StartBlock + pack.StartSummary;
            var summaryBlocksToCheck = Math.Min((uint)Math.Max(0, summaryBlocks), compact ? 1u : 3u);
            for (var i = 0u; i < summaryBlocksToCheck; i++)
            {
                var summary = ReadBlockBytes(summaryStart + i);
                var footer = summary[BlockSize - F2fsMaintenanceConstants.SummaryFooterSize];
                if (footer != F2fsPlannerSummaryCodec.SummaryTypeData)
                {
                    Issues.Add(F2fsMaintenanceArea.Summary, "SummaryTypeInvalid", F2fsMaintenanceSeverity.Error,
                        $"Data summary block {i} has type {footer} instead of data.",
                        block: (uint)(summaryStart + i));
                    CheckpointNeedsRewrite = true;
                }
            }

            if (!compact)
            {
                for (var i = 0u; i < Math.Min(3u, summaryBlocks > 3 ? summaryBlocks - 3 : 0u); i++)
                {
                    var summary = ReadBlockBytes(summaryStart + 3 + i);
                    var footer = summary[BlockSize - F2fsMaintenanceConstants.SummaryFooterSize];
                    if (footer != F2fsPlannerSummaryCodec.SummaryTypeNode)
                    {
                        Issues.Add(F2fsMaintenanceArea.Summary, "SummaryTypeInvalid", F2fsMaintenanceSeverity.Error,
                            $"Node summary block {i} has type {footer} instead of node.",
                            block: (uint)(summaryStart + 3 + i));
                        CheckpointNeedsRewrite = true;
                    }
                }
            }
        }

        if ((pack.Flags & F2fsMaintenanceConstants.FlagNatBits) != 0)
        {
            var natBitsBytes = checked((long)expectedNatBytes);
            var natBitsBlocks = (2 * natBitsBytes + 8 + BlockSize - 1) / BlockSize;
            if (natBitsBlocks <= 0 || natBitsBlocks > geometry.BlocksPerSegment)
            {
                Issues.Add(F2fsMaintenanceArea.Nat, "NatBitsLayoutInvalid", F2fsMaintenanceSeverity.Error,
                    "Checkpoint NAT bits area exceeds its checkpoint segment.", block: (uint)pack.StartBlock);
                CheckpointNeedsRewrite = true;
            }
            else
            {
                var natBitsStart = pack.StartBlock + (ulong)geometry.BlocksPerSegment - (ulong)natBitsBlocks;
                var natBitsHeader = new byte[8];
                if (!TryReadBytesAt(checked((long)natBitsStart * BlockSize), 8, out var prefix))
                {
                    natBitsHeader = [];
                    CheckpointNeedsRewrite = true;
                }
                else
                {
                    prefix.CopyTo(natBitsHeader, 0);
                    var stored = BinaryPrimitives.ReadUInt64LittleEndian(natBitsHeader);
                    var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(pack.Header.AsSpan((int)pack.ChecksumOffset));
                    var expected = pack.Version | ((ulong)storedCrc << 32);
                    if (stored != expected)
                    {
                        Issues.Add(F2fsMaintenanceArea.Nat, "NatBitsChecksumMismatch", F2fsMaintenanceSeverity.Warning,
                            "Checkpoint NAT bits header does not match the checkpoint version and checksum.",
                            block: (uint)pack.StartBlock);
                        CheckpointNeedsRewrite = true;
                    }
                }
            }
        }
    }

    private void ReadJournals(F2fsMaintenanceCheckpointPack pack, bool compact)
    {
        var summaryStart = pack.StartBlock + pack.StartSummary;
        var natJournalOffset = compact ? 0 : F2fsMaintenanceConstants.SummaryJournalBase;
        var natSummary = ReadBlockBytes(summaryStart);
        var natCount = BinaryPrimitives.ReadUInt16LittleEndian(natSummary.AsSpan(natJournalOffset));
        if (natCount > F2fsMaintenanceConstants.NatJournalMaxEntries)
        {
            Issues.Add(F2fsMaintenanceArea.Summary, "NatJournalInvalid", F2fsMaintenanceSeverity.Error,
                $"NAT journal entry count {natCount} exceeds {F2fsMaintenanceConstants.NatJournalMaxEntries}.",
                block: (uint)summaryStart);
            CheckpointNeedsRewrite = true;
        }
        else
        {
            for (var i = 0; i < natCount; i++)
            {
                var offset = natJournalOffset + 2 + i * 13;
                var nid = BinaryPrimitives.ReadUInt32LittleEndian(natSummary.AsSpan(offset));
                var version = natSummary[offset + 4];
                var ino = BinaryPrimitives.ReadUInt32LittleEndian(natSummary.AsSpan(offset + 5));
                var blockAddress = BinaryPrimitives.ReadUInt32LittleEndian(natSummary.AsSpan(offset + 9));
                if (nid >= MaxNid || nid < F2fsNode.ReservedNodeCount)
                {
                    Issues.Add(F2fsMaintenanceArea.Nat, "NatJournalNidInvalid", F2fsMaintenanceSeverity.Error,
                        $"NAT journal entry references out-of-range nid {nid}.", block: (uint)summaryStart);
                    CheckpointNeedsRewrite = true;
                    continue;
                }

                if (!_natJournal.TryAdd(checked((int)nid),
                        new F2fsMaintenanceNatJournalEntry { Nid = nid, Version = version, Ino = ino, BlockAddress = blockAddress }))
                {
                    Issues.Add(F2fsMaintenanceArea.Nat, "NatJournalDuplicate", F2fsMaintenanceSeverity.Error,
                        $"NAT journal contains duplicate nid {nid}.", block: (uint)summaryStart);
                    CheckpointNeedsRewrite = true;
                }
            }
        }

        var sitSummaryBlock = compact ? summaryStart : summaryStart + 2;
        var sitJournalOffset = compact ? F2fsMaintenanceConstants.SummaryJournalSize : F2fsMaintenanceConstants.SummaryJournalBase;
        var sitSummary = ReadBlockBytes(sitSummaryBlock);
        var sitCount = BinaryPrimitives.ReadUInt16LittleEndian(sitSummary.AsSpan(sitJournalOffset));
        if (sitCount > F2fsMaintenanceConstants.SitJournalMaxEntries)
        {
            Issues.Add(F2fsMaintenanceArea.Summary, "SitJournalInvalid", F2fsMaintenanceSeverity.Error,
                $"SIT journal entry count {sitCount} exceeds {F2fsMaintenanceConstants.SitJournalMaxEntries}.",
                block: (uint)sitSummaryBlock);
            CheckpointNeedsRewrite = true;
            return;
        }

        for (var i = 0; i < sitCount; i++)
        {
            var offset = sitJournalOffset + 2 + i * 78;
            var segno = BinaryPrimitives.ReadUInt32LittleEndian(sitSummary.AsSpan(offset));
            if (segno >= Geometry!.Superblock.SegmentCountMain)
            {
                Issues.Add(F2fsMaintenanceArea.Sit, "SitJournalSegmentInvalid", F2fsMaintenanceSeverity.Error,
                    $"SIT journal entry references out-of-range segment {segno}.", block: (uint)sitSummaryBlock);
                CheckpointNeedsRewrite = true;
                continue;
            }

            var entryOffset = offset + 4;
            var rawVBlocks = BinaryPrimitives.ReadUInt16LittleEndian(sitSummary.AsSpan(entryOffset));
            var map = sitSummary.AsSpan(entryOffset + 2, F2fsMaintenanceConstants.SitValidMapSize).ToArray();
            var mtime = BinaryPrimitives.ReadUInt64LittleEndian(sitSummary.AsSpan(entryOffset + 66));
            var journal = new F2fsMaintenanceSitJournalEntry
            {
                SegmentNumber = segno,
                ValidBlocks = (ushort)(rawVBlocks & 0x03FF),
                Type = (byte)(rawVBlocks >> 10),
                ValidMap = map,
                ModificationTimestamp = mtime,
            };
            if (!_sitJournal.TryAdd(segno, journal))
            {
                Issues.Add(F2fsMaintenanceArea.Sit, "SitJournalDuplicate", F2fsMaintenanceSeverity.Error,
                    $"SIT journal contains duplicate segment {segno}.", block: (uint)sitSummaryBlock);
                CheckpointNeedsRewrite = true;
            }
        }
    }

    private void LoadSitSegments()
    {
        var geometry = RequireGeometry();
        var sb = geometry.Superblock;
        var segmentCount = sb.SegmentCountMain;
        var segments = new F2fsMaintenanceSegment[segmentCount];
        for (var segno = 0u; segno < segmentCount; segno++)
        {
            var segment = new F2fsMaintenanceSegment();
            var blockOffset = segno / F2fsMaintenanceConstants.SitEntryPerBlock;
            var sitBlockAddress = CurrentSitBlockAddress(blockOffset);
            var block = ReadBlockBytes(sitBlockAddress);
            var offset = checked((int)(segno % F2fsMaintenanceConstants.SitEntryPerBlock) * F2fsMaintenanceConstants.SitEntrySize);
            var rawVBlocks = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(offset));
            segment.ValidBlocks = (ushort)(rawVBlocks & 0x03FF);
            segment.Type = (byte)(rawVBlocks >> 10);
            block.AsSpan(offset + 2, F2fsMaintenanceConstants.SitValidMapSize).CopyTo(segment.ValidMap);
            segment.ModificationTimestamp = BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(offset + 66));
            segments[segno] = segment;
        }

        foreach (var pair in _sitJournal)
        {
            var segment = segments[pair.Key];
            segment.ValidBlocks = pair.Value.ValidBlocks;
            segment.Type = pair.Value.Type;
            pair.Value.ValidMap.CopyTo(segment.ValidMap, 0);
            segment.ModificationTimestamp = pair.Value.ModificationTimestamp;
            segment.HasJournalOverride = true;
        }

        for (var segno = 0u; segno < segmentCount; segno++)
        {
            var segment = segments[segno];
            var bits = segment.CountValidBits();
            if (segment.Type > 5)
            {
                Issues.Add(F2fsMaintenanceArea.Sit, "SitSegmentTypeInvalid", F2fsMaintenanceSeverity.Error,
                    $"Segment {segno} has invalid type {segment.Type}.", segment: segno);
                CheckpointNeedsRewrite = true;
            }

            if (segment.ValidBlocks > F2fsMaintenanceConstants.BlocksPerSegment || segment.ValidBlocks != bits)
            {
                Issues.Add(F2fsMaintenanceArea.Sit, "SitValidCountMismatch", F2fsMaintenanceSeverity.Error,
                    $"Segment {segno} declares {segment.ValidBlocks} valid blocks but its map marks {bits}.",
                    segment: segno);
                CheckpointNeedsRewrite = true;
            }
        }

        Segments = segments;
    }

    private void LoadOrphans()
    {
        var pack = SelectedPack!;
        var sb = RequireGeometry().Superblock;
        if ((pack.Flags & F2fsMaintenanceConstants.FlagOrphanPresent) == 0)
        {
            return;
        }

        var orphanBlocks = pack.StartSummary > 1 + sb.CpPayload ? pack.StartSummary - 1 - sb.CpPayload : 0u;
        if (orphanBlocks > (uint)RequireGeometry().BlocksPerSegment)
        {
            Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanBlockCountInvalid", F2fsMaintenanceSeverity.Error,
                $"Checkpoint reserves {orphanBlocks} orphan blocks.", block: (uint)pack.StartBlock);
            CheckpointNeedsRewrite = true;
            return;
        }

        var seen = new HashSet<uint>();
        for (var i = 0u; i < orphanBlocks; i++)
        {
            var block = ReadBlockBytes(pack.StartBlock + 1 + sb.CpPayload + i);
            var count = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(4088));
            if (count > 1020)
            {
                Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanEntryCountInvalid", F2fsMaintenanceSeverity.Error,
                    $"Orphan block {i} declares {count} entries.", block: (uint)(pack.StartBlock + 1 + sb.CpPayload + i));
                CheckpointNeedsRewrite = true;
                continue;
            }

            for (var j = 0u; j < count; j++)
            {
                var ino = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(checked((int)j * 4)));
                if (ino < F2fsNode.ReservedNodeCount || ino >= MaxNid)
                {
                    Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanInodeInvalid", F2fsMaintenanceSeverity.Error,
                        $"Orphan entry references invalid inode {ino}.", block: (uint)(pack.StartBlock + 1 + sb.CpPayload + i));
                    CheckpointNeedsRewrite = true;
                    continue;
                }

                if (!seen.Add(ino))
                {
                    Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanInodeDuplicate", F2fsMaintenanceSeverity.Warning,
                        $"Orphan list contains duplicate inode {ino}.", inode: ino);
                    continue;
                }

                _orphanInodes.Add(ino);
                Issues.Add(F2fsMaintenanceArea.Orphan, "OrphanListed", F2fsMaintenanceSeverity.Warning,
                    $"Checkpoint orphan list records inode {ino}.", inode: ino);
            }
        }
    }
}