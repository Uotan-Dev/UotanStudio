using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed partial class ErofsMaintenanceInspector
{
    private const byte LclusterPlain = 0;
    private const byte LclusterHead1 = 1;
    private const byte LclusterNonHead = 2;
    private const byte LclusterHead2 = 3;
    private const int CompactDenseVcount = 16;
    private const int CompactDenseTwoByteSlotLclusterBits = 12;
    private const int CompactIndexMaxLclusterBits = 14;

    private readonly record struct LclusterRow(byte Type, int ClusterOfs, long Pblk, int CompressedBlocks, uint Delta0,
        bool PartialReference, bool Valid);

    private void ValidateCompressedInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ErofsInodeDataSummary summary)
    {
        if (inode.Size > (ulong)long.MaxValue)
        {
            _issues.Add(ErofsIssueCode.InodeMetadata, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Compressed inode {nid} size {inode.Size} exceeds the addressable byte range.", path, nid);
            return;
        }

        var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
        var headerOffset = ErofsMaintenanceBinary.AlignUp(location.Offset + inode.OnDiskSize + inode.XattrISize, 8);
        if (headerOffset < location.Offset || headerOffset > metadataLength ||
            metadataLength - headerOffset < ZErofsMapHeader.Size)
        {
            _issues.Add(ErofsIssueCode.CompressionMapHeader, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Compressed inode {nid} map header [{headerOffset}, +{ZErofsMapHeader.Size}) lies outside the metadata source.",
                path, nid, location.InMetabox ? null : headerOffset);
            return;
        }

        var headerBytes = new byte[ZErofsMapHeader.Size];
        if (!TryReadMetadata(location.InMetabox, headerOffset, headerBytes.Length, headerBytes, out var failure))
        {
            _issues.Add(ErofsIssueCode.CompressionMapHeader, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Compressed inode {nid} map header cannot be read: {failure}", path, nid);
            return;
        }

        ZErofsMapHeader header;
        try
        {
            header = ZErofsMapHeader.FromBytes(headerBytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _issues.Add(ErofsIssueCode.CompressionMapHeader, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Compressed inode {nid} map header is invalid: {ex.Message}", path, nid);
            return;
        }

        if ((header.Advise & ~0x3F) != 0)
        {
            _issues.Add(ErofsIssueCode.CompressionMapHeader, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Compressed inode {nid} map header carries undefined advise bits 0x{header.Advise & ~0x3F:X4}.",
                path, nid, location.InMetabox ? null : headerOffset + 4);
            return;
        }

        if (header.IsFragmentInode)
        {
            ValidateFragmentInode(inode, location, nid, path, headerBytes, summary);
            return;
        }

        if (inode.DataLayout == ErofsDataLayout.Compressed && header.HasExtents)
        {
            ValidateExtentInode(inode, location, nid, path, header, headerBytes, headerOffset, metadataLength, summary);
        }
        else
        {
            ValidateLclusterInode(inode, location, nid, path, header, headerOffset, metadataLength, summary);
        }

        SetPrimaryAlgorithm(summary);
    }

    private void ValidateFragmentInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        byte[] headerBytes, ErofsInodeDataSummary summary)
    {
        var fragmentOffset = BinaryPrimitives.ReadUInt64LittleEndian(headerBytes) & ~(1UL << 63);
        summary.IsFragment = true;
        var valid = ValidateFragmentReference(fragmentOffset, inode.Size, path, nid, null, null);
        if (!valid)
        {
            return;
        }

        var logicalLength = inode.Size <= (ulong)long.MaxValue ? (long)inode.Size : long.MaxValue;
        summary.StoredBytes = logicalLength;
        summary.Extents.Add(new ErofsDumpExtent
        {
            Path = path ?? "[hidden]",
            Nid = nid,
            Index = 0,
            Kind = ErofsDumpExtentKind.Fragment,
            LogicalOffset = 0,
            LogicalLength = logicalLength,
            PhysicalOffset = fragmentOffset > long.MaxValue ? long.MaxValue : (long)fragmentOffset,
            PhysicalLength = logicalLength,
            Storage = ErofsDumpStorage.PackedInode,
            TailPacked = false,
            PartialReference = false,
            Interlaced = false,
        });
    }

    private bool ValidateFragmentReference(ulong fragmentOffset, ulong length, string? path, ulong nid, long? offsetHint,
        object? _)
    {
        if (_sb is not { } sb || sb.PackedNid == 0)
        {
            _issues.Add(ErofsIssueCode.CompressionFragment, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} references a fragment but the superblock declares no packed inode.", path, nid, offsetHint);
            return false;
        }

        if (_packedInodeSize is not { } packedSize)
        {
            _issues.Add(ErofsIssueCode.CompressionFragment, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} references packed inode {sb.PackedNid}, which is unavailable or invalid.", path, nid, offsetHint);
            return false;
        }

        if (fragmentOffset > packedSize || length > packedSize - fragmentOffset)
        {
            _issues.Add(ErofsIssueCode.CompressionFragment, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} fragment [{fragmentOffset}, +{length}) exceeds the packed inode size {packedSize}.",
                path, nid, offsetHint);
            return false;
        }

        return true;
    }

    private void ValidateExtentInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ZErofsMapHeader header, byte[] headerBytes, long headerOffset, long metadataLength, ErofsInodeDataSummary summary)
    {
        var recordSize = ZErofsMapHeader.ExtentRecordSize(header.Advise);
        var clusterBits = _blockBits + (header.ClusterBits & ZErofsMapHeader.LclusterBitsMask);
        if (clusterBits > 23)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} extent cluster shift {clusterBits} exceeds the supported limit.", path, nid);
            return;
        }

        var clusterSize = 1L << clusterBits;
        if (clusterSize > ErofsCompression.MaxPclusterDecompressedSize)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} extent cluster size {clusterSize} exceeds the decompression budget.", path, nid);
            return;
        }

        summary.LogicalClusterSize = (int)clusterSize;
        if (recordSize is 4 or 8)
        {
            ValidateShortExtents(inode, location, nid, path, header, headerOffset, metadataLength, clusterBits,
                clusterSize, recordSize, summary);
            return;
        }

        ValidateLongExtents(inode, location, nid, path, header, headerBytes, headerOffset, metadataLength, recordSize,
            summary);
    }

    private void ValidateShortExtents(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ZErofsMapHeader header, long headerOffset, long metadataLength, int clusterBits, long clusterSize,
        int recordSize, ErofsInodeDataSummary summary)
    {
        if (inode.Size == 0)
        {
            return;
        }

        var count = ((long)inode.Size - 1) / clusterSize + 1;
        if (count > 1 << 24)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} short extent count {count} exceeds the supported limit.", path, nid);
            return;
        }

        ReserveIndexRecords(count, path, nid);
        summary.ExtentCount = (int)count;
        var extentsBase = ZErofsMapHeader.ExtentAreaBase(headerOffset, recordSize);
        long indexBase;
        long runningPhysical = 0;
        if (recordSize == 4)
        {
            if (extentsBase < 0 || extentsBase > metadataLength || metadataLength - extentsBase < 8)
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} short extent initial physical address lies outside the metadata source.", path, nid);
                return;
            }

            Span<byte> initial = stackalloc byte[8];
            if (!TryReadMetadata(location.InMetabox, extentsBase, 8, initial, out var failure))
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} short extent initial physical address cannot be read: {failure}", path, nid);
                return;
            }

            runningPhysical = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(initial));
            indexBase = extentsBase + 8;
        }
        else
        {
            indexBase = extentsBase;
        }

        var areaLength = checked(count * recordSize);
        if (indexBase < 0 || indexBase > metadataLength || areaLength > metadataLength - indexBase)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} short extent area [{indexBase}, +{areaLength}) lies outside the metadata source.", path, nid);
            return;
        }

        var invalid = false;
        for (var i = 0L; i < count; i++)
        {
            _ct.ThrowIfCancellationRequested();
            var record = new byte[recordSize];
            if (!TryReadMetadata(location.InMetabox, indexBase + i * recordSize, recordSize, record, out var failure))
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} short extent record {i} cannot be read: {failure}", path, nid);
                return;
            }

            var plenRaw = BinaryPrimitives.ReadUInt32LittleEndian(record);
            var physicalLength = (long)(plenRaw & ZErofsMapHeader.ExtentPlenMask);
            var format = plenRaw >> ZErofsMapHeader.ExtentPlenFmtBit;
            var logicalStart = i * clusterSize;
            var logicalLength = Math.Min(clusterSize, (long)inode.Size - logicalStart);
            long physical;
            if (recordSize == 8)
            {
                physical = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(4));
            }
            else
            {
                physical = runningPhysical;
            }

            var index = (int)i;
            if (format > 4)
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} short extent {i} uses unknown format {format}.", path, nid);
                invalid = true;
            }
            else if (i == count - 1 && header.HasFragmentPcluster)
            {
                if (physical < 0 || physical > uint.MaxValue)
                {
                    _issues.Add(ErofsIssueCode.CompressionFragment, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} fragment extent {i} has an invalid physical high word {physical}.", path, nid);
                    invalid = true;
                }
                else if (ValidateFragmentReference(((ulong)physical << 32) | plenRaw, (ulong)logicalLength, path, nid, null, null))
                {
                    AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Fragment, logicalStart, logicalLength,
                        (long)(((ulong)physical << 32) | plenRaw), logicalLength, ErofsDumpStorage.PackedInode, null, 0,
                        false, false, false);
                    AddStored(summary, logicalLength);
                }
                else
                {
                    invalid = true;
                }
            }
            else if (physicalLength == 0)
            {
                AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Zero, logicalStart, logicalLength, 0, 0,
                    ErofsDumpStorage.None, null, 0, false, false, false);
            }
            else if (format == 0)
            {
                if (physicalLength < logicalLength)
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} plain short extent {i} physical length {physicalLength} is shorter than its logical length {logicalLength}.",
                        path, nid);
                    invalid = true;
                }
                else if (ValidatePrimaryDataRange(physical, physicalLength, ErofsIssueCode.CompressionExtent,
                    $"Inode {nid} plain short extent {i}", path, nid))
                {
                    AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Plain, logicalStart, logicalLength,
                        physical, physicalLength, ErofsDumpStorage.Image, null, 0, false, false, false);
                    AddStored(summary, physicalLength);
                    if (_collectDump)
                    {
                        AddPrimaryRange(physical, physicalLength);
                    }
                }
                else
                {
                    invalid = true;
                }
            }
            else
            {
                var algorithm = (ErofsCompressionAlgorithm)(format - 1);
                if (algorithm is < ErofsCompressionAlgorithm.Lz4 or > ErofsCompressionAlgorithm.Zstd)
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} short extent {i} uses unknown compression algorithm {format - 1}.", path, nid);
                    invalid = true;
                }
                else if (!ValidateCompressedRange(physical, physicalLength, logicalLength,
                    $"Inode {nid} compressed short extent {i}", path, nid))
                {
                    invalid = true;
                }
                else
                {
                    AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Compressed, logicalStart, logicalLength,
                        physical, physicalLength, ErofsDumpStorage.Image, algorithm, 1, false, false, false);
                    AddStored(summary, physicalLength);
                    if (_collectDump)
                    {
                        AddPrimaryRange(physical, physicalLength);
                    }
                }
            }

            if (recordSize == 4)
            {
                if (physicalLength < 0 || physical > long.MaxValue - physicalLength)
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} short extent physical address overflows at record {i}.", path, nid);
                    return;
                }

                runningPhysical = physical + physicalLength;
            }
        }

        _ = invalid;
    }

    private void ValidateLongExtents(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ZErofsMapHeader header, byte[] headerBytes, long headerOffset, long metadataLength, int recordSize,
        ErofsInodeDataSummary summary)
    {
        var extentCount = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(headerBytes) | ((ulong)header.ExtentsHi << 32);
        if (inode.Size == 0 && extentCount == 0)
        {
            return;
        }

        if (extentCount == 0)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} carries no extent records for a nonempty file.", path, nid);
            return;
        }

        if (extentCount > 1 << 24)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} extent count {extentCount} exceeds the supported limit.", path, nid);
            return;
        }

        ReserveIndexRecords((long)extentCount, path, nid);
        summary.ExtentCount = (int)extentCount;
        var extentsBase = ZErofsMapHeader.ExtentAreaBase(headerOffset, recordSize);
        var areaLength = checked(extentCount * (ulong)recordSize);
        if (extentsBase < 0 || extentsBase > metadataLength || areaLength > (ulong)(metadataLength - extentsBase))
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} extent area [{extentsBase}, +{areaLength}) lies outside the metadata source.", path, nid);
            return;
        }

        var logicalOffset = 0UL;
        var failed = false;
        for (var i = 0UL; i < extentCount; i++)
        {
            _ct.ThrowIfCancellationRequested();
            var record = new byte[recordSize];
            if (!TryReadMetadata(location.InMetabox, extentsBase + (long)i * recordSize, recordSize, record, out var failure))
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} extent record {i} cannot be read: {failure}", path, nid);
                return;
            }

            var plenRaw = BinaryPrimitives.ReadUInt32LittleEndian(record);
            var physicalLength = (long)(plenRaw & ZErofsMapHeader.ExtentPlenMask);
            var format = plenRaw >> ZErofsMapHeader.ExtentPlenFmtBit;
            var logicalStart = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(12)) |
                (recordSize > 16 ? (ulong)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(16)) << 32 : 0);
            if (logicalStart != logicalOffset)
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} extent {i} starts at logical offset {logicalStart}; expected {logicalOffset}.", path, nid);
                return;
            }

            ulong logicalEnd;
            if (i + 1 < extentCount)
            {
                var next = new byte[recordSize];
                if (!TryReadMetadata(location.InMetabox, extentsBase + (long)(i + 1) * recordSize, recordSize, next,
                    out var nextFailure))
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} extent record {i + 1} cannot be read: {nextFailure}", path, nid);
                    return;
                }

                logicalEnd = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(next.AsSpan(12)) |
                    (recordSize > 16 ? (ulong)BinaryPrimitives.ReadUInt32LittleEndian(next.AsSpan(16)) << 32 : 0);
            }
            else
            {
                logicalEnd = inode.Size;
            }

            if (logicalEnd <= logicalStart || logicalEnd > inode.Size)
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} extent {i} has invalid logical range [{logicalStart}, {logicalEnd}).", path, nid);
                return;
            }

            var logicalLength = (long)(logicalEnd - logicalStart);
            var physicalOffset = (long)(BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(4)) |
                ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(8)) << 32));
            var index = (int)i;
            if (format > 4)
            {
                _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                    $"Inode {nid} extent {i} uses unknown format {format}.", path, nid);
                failed = true;
            }
            else if (i + 1 == extentCount && header.HasFragmentPcluster)
            {
                if (physicalOffset < 0 || physicalOffset > uint.MaxValue)
                {
                    _issues.Add(ErofsIssueCode.CompressionFragment, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} fragment extent {i} has an invalid physical high word {physicalOffset}.", path, nid);
                    failed = true;
                }
                else
                {
                    var fragmentOffset = ((ulong)physicalOffset << 32) | plenRaw;
                    if (ValidateFragmentReference(fragmentOffset, (ulong)logicalLength, path, nid, null, null))
                    {
                        AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Fragment, (long)logicalStart, logicalLength,
                            fragmentOffset > long.MaxValue ? long.MaxValue : (long)fragmentOffset, logicalLength,
                            ErofsDumpStorage.PackedInode, null, 0, false, false, false);
                        AddStored(summary, logicalLength);
                    }
                    else
                    {
                        failed = true;
                    }
                }
            }
            else if (physicalLength == 0)
            {
                AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Zero, (long)logicalStart, logicalLength, 0, 0,
                    ErofsDumpStorage.None, null, 0, false, false, false);
            }
            else if (format == 0)
            {
                if (physicalLength < logicalLength)
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} plain extent {i} physical length {physicalLength} is shorter than its logical length {logicalLength}.",
                        path, nid);
                    failed = true;
                }
                else if (ValidatePrimaryDataRange(physicalOffset, physicalLength, ErofsIssueCode.CompressionExtent,
                    $"Inode {nid} plain extent {i}", path, nid))
                {
                    AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Plain, (long)logicalStart, logicalLength,
                        physicalOffset, physicalLength, ErofsDumpStorage.Image, null, 0, false, false, false);
                    AddStored(summary, physicalLength);
                    if (_collectDump)
                    {
                        AddPrimaryRange(physicalOffset, physicalLength);
                    }
                }
                else
                {
                    failed = true;
                }
            }
            else
            {
                var algorithm = (ErofsCompressionAlgorithm)(format - 1);
                if (algorithm is < ErofsCompressionAlgorithm.Lz4 or > ErofsCompressionAlgorithm.Zstd)
                {
                    _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                        $"Inode {nid} extent {i} uses unknown compression algorithm {format - 1}.", path, nid);
                    failed = true;
                }
                else if (!ValidateCompressedRange(physicalOffset, physicalLength, logicalLength,
                    $"Inode {nid} compressed extent {i}", path, nid))
                {
                    failed = true;
                }
                else
                {
                    AddExtent(summary, path, nid, index, ErofsDumpExtentKind.Compressed, (long)logicalStart, logicalLength,
                        physicalOffset, physicalLength, ErofsDumpStorage.Image, algorithm, 1, false, false, false);
                    AddStored(summary, physicalLength);
                    if (_collectDump)
                    {
                        AddPrimaryRange(physicalOffset, physicalLength);
                    }
                }
            }

            logicalOffset = logicalEnd;
        }

        if (!failed && logicalOffset != inode.Size)
        {
            _issues.Add(ErofsIssueCode.CompressionExtent, ErofsCheckSeverity.Error, ErofsCheckCategory.Extent,
                $"Inode {nid} extents cover {logicalOffset} of {inode.Size} bytes.", path, nid);
        }
    }

    private void ValidateLclusterInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ZErofsMapHeader header, long headerOffset, long metadataLength, ErofsInodeDataSummary summary)
    {
        var lclusterBits = _blockBits + (header.ClusterBits & ZErofsMapHeader.LclusterBitsMask);
        if (lclusterBits > CompactIndexMaxLclusterBits)
        {
            _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} logical cluster shift {lclusterBits} exceeds the {CompactIndexMaxLclusterBits}-bit limit.",
                path, nid);
            return;
        }

        var lclusterSize = 1 << lclusterBits;
        summary.LogicalClusterSize = lclusterSize;
        var totalIdx = ErofsCompression.PclusterCount(inode.Size, lclusterSize);
        if (totalIdx == 0)
        {
            return;
        }

        ReserveIndexRecords(totalIdx, path, nid);
        var indexBase = headerOffset + ZErofsMapHeader.Size;
        List<LclusterRow> rows;
        if (inode.DataLayout == ErofsDataLayout.Compressed)
        {
            rows = ReadFullIndex(location, nid, path, header, headerOffset, indexBase, metadataLength, totalIdx,
                lclusterSize);
        }
        else
        {
            rows = ReadCompactIndex(location, nid, path, header, headerOffset, indexBase, metadataLength, totalIdx,
                lclusterBits, lclusterSize);
        }

        if (rows.Count != totalIdx)
        {
            return;
        }

        var indexEnd = ComputeCompressedIndexEnd(inode, header, headerOffset, totalIdx, lclusterBits);
        if (header.HasInlinePcluster && (indexEnd < indexBase || indexEnd > metadataLength))
        {
            _issues.Add(ErofsIssueCode.CompressionTail, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} inline compressed tail starts at {indexEnd}, outside the metadata source.", path, nid);
            return;
        }

        var algorithmHead1 = header.AlgorithmType & ZErofsMapHeader.AlgorithmTypeMask;
        var algorithmHead2 = (header.AlgorithmType >> 4) & ZErofsMapHeader.AlgorithmTypeMask;
        if (algorithmHead1 > (byte)ErofsCompressionAlgorithm.Zstd ||
            algorithmHead2 > (byte)ErofsCompressionAlgorithm.Zstd)
        {
            _issues.Add(ErofsIssueCode.CompressionMapHeader, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} map header names algorithm ids {algorithmHead1} and {algorithmHead2}.", path, nid);
        }

        var inodeSize = (long)inode.Size;
        var lcn = 0L;
        var runIndex = 0;
        while (lcn < totalIdx)
        {
            _ct.ThrowIfCancellationRequested();
            var entry = rows[(int)lcn];
            if (entry.Type == LclusterNonHead)
            {
                lcn++;
                continue;
            }

            if (!entry.Valid)
            {
                lcn++;
                continue;
            }

            var mappedLogicalOffset = lcn * lclusterSize + entry.ClusterOfs;
            if (mappedLogicalOffset >= inodeSize)
            {
                lcn++;
                continue;
            }

            var nextLcn = lcn + 1;
            while (nextLcn < totalIdx && rows[(int)nextLcn].Type == LclusterNonHead)
            {
                nextLcn++;
            }

            long nextMappedLogicalOffset;
            if (nextLcn >= totalIdx)
            {
                nextMappedLogicalOffset = inodeSize;
            }
            else
            {
                var next = rows[(int)nextLcn];
                if (!next.Valid)
                {
                    lcn = nextLcn;
                    continue;
                }

                nextMappedLogicalOffset = nextLcn * lclusterSize + next.ClusterOfs;
            }

            var cappedNext = Math.Min(nextMappedLogicalOffset, inodeSize);
            var llen = cappedNext - mappedLogicalOffset;
            if (llen <= 0)
            {
                lcn = nextLcn;
                continue;
            }

            if (llen > ErofsCompression.MaxPclusterDecompressedSize)
            {
                _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} pcluster at logical offset {mappedLogicalOffset} has decompressed length {llen}.",
                    path, nid);
                lcn = nextLcn;
                continue;
            }

            var isLastExtent = nextMappedLogicalOffset >= inodeSize;
            var isTailPacked = header.HasInlinePcluster && isLastExtent;
            var head1NotBig = entry.Type == LclusterHead1 && !header.HasBigPcluster1;
            var plainOrHead2NotBig = (entry.Type == LclusterPlain || entry.Type == LclusterHead2) && !header.HasBigPcluster2;
            var atEof = (lcn << lclusterBits) >= inodeSize;
            var compressedBlocks = 1;
            if (!isTailPacked && !head1NotBig && !plainOrHead2NotBig && !atEof && lcn + 1 < totalIdx)
            {
                var next = rows[(int)(lcn + 1)];
                if (next.Type != LclusterNonHead)
                {
                    compressedBlocks = 1;
                }
                else if (next.Delta0 != 1 || next.CompressedBlocks <= 0)
                {
                    _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} pcluster at logical cluster {lcn} has an invalid compressed-block count marker.", path, nid);
                    lcn = nextLcn;
                    continue;
                }
                else
                {
                    compressedBlocks = next.CompressedBlocks;
                }
            }

            var compressedByteLen = isTailPacked
                ? header.IdataSize
                : head1NotBig || plainOrHead2NotBig
                    ? 1 << lclusterBits
                    : checked(compressedBlocks * _blockSize);
            var isSemi = entry.Type == LclusterPlain && !header.HasInterlacedPcluster && !isTailPacked &&
                entry.ClusterOfs == 0 && nextLcn > lcn + 1 && llen > lclusterSize &&
                (algorithmHead1 == (byte)ErofsCompressionAlgorithm.Lz4 ||
                 algorithmHead1 == (byte)ErofsCompressionAlgorithm.Deflate);
            var run = runIndex++;
            if (isLastExtent && header.HasFragmentPcluster)
            {
                var fragmentOffset = (ulong)header.FragmentOff;
                if (inode.DataLayout == ErofsDataLayout.Compressed)
                {
                    fragmentOffset |= (ulong)entry.Pblk << 32;
                }

                if (ValidateFragmentReference(fragmentOffset, (ulong)llen, path, nid, null, null))
                {
                    AddExtent(summary, path, nid, run, ErofsDumpExtentKind.Fragment, mappedLogicalOffset, llen,
                        fragmentOffset > long.MaxValue ? long.MaxValue : (long)fragmentOffset, llen,
                        ErofsDumpStorage.PackedInode, null, 0, false, entry.PartialReference, false);
                    AddStored(summary, llen);
                }
            }
            else if (entry.Type == LclusterPlain && !isSemi)
            {
                var dataStart = isTailPacked ? indexEnd : entry.Pblk * _blockSize;
                var storage = isTailPacked ? ErofsDumpStorage.Metadata : ErofsDumpStorage.Image;
                var interlaced = header.HasInterlacedPcluster;
                if (interlaced && llen > _blockSize)
                {
                    _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} interlaced plain pcluster at logical cluster {lcn} has length {llen} > block size {_blockSize}.",
                        path, nid);
                }
                else
                {
                    var physicalLength = interlaced ? _blockSize : llen;
                    var boundsValid = isTailPacked
                        ? dataStart >= 0 && dataStart <= metadataLength && physicalLength <= metadataLength - dataStart
                        : ValidatePrimaryDataRange(dataStart, physicalLength, ErofsIssueCode.CompressionPcluster,
                            $"Inode {nid} plain pcluster at logical cluster {lcn}", path, nid);
                    if (!boundsValid && isTailPacked)
                    {
                        _issues.Add(ErofsIssueCode.CompressionTail, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                            $"Inode {nid} tail-packed plain pcluster at logical cluster {lcn} lies outside the metadata source.",
                            path, nid, location.InMetabox ? null : dataStart);
                    }

                    if (boundsValid)
                    {
                        AddExtent(summary, path, nid, run, ErofsDumpExtentKind.Plain, mappedLogicalOffset, llen,
                            dataStart, physicalLength, storage, null, 0, isTailPacked, entry.PartialReference, interlaced);
                        AddStored(summary, physicalLength);
                        if (storage == ErofsDumpStorage.Image && _collectDump)
                        {
                            AddPrimaryRange(dataStart, physicalLength);
                        }
                    }
                }
            }
            else
            {
                var algorithmId = entry.Type == LclusterHead2 ? algorithmHead2 : algorithmHead1;
                if (algorithmId > (byte)ErofsCompressionAlgorithm.Zstd)
                {
                    _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} encoded pcluster at logical cluster {lcn} names algorithm id {algorithmId}.", path, nid);
                    lcn = nextLcn;
                    continue;
                }

                var dataStart = isTailPacked ? indexEnd : entry.Pblk * _blockSize;
                var storage = isTailPacked ? ErofsDumpStorage.Metadata : ErofsDumpStorage.Image;
                if (compressedByteLen <= 0 || compressedByteLen > ErofsCompression.MaxPclusterSize ||
                    (!isTailPacked && entry.Pblk < 0))
                {
                    _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} encoded pcluster at logical cluster {lcn} has invalid physical length {compressedByteLen}.",
                        path, nid);
                    lcn = nextLcn;
                    continue;
                }

                if (entry.Type == LclusterPlain && llen > compressedByteLen)
                {
                    _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} plain head pcluster at logical cluster {lcn} has logical length {llen} above physical length {compressedByteLen}.",
                        path, nid);
                    lcn = nextLcn;
                    continue;
                }

                if (isSemi && compressedByteLen <= lclusterSize)
                {
                    _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} semi-compressed pcluster at logical cluster {lcn} has no encoded tail.", path, nid);
                    lcn = nextLcn;
                    continue;
                }

                var boundsValid = isTailPacked
                    ? dataStart >= 0 && dataStart <= metadataLength && compressedByteLen <= metadataLength - dataStart
                    : ValidatePrimaryDataRange(dataStart, compressedByteLen, ErofsIssueCode.CompressionPcluster,
                        $"Inode {nid} encoded pcluster at logical cluster {lcn}", path, nid);
                if (!boundsValid && isTailPacked)
                {
                    _issues.Add(ErofsIssueCode.CompressionTail, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} tail-packed encoded pcluster at logical cluster {lcn} lies outside the metadata source.",
                        path, nid, location.InMetabox ? null : dataStart);
                }

                if (boundsValid)
                {
                    AddExtent(summary, path, nid, run, ErofsDumpExtentKind.Compressed, mappedLogicalOffset, llen,
                        dataStart, compressedByteLen, storage, (ErofsCompressionAlgorithm)algorithmId, compressedBlocks,
                        isTailPacked, entry.PartialReference, false);
                    AddStored(summary, compressedByteLen);
                    if (storage == ErofsDumpStorage.Image && _collectDump)
                    {
                        AddPrimaryRange(dataStart, compressedByteLen);
                    }
                }
            }

            lcn = nextLcn;
        }
    }

    private List<LclusterRow> ReadFullIndex(ErofsInodeLocation location, ulong nid, string? path, ZErofsMapHeader header,
        long headerOffset, long indexBase, long metadataLength, int totalIdx, int lclusterSize)
    {
        var rows = new List<LclusterRow>(totalIdx);
        var entryStart = indexBase + ErofsMaintenanceBinary.FullIndexStartPad;
        var totalBytes = (long)totalIdx * ZErofsLclusterIndex.Size;
        if (entryStart < indexBase || entryStart > metadataLength || totalBytes > metadataLength - entryStart)
        {
            _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Inode {nid} full logical-cluster index [{entryStart}, +{totalBytes}) lies outside the metadata source.",
                path, nid);
            return [];
        }

        for (var lcn = 0; lcn < totalIdx; lcn++)
        {
            _ct.ThrowIfCancellationRequested();
            var bytes = new byte[ZErofsLclusterIndex.Size];
            if (!TryReadMetadata(location.InMetabox, entryStart + (long)lcn * ZErofsLclusterIndex.Size, bytes.Length, bytes,
                out var failure))
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} full index entry {lcn} cannot be read: {failure}", path, nid);
                return [];
            }

            var entry = ZErofsLclusterIndex.FromBytes(bytes);
            if ((entry.Advise & ~ZErofsLclusterIndex.KnownAdviseMask) != 0)
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} full index entry {lcn} carries unknown advise bits 0x{entry.Advise & ~ZErofsLclusterIndex.KnownAdviseMask:X4}.",
                    path, nid, location.InMetabox ? null : entryStart + (long)lcn * ZErofsLclusterIndex.Size);
                rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0, 0, 0, false, false));
                continue;
            }

            if (entry.IsNonHead)
            {
                if ((entry.Delta0 & ZErofsLclusterIndex.LiD0CblkCnt) != 0)
                {
                    rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0,
                        ZErofsLclusterIndex.CompressedBlockCount(entry.Delta0), 1, false, true));
                }
                else
                {
                    rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0, 0, entry.Delta0, false, true));
                }

                continue;
            }

            var type = entry.IsHead2 ? LclusterHead2 : entry.IsPlain ? LclusterPlain : LclusterHead1;
            var clusterOfs = entry.ClusterOfs;
            var valid = true;
            if (clusterOfs >= lclusterSize)
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} full index entry {lcn} cluster offset {clusterOfs} is not below {lclusterSize}.",
                    path, nid, location.InMetabox ? null : entryStart + (long)lcn * ZErofsLclusterIndex.Size);
                valid = false;
            }

            rows.Add(new LclusterRow(type, clusterOfs, entry.Blkaddr, 0, 0, entry.IsPartial, valid));
        }

        return rows;
    }

    private List<LclusterRow> ReadCompactIndex(ErofsInodeLocation location, ulong nid, string? path, ZErofsMapHeader header,
        long headerOffset, long indexBase, long metadataLength, int totalIdx, int lclusterBits, int lclusterSize)
    {
        var rows = new List<LclusterRow>(totalIdx);
        var initial = (int)(((32 - indexBase % 32) / 4) & 7);
        var compacted2b = header.HasCompacted2B && initial < totalIdx ? (totalIdx - initial) / 16 * 16 : 0;
        var bigPcluster = header.HasBigPcluster1 || header.HasBigPcluster2;
        long cachedPackStart = -1;
        var pack = new byte[32];
        for (var lcn = 0; lcn < totalIdx; lcn++)
        {
            _ct.ThrowIfCancellationRequested();
            var amortizedShift = 2;
            var pos = indexBase;
            long l = lcn;
            if (l >= initial)
            {
                pos += initial * 4;
                l -= initial;
                if (l < compacted2b)
                {
                    amortizedShift = 1;
                }
                else
                {
                    pos += compacted2b * 2;
                    l -= compacted2b;
                }
            }

            pos += l * (1 << amortizedShift);
            int vcnt;
            if (amortizedShift == 2 && lclusterBits <= CompactIndexMaxLclusterBits)
            {
                vcnt = 2;
            }
            else if (amortizedShift == 1 && lclusterBits <= CompactDenseTwoByteSlotLclusterBits)
            {
                vcnt = CompactDenseVcount;
            }
            else
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} compact index uses unsupported shift {amortizedShift} and lcluster bits {lclusterBits}.", path, nid);
                return [];
            }

            var packSize = vcnt << amortizedShift;
            var bytesInPack = (int)(pos & (packSize - 1));
            var i = bytesInPack >> amortizedShift;
            var packStartRel = pos - indexBase - bytesInPack;
            if (packStartRel < 0)
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} compact index pack for entry {lcn} precedes the index base.", path, nid);
                return [];
            }

            var packAbsolute = indexBase + packStartRel;
            if (packAbsolute < 0 || packAbsolute > metadataLength || packSize > metadataLength - packAbsolute)
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} compact index pack [{packAbsolute}, +{packSize}) lies outside the metadata source.", path, nid);
                return [];
            }

            if (cachedPackStart != packAbsolute)
            {
                if (!TryReadMetadata(location.InMetabox, packAbsolute, packSize, pack.AsSpan(0, packSize), out var failure))
                {
                    _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                        $"Inode {nid} compact index pack cannot be read: {failure}", path, nid);
                    return [];
                }

                cachedPackStart = packAbsolute;
            }

            var lobits = Math.Max(lclusterBits, 12);
            var encodebits = ((packSize - 4) * 8) / vcnt;
            if (!TryDecodeCompactBits(pack, packSize, lobits, encodebits * i, out var lo, out var rawType))
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} compact index entry {lcn} cannot be decoded.", path, nid);
                return [];
            }

            if (rawType == LclusterNonHead)
            {
                if ((lo & (1u << 11)) != 0)
                {
                    rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0, (int)(lo & ~(1u << 11)), 1, false, true));
                }
                else if (i + 1 == vcnt)
                {
                    uint prevLo = 0;
                    if (i > 0)
                    {
                        if (!TryDecodeCompactBits(pack, packSize, lobits, encodebits * (i - 1), out var decodedPrev,
                            out var prevType))
                        {
                            return [];
                        }

                        if (prevType == LclusterNonHead)
                        {
                            prevLo = (decodedPrev & (1u << 11)) != 0 ? 1u : decodedPrev;
                        }
                    }

                    rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0, 0, prevLo + 1, false, true));
                }
                else
                {
                    rows.Add(new LclusterRow(LclusterNonHead, lclusterSize, 0, 0, lo, false, true));
                }

                continue;
            }

            var clusterOfs = (int)lo;
            long nblk;
            var j = i;
            if (!bigPcluster)
            {
                nblk = 1;
                while (j > 0)
                {
                    j--;
                    if (!TryDecodeCompactBits(pack, packSize, lobits, encodebits * j, out var prevLo2, out var prevType2))
                    {
                        return [];
                    }

                    if (prevType2 == LclusterNonHead)
                    {
                        j -= (int)prevLo2;
                    }

                    if (j >= 0)
                    {
                        nblk++;
                    }
                }
            }
            else
            {
                nblk = 0;
                while (j > 0)
                {
                    j--;
                    if (!TryDecodeCompactBits(pack, packSize, lobits, encodebits * j, out var prevLo3, out var prevType3))
                    {
                        return [];
                    }

                    if (prevType3 == LclusterNonHead)
                    {
                        if ((prevLo3 & (1u << 11)) != 0)
                        {
                            j--;
                            nblk += prevLo3 & ~(1u << 11);
                            continue;
                        }

                        if (prevLo3 <= 1)
                        {
                            _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                                $"Inode {nid} compact index entry {lcn} has a corrupt big-pcluster delta.", path, nid);
                            return [];
                        }

                        j -= (int)prevLo3 - 2;
                        continue;
                    }

                    nblk++;
                }
            }

            var packBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(pack.AsSpan(packSize - 4, 4));
            var pblk = packBlkaddr + nblk;
            var type = rawType == LclusterHead2 ? LclusterHead2 : rawType == LclusterPlain ? LclusterPlain : LclusterHead1;
            var valid = true;
            if (clusterOfs >= lclusterSize)
            {
                _issues.Add(ErofsIssueCode.CompressionIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                    $"Inode {nid} compact index entry {lcn} cluster offset {clusterOfs} is not below {lclusterSize}.",
                    path, nid);
                valid = false;
            }

            rows.Add(new LclusterRow(type, clusterOfs, pblk, 0, 0, false, valid));
        }

        return rows;
    }

    private static bool TryDecodeCompactBits(byte[] pack, int packSize, int lobits, int bitPos, out uint lo, out byte type)
    {
        lo = 0;
        type = 0;
        var byteOffset = bitPos >> 3;
        if (byteOffset < 0 || byteOffset + 4 > packSize)
        {
            return false;
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(pack.AsSpan(byteOffset, 4)) >> (bitPos & 7);
        lo = value & ((1u << lobits) - 1);
        type = (byte)((value >> lobits) & 3);
        return true;
    }

    private static long ComputeCompressedIndexEnd(ErofsInode inode, ZErofsMapHeader header, long headerOffset,
        int totalIdx, int lclusterBits)
    {
        _ = header;
        _ = lclusterBits;
        if (inode.DataLayout == ErofsDataLayout.Compressed)
        {
            return headerOffset + ZErofsMapHeader.Size + ErofsMaintenanceBinary.FullIndexStartPad +
                (long)totalIdx * ZErofsLclusterIndex.Size;
        }

        var start = headerOffset + ZErofsMapHeader.Size;
        var initial = (int)(((32 - start % 32) / 4) & 7);
        var compact = header.HasCompacted2B && initial < totalIdx ? (totalIdx - initial) / 16 * 16 : 0;
        var last = totalIdx - 1;
        var width = 4;
        if (last >= initial)
        {
            start += initial * 4;
            last -= initial;
            if (last < compact)
            {
                width = 2;
            }
            else
            {
                start += compact * 2;
                last -= compact;
            }
        }

        var position = checked(start + (long)last * width);
        var packSize = width == 2 ? 32 : 8;
        return ErofsMaintenanceBinary.AlignUp(position + 1, packSize);
    }

    private void ReserveIndexRecords(long count, string? path, ulong nid)
    {
        if (count < 0 || count > int.MaxValue || _extentRecordBudgetUsed > _options.MaximumExtentRecords - count)
        {
            _issues.Stop(ErofsIssueCode.BudgetExtentRecords, ErofsCheckCategory.Budget,
                $"The extent and index record budget of {_options.MaximumExtentRecords} was exhausted at inode {nid}.",
                path, nid);
        }

        _extentRecordBudgetUsed += (int)count;
    }

    private bool ValidatePrimaryDataRange(long offset, long length, ErofsIssueCode code, string what, string? path, ulong nid)
    {
        if (offset < 0 || length < 0 || offset > _primaryLength || length > _primaryLength - offset ||
            (_primaryBlocks > 0 && (offset > _declaredBytes || length > _declaredBytes - offset)))
        {
            _issues.Add(code, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"{what} range [{offset}, +{length}) lies outside the primary device.", path, nid);
            return false;
        }

        return true;
    }

    private bool ValidateCompressedRange(long offset, long length, long logicalLength, string what, string? path, ulong nid)
    {
        if (length <= 0 || length > ErofsCompression.MaxPclusterSize || logicalLength <= 0 ||
            logicalLength > ErofsCompression.MaxPclusterDecompressedSize)
        {
            _issues.Add(ErofsIssueCode.CompressionPcluster, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"{what} has invalid physical length {length} or logical length {logicalLength}.", path, nid);
            return false;
        }

        return ValidatePrimaryDataRange(offset, length, ErofsIssueCode.CompressionPcluster, what, path, nid);
    }

    private static void AddExtent(ErofsInodeDataSummary summary, string? path, ulong nid, int index,
        ErofsDumpExtentKind kind, long logicalOffset, long logicalLength, long physicalOffset, long physicalLength,
        ErofsDumpStorage storage, ErofsCompressionAlgorithm? algorithm, int compressedBlocks, bool tailPacked,
        bool partialReference, bool interlaced)
    {
        summary.Extents.Add(new ErofsDumpExtent
        {
            Path = path ?? "[hidden]",
            Nid = nid,
            Index = index,
            Kind = kind,
            LogicalOffset = logicalOffset,
            LogicalLength = logicalLength,
            PhysicalOffset = physicalOffset,
            PhysicalLength = physicalLength,
            Storage = storage,
            Algorithm = algorithm,
            CompressedBlocks = compressedBlocks,
            TailPacked = tailPacked,
            PartialReference = partialReference,
            Interlaced = interlaced,
        });
        if (tailPacked)
        {
            summary.IsTailPacked = true;
        }
    }

    private static void AddStored(ErofsInodeDataSummary summary, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        summary.StoredBytes = summary.StoredBytes > long.MaxValue - amount ? long.MaxValue : summary.StoredBytes + amount;
    }

    private static void SetPrimaryAlgorithm(ErofsInodeDataSummary summary)
    {
        ErofsCompressionAlgorithm? algorithm = null;
        foreach (var extent in summary.Extents)
        {
            if (extent.Algorithm is not { } current)
            {
                continue;
            }

            if (algorithm is null)
            {
                algorithm = current;
            }
            else if (algorithm != current)
            {
                summary.PrimaryAlgorithm = null;
                return;
            }
        }

        summary.PrimaryAlgorithm = algorithm;
    }
}