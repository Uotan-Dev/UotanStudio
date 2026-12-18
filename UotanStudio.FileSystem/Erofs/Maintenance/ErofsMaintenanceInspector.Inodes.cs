using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed partial class ErofsMaintenanceInspector
{
    private ErofsAnalyzedInode? _metaboxContainerInfo;
    private ErofsAnalyzedInode? _packedInodeInfo;

    private void LoadMetaboxData()
    {
        if (_sb is not { } sb || !sb.HasMetabox || sb.MetaBoxNid == 0 ||
            (sb.MetaBoxNid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
        {
            return;
        }

        ErofsInode? container = null;
        ErofsInodeLocation containerLocation = default;
        if (!TryReadInode(sb.MetaBoxNid, out container, out containerLocation, out var containerError))
        {
            _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Metadata-box container inode {sb.MetaBoxNid} cannot be read: {containerError}");
            return;
        }

        var parser = GetParser();
        byte[]? data = null;
        if (parser is null)
        {
            _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Inode,
                $"Metadata-box container data is unavailable: {_parserFailure ?? "the image parser could not be created"}.");
        }
        else
        {
            try
            {
                data = ErofsParserMaintenanceAccess.GetMetaboxBytes(parser);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Inode,
                    $"Metadata-box container data cannot be decoded: {ex.Message}");
            }
        }

        if (data is not null)
        {
            _metaboxData = data;
            _metaboxDataLength = data.Length;
            if ((ulong)data.Length != container.Size)
            {
                _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                    $"Metadata-box container data length {data.Length} differs from its declared size {container.Size}.",
                    inode: sb.MetaBoxNid);
            }
        }

        var info = AnalyzeInodeCore(sb.MetaBoxNid, "[metabox]", hidden: true, container, containerLocation,
            validateXattrs: false);
        if (info is not null)
        {
            _metaboxContainerInfo = info;
            _metaboxInodeDump = info.Dump;
        }
    }

    private void ValidatePackedInode()
    {
        if (_sb is not { } sb || sb.PackedNid == 0 ||
            (sb.PackedNid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
        {
            return;
        }

        if (!TryReadInode(sb.PackedNid, out var packed, out var location, out var error))
        {
            _issues.Add(ErofsIssueCode.CompressionPackedInode, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Packed inode {sb.PackedNid} cannot be read: {error}", inode: sb.PackedNid);
            return;
        }

        var kind = ErofsMaintenanceBinary.KindOf(packed.Mode);
        if (kind is not (ErofsEntryKind.RegularFile or ErofsEntryKind.Directory))
        {
            _issues.Add(ErofsIssueCode.CompressionPackedInode, ErofsCheckSeverity.Error, ErofsCheckCategory.Compression,
                $"Packed inode {sb.PackedNid} has kind {kind}; a regular file or directory is required.", inode: sb.PackedNid);
        }

        var info = AnalyzeInodeCore(sb.PackedNid, "[packed]", hidden: true, packed, location, validateXattrs: false);
        if (info is not null)
        {
            _packedInodeInfo = info;
            _packedInodeDump = info.Dump;
            _packedInodeSize = packed.Size;
            _packedInodeValid = kind is ErofsEntryKind.RegularFile or ErofsEntryKind.Directory && info.IsLayoutValid;
        }
    }

    private void FinishHiddenInodeMetadata()
    {
        FinishHiddenInode(_metaboxContainerInfo);
        FinishHiddenInode(_packedInodeInfo);
    }

    private void FinishHiddenInode(ErofsAnalyzedInode? info)
    {
        if (info is null)
        {
            return;
        }

        var result = ValidateInodeXattrs(info.Inode, info.Location, info.Dump.Path, info.Inode.Nid);
        info.Xattrs = result.Entries;
        info.InlineXattrCount = result.InlineCount;
        info.SharedXattrCount = result.SharedCount;
        info.Dump.XattrCount = result.Entries.Count;
    }

    private bool TryReadInode(ulong nid, out ErofsInode inode, out ErofsInodeLocation location, out string? error)
    {
        inode = null!;
        location = default;
        if (_sb is not { } sb)
        {
            error = "No superblock is available.";
            return false;
        }

        var inMetabox = sb.HasMetabox && (nid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0;
        long offset;
        if (inMetabox)
        {
            if (_metaboxData is not { } metabox)
            {
                error = "METABOX data is unavailable.";
                return false;
            }

            var slot = nid & ~ErofsMaintenanceBinary.MetaboxNidFlag;
            if (slot > (ulong)(metabox.Length / ErofsMaintenanceBinary.CompactInodeSize))
            {
                error = $"METABOX slot {slot} is outside the {metabox.Length}-byte container.";
                return false;
            }

            offset = (long)slot * ErofsMaintenanceBinary.CompactInodeSize;
        }
        else
        {
            if ((nid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
            {
                error = $"Inode {nid} carries the METABOX flag but no METABOX data is available.";
                return false;
            }

            var metaOffset = (long)sb.MetaBlkAddr * _blockSize;
            if (metaOffset < 0 || nid > (ulong)((long.MaxValue - metaOffset) / ErofsMaintenanceBinary.CompactInodeSize))
            {
                error = $"Inode {nid} offset overflows the address space.";
                return false;
            }

            offset = metaOffset + (long)nid * ErofsMaintenanceBinary.CompactInodeSize;
        }

        var first = new byte[ErofsMaintenanceBinary.CompactInodeSize];
        if (!TryReadMetadata(inMetabox, offset, first.Length, first, out var failure))
        {
            error = $"Inode {nid} record cannot be read: {failure}";
            return false;
        }

        var extended = (BinaryPrimitives.ReadUInt16LittleEndian(first) & ErofsInode.FlagExtended) != 0;
        var record = first;
        if (extended)
        {
            record = new byte[ErofsMaintenanceBinary.ExtendedInodeSize];
            if (!TryReadMetadata(inMetabox, offset, record.Length, record, out failure))
            {
                error = $"Inode {nid} extended record cannot be read: {failure}";
                return false;
            }
        }

        try
        {
            inode = ErofsInode.FromBytes(record, nid, _blockBits, inMetabox);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = $"Inode {nid} record is invalid: {ex.Message}";
            return false;
        }

        location = new ErofsInodeLocation(inMetabox, offset);
        error = null;
        return true;
    }

    private bool TryReadPackedRange(long offset, long length, Span<byte> destination)
    {
        if (_sb is not { } sb || sb.PackedNid == 0 || offset < 0 || length < 0 || length > destination.Length)
        {
            return false;
        }

        if (_packedInodeSize is { } packedSize && ((ulong)offset > packedSize || (ulong)length > packedSize - (ulong)offset))
        {
            return false;
        }

        var parser = GetParser();
        if (parser is null)
        {
            return false;
        }

        try
        {
            return ErofsParserMaintenanceAccess.TryReadPackedRange(parser, offset, length, destination);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return false;
        }
    }

    private void EnsurePrefixTable()
    {
        if (_prefixTableLoaded)
        {
            return;
        }

        _prefixTableLoaded = true;
        if (_sb is not { } sb)
        {
            return;
        }

        if (!sb.HasXattrPrefixes || sb.XattrPrefixCount == 0)
        {
            if (sb.XattrPrefixCount != 0)
            {
                _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Warning, ErofsCheckCategory.Xattr,
                    $"The superblock declares {sb.XattrPrefixCount} extended-attribute prefix record(s) without the prefix feature.",
                    offset: ErofsSuperblock.SuperblockOffset + 91);
            }

            return;
        }

        if (sb.XattrPrefixCount > 128)
        {
            _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Extended-attribute prefix count {sb.XattrPrefixCount} exceeds the 128-entry limit.",
                offset: ErofsSuperblock.SuperblockOffset + 91);
            return;
        }

        var tableOffset = ErofsXattr.GetPrefixTableByteOffset(sb.XattrPrefixStart);
        var maximumLength = sb.XattrPrefixCount * 260;
        byte[]? table = null;
        try
        {
            var plain = (sb.FeatureCompat & ErofsSuperblock.CompatPlainXattrPfx) != 0;
            if (!plain && sb.HasMetabox)
            {
                if (_metaboxData is not { } metabox)
                {
                    _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Xattr,
                        "The extended-attribute prefix table in METABOX data is unavailable.");
                    return;
                }

                if (tableOffset < 0 || tableOffset > metabox.Length)
                {
                    _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Extended-attribute prefix table offset {tableOffset} exceeds the METABOX data length {metabox.Length}.");
                    return;
                }

                var length = (int)Math.Min((long)maximumLength, metabox.Length - tableOffset);
                table = metabox.AsSpan((int)tableOffset, length).ToArray();
            }
            else if (!plain && sb.PackedNid != 0)
            {
                var length = maximumLength;
                if (_packedInodeSize is { } packedSize)
                {
                    if ((ulong)tableOffset > packedSize)
                    {
                        _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                            $"Extended-attribute prefix table offset {tableOffset} exceeds the packed inode size {packedSize}.");
                        return;
                    }

                    length = (int)Math.Min((ulong)maximumLength, packedSize - (ulong)tableOffset);
                }

                table = new byte[length];
                if (!TryReadPackedRange(tableOffset, length, table))
                {
                    _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Extended-attribute prefix table range [{tableOffset}, +{length}) cannot be read from the packed inode.");
                    return;
                }
            }
            else
            {
                if (tableOffset < 0 || tableOffset > _primaryLength)
                {
                    _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Extended-attribute prefix table offset {tableOffset} exceeds the primary stream length {_primaryLength}.");
                    return;
                }

                var length = (int)Math.Min((long)maximumLength, _primaryLength - tableOffset);
                table = new byte[length];
                if (!TryReadPrimary(tableOffset, length, table, out var failure))
                {
                    _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Extended-attribute prefix table cannot be read: {failure}", offset: tableOffset);
                    return;
                }
            }

            var parsed = ErofsXattr.ParsePrefixTable(table, sb.XattrPrefixCount);
            _prefixTable = parsed;
            if (_collectDump)
            {
                foreach (var record in parsed)
                {
                    _prefixRecords.Add(new ErofsXattrPrefixRecord
                    {
                        BaseIndex = record.BaseIndex,
                        Infix = record.Infix,
                        Prefix = ErofsXattr.PrefixText(record),
                    });
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _issues.Add(ErofsIssueCode.XattrPrefixTable, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Extended-attribute prefix table is invalid: {ex.Message}");
        }
    }

    private ErofsAnalyzedInode? AnalyzeInodeCore(ulong nid, string path, bool hidden, ErofsInode? preloadedInode,
        ErofsInodeLocation? preloadedLocation, bool validateXattrs)
    {
        if (!hidden && _analyzed.TryGetValue(nid, out var cached))
        {
            return cached;
        }

        ErofsInode inode;
        ErofsInodeLocation location;
        if (preloadedInode is not null && preloadedLocation is { } knownLocation)
        {
            inode = preloadedInode;
            location = knownLocation;
        }
        else if (!TryReadInode(nid, out inode, out location, out var error))
        {
            _issues.Add(ErofsIssueCode.InodeFormat, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} cannot be read: {error}", hidden ? null : path, nid);
            return null;
        }

        _allInodeNids.Add(nid);
        var kind = ErofsMaintenanceBinary.KindOf(inode.Mode);
        if (kind == ErofsEntryKind.Unknown)
        {
            _issues.Add(ErofsIssueCode.InodeType, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} mode 0x{inode.Mode:X4} names no defined file type.", hidden ? null : path, nid,
                location.InMetabox ? null : location.Offset + 4);
        }

        var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
        var recordEnd = (long)location.Offset + inode.OnDiskSize + inode.XattrISize;
        if (recordEnd < location.Offset || recordEnd > metadataLength)
        {
            _issues.Add(ErofsIssueCode.InodeBounds, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} record and extended attributes end at {recordEnd}, beyond the {metadataLength}-byte metadata source.",
                hidden ? null : path, nid, location.InMetabox ? null : location.Offset);
        }

        var layoutValid = (int)inode.DataLayout <= (int)ErofsDataLayout.ChunkBased;
        if (!layoutValid)
        {
            _issues.Add(ErofsIssueCode.InodeFormat, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} uses undefined data layout value {(int)inode.DataLayout}.",
                hidden ? null : path, nid, location.InMetabox ? null : location.Offset);
        }

        var summary = new ErofsInodeDataSummary();
        if (layoutValid && kind is not (ErofsEntryKind.Unknown or ErofsEntryKind.CharacterDevice or
            ErofsEntryKind.BlockDevice or ErofsEntryKind.Fifo or ErofsEntryKind.Socket))
        {
            ValidateInodeData(inode, location, nid, hidden ? null : path, summary);
        }

        XattrValidationResult xattrResult = new()
        {
            Entries = [],
        };
        if (validateXattrs)
        {
            EnsurePrefixTable();
            xattrResult = ValidateInodeXattrs(inode, location, hidden ? null : path, nid);
        }

        var (mtimeSeconds, mtimeNanoseconds) = ResolveTimestamp(inode, location, hidden ? null : path, nid);
        var dumpInode = new ErofsDumpInode
        {
            Path = path,
            Nid = nid,
            Kind = kind,
            Mode = inode.Mode,
            Size = inode.Size,
            Uid = inode.Uid,
            Gid = inode.Gid,
            LinkCount = inode.Nlink,
            ModificationTimeSeconds = mtimeSeconds,
            ModificationTimeNanoseconds = mtimeNanoseconds,
            HasModificationTime = inode.IsExtended || (_sb?.HasCompatMtime ?? false),
            IsExtended = inode.IsExtended,
            IsMetaboxResident = location.InMetabox,
            DataLayout = ErofsMaintenanceBinary.LayoutOf(inode.DataLayout),
            IsCompressed = inode.IsCompressed,
            CompressionAlgorithm = summary.PrimaryAlgorithm,
            LogicalClusterSize = summary.LogicalClusterSize,
            PclusterCount = summary.PclusterCount,
            ExtentCount = summary.ExtentCount,
            ChunkCount = summary.Chunks.Count,
            StoredBytes = summary.StoredBytes,
            XattrCount = xattrResult.Entries.Count,
            IsTailPacked = summary.IsTailPacked,
            IsFragment = summary.IsFragment,
        };

        var info = new ErofsAnalyzedInode
        {
            Inode = inode,
            Location = location,
            Kind = kind,
            Dump = dumpInode,
            Extents = summary.Extents,
            Chunks = summary.Chunks,
            Xattrs = xattrResult.Entries,
            InlineXattrCount = xattrResult.InlineCount,
            SharedXattrCount = xattrResult.SharedCount,
            RequiresExtraDevice = summary.RequiresExtraDevice,
            IsLayoutValid = layoutValid,
        };
        _analyzed[nid] = info;

        if (_collectDump)
        {
            _dumpExtents.AddRange(summary.Extents);
            _dumpChunks.AddRange(summary.Chunks);
            if (!hidden && xattrResult.Entries.Count > 0)
            {
                _dumpXattrSets.Add(new ErofsDumpXattrSet
                {
                    Path = path,
                    Nid = nid,
                    Entries = xattrResult.Entries,
                    InlineCount = xattrResult.InlineCount,
                    SharedCount = xattrResult.SharedCount,
                });
            }
        }

        if (!hidden)
        {
            if (_collectDump)
            {
                _dumpInodes.Add(dumpInode);
            }

            _treeEntries.Add(new ErofsTreeEntry
            {
                Path = path,
                Nid = nid,
                Kind = kind,
                Size = inode.Size,
            });
            if (kind is ErofsEntryKind.RegularFile or ErofsEntryKind.Symlink)
            {
                _payloadCandidates.Add(new ErofsPayloadCandidate
                {
                    Path = path,
                    Nid = nid,
                    Size = inode.Size,
                    RequiresExtraDevice = summary.RequiresExtraDevice,
                });
            }

            if (_treeNids.Add(nid))
            {
                AccumulateTreeStatistics(info);
            }
        }

        return info;
    }

    private (ulong Seconds, uint Nanoseconds) ResolveTimestamp(ErofsInode inode, ErofsInodeLocation location,
        string? path, ulong nid)
    {
        if (inode.IsExtended)
        {
            return (inode.CTime, inode.CTimeNsec);
        }

        var epoch = _sb?.BuildTime ?? 0;
        if (ulong.MaxValue - epoch < inode.Generation)
        {
            _issues.Add(ErofsIssueCode.InodeMetadata, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} compact timestamp overflows the epoch field.", path, nid,
                location.InMetabox ? null : location.Offset + 12);
            return (unchecked(epoch + inode.Generation), _sb?.BuildTimeNsec ?? 0);
        }

        return (epoch + inode.Generation, _sb?.BuildTimeNsec ?? 0);
    }

    private void ValidateInodeData(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ErofsInodeDataSummary summary)
    {
        switch (inode.DataLayout)
        {
            case ErofsDataLayout.Flat:
                ValidateFlatInode(inode, location, nid, path, summary);
                break;
            case ErofsDataLayout.Inline:
                ValidateInlineInode(inode, location, nid, path, summary);
                break;
            case ErofsDataLayout.ChunkBased:
                ValidateChunkInode(inode, location, nid, path, summary);
                break;
            case ErofsDataLayout.Compressed:
            case ErofsDataLayout.CompactIndexes:
                ValidateCompressedInode(inode, location, nid, path, summary);
                break;
        }
    }

    private void ValidateFlatInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ErofsInodeDataSummary summary)
    {
        if (inode.Size == 0)
        {
            return;
        }

        if (inode.Size > (ulong)long.MaxValue)
        {
            _issues.Add(ErofsIssueCode.InodeFlatData, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Flat inode {nid} size {inode.Size} exceeds the addressable byte range.", path, nid);
            return;
        }

        var length = (long)inode.Size;
        var start = (long)inode.AddressField() * _blockSize;
        if (start < 0 || start > _primaryLength || length > _primaryLength - start ||
            (_primaryBlocks > 0 && (start > _declaredBytes || length > _declaredBytes - start)))
        {
            _issues.Add(ErofsIssueCode.InodeFlatData, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Flat inode {nid} data [{start}, +{length}) lies outside the primary device.", path, nid,
                location.InMetabox ? null : location.Offset + 16);
            return;
        }

        summary.StoredBytes = length;
        if (_collectDump)
        {
            AddPrimaryRange(start, length);
        }
    }

    private void ValidateInlineInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ErofsInodeDataSummary summary)
    {
        if (inode.Size > (ulong)long.MaxValue)
        {
            _issues.Add(ErofsIssueCode.InodeInlineData, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inline inode {nid} size {inode.Size} exceeds the addressable byte range.", path, nid);
            return;
        }

        var size = (long)inode.Size;
        var flatLength = size / _blockSize * _blockSize;
        var tailLength = size - flatLength;
        var valid = true;
        if (flatLength > 0)
        {
            var start = (long)inode.AddressField() * _blockSize;
            if (start < 0 || start > _primaryLength || flatLength > _primaryLength - start ||
                (_primaryBlocks > 0 && (start > _declaredBytes || flatLength > _declaredBytes - start)))
            {
                _issues.Add(ErofsIssueCode.InodeInlineData, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                    $"Inline inode {nid} flat prefix [{start}, +{flatLength}) lies outside the primary device.", path, nid,
                    location.InMetabox ? null : location.Offset + 16);
                valid = false;
            }
            else if (_collectDump)
            {
                AddPrimaryRange(start, flatLength);
            }
        }

        if (tailLength > 0)
        {
            var tailStart = location.Offset + inode.InlineDataOffset;
            var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
            var declaredBound = location.InMetabox ? true : _primaryBlocks == 0 ||
                (tailStart <= _declaredBytes && tailLength <= _declaredBytes - tailStart);
            if (tailStart < location.Offset || tailStart > metadataLength || tailLength > metadataLength - tailStart ||
                !declaredBound)
            {
                _issues.Add(ErofsIssueCode.InodeInlineData, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                    $"Inline inode {nid} tail [{tailStart}, +{tailLength}) lies outside the metadata source.", path, nid,
                    location.InMetabox ? null : tailStart);
                valid = false;
            }
        }

        if (valid)
        {
            summary.StoredBytes = size;
        }
    }

    private void ValidateChunkInode(ErofsInode inode, ErofsInodeLocation location, ulong nid, string? path,
        ErofsInodeDataSummary summary)
    {
        if ((inode.ChunkFormat & ~ErofsInode.ChunkFormatAll) != 0)
        {
            _issues.Add(ErofsIssueCode.ChunkFormat, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                $"Chunk inode {nid} chunk format 0x{inode.ChunkFormat:X4} carries undefined bits.", path, nid);
            return;
        }

        if (inode.Chunk48Bit && !inode.UsesChunkIndexes)
        {
            _issues.Add(ErofsIssueCode.ChunkFormat, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                $"Chunk inode {nid} declares 48-bit start blocks without indexed entries.", path, nid);
            return;
        }

        var chunkBits = inode.ChunkFormatBlkBits;
        if (chunkBits > 30)
        {
            _issues.Add(ErofsIssueCode.ChunkFormat, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                $"Chunk inode {nid} chunk block shift {chunkBits} is too large.", path, nid);
            return;
        }

        var chunkSize = (long)_blockSize << chunkBits;
        if (chunkSize <= 0 || inode.Size == 0)
        {
            return;
        }

        var count = (inode.Size - 1) / (ulong)chunkSize + 1;
        if (count > (ulong)_options.MaximumExtentRecords ||
            _extentRecordBudgetUsed + (long)count > _options.MaximumExtentRecords)
        {
            _issues.Stop(ErofsIssueCode.BudgetExtentRecords, ErofsCheckCategory.Budget,
                $"The extent and index record budget of {_options.MaximumExtentRecords} was exhausted by chunk inode {nid}.",
                path, nid);
        }

        _extentRecordBudgetUsed += (int)count;
        var usesIndexes = inode.UsesChunkIndexes;
        var entrySize = usesIndexes ? ErofsInode.ChunkIndexEntrySize : ErofsInode.BlockMapEntrySize;
        var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
        var indexSize = entrySize == 8 ? 8 : 4;
        var indexOffset = (location.Offset + inode.InlineDataOffset + indexSize - 1) & ~(long)(indexSize - 1);
        if (count > int.MaxValue || (long)count * entrySize > ErofsMaintenanceBinary.MaxMetadataComponentSize)
        {
            _issues.Add(ErofsIssueCode.ChunkIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                $"Chunk inode {nid} index table for {count} chunks exceeds the supported metadata size.", path, nid,
                location.InMetabox ? null : indexOffset);
            return;
        }

        var indexBytes = (long)count * entrySize;
        if (indexOffset < location.Offset || indexOffset > metadataLength || indexBytes > metadataLength - indexOffset)
        {
            _issues.Add(ErofsIssueCode.ChunkIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                $"Chunk inode {nid} index table [{indexOffset}, +{indexBytes}) lies outside the metadata source.", path, nid,
                location.InMetabox ? null : indexOffset);
            return;
        }

        var deviceMask = System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(_sb?.ExtraDevices ?? 0) + 1) - 1;
        var bufferSize = (int)Math.Min(indexBytes, 65536);
        var buffer = new byte[bufferSize];
        var remaining = inode.Size;
        var logicalOffset = 0L;
        for (var i = 0L; i < (long)count && remaining > 0; i++)
        {
            _ct.ThrowIfCancellationRequested();
            var entryOffset = i * entrySize;
            if (entryOffset % buffer.Length == 0)
            {
                var toRead = (int)Math.Min(buffer.Length, indexBytes - entryOffset);
                if (!TryReadMetadata(location.InMetabox, indexOffset + entryOffset, toRead, buffer.AsSpan(0, toRead), out var failure))
                {
                    _issues.Add(ErofsIssueCode.ChunkIndex, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                        $"Chunk inode {nid} index table cannot be read: {failure}", path, nid);
                    return;
                }
            }

            var inBuffer = (int)(entryOffset % buffer.Length);
            var slot = buffer.AsSpan(inBuffer, entrySize);
            ulong startBlock;
            var deviceId = 0;
            if (usesIndexes)
            {
                var high = BinaryPrimitives.ReadUInt16LittleEndian(slot);
                var rawDevice = BinaryPrimitives.ReadUInt16LittleEndian(slot[2..]);
                deviceId = (int)(rawDevice & deviceMask);
                if ((rawDevice & ~deviceMask) != 0)
                {
                    _issues.Add(ErofsIssueCode.ChunkIndex, ErofsCheckSeverity.Warning, ErofsCheckCategory.Chunk,
                        $"Chunk entry {i} of inode {nid} has reserved device bits 0x{rawDevice & ~deviceMask:X4}.",
                        path, nid, location.InMetabox ? null : indexOffset + entryOffset + 2);
                }

                startBlock = BinaryPrimitives.ReadUInt32LittleEndian(slot[4..]);
                if (inode.Chunk48Bit)
                {
                    startBlock |= (ulong)high << 32;
                }
                else if (high != 0)
                {
                    _issues.Add(ErofsIssueCode.ChunkIndex, ErofsCheckSeverity.Warning, ErofsCheckCategory.Chunk,
                        $"Chunk entry {i} of inode {nid} has nonzero reserved high block bits 0x{high:X4}.",
                        path, nid, location.InMetabox ? null : indexOffset + entryOffset);
                }
            }
            else
            {
                startBlock = BinaryPrimitives.ReadUInt32LittleEndian(slot);
            }

            var chunkLength = (long)Math.Min((ulong)chunkSize, remaining);
            var holeValue = inode.Chunk48Bit ? 0xFFFFFFFFFFFFUL : uint.MaxValue;
            var isHole = startBlock == holeValue;
            var chunk = new ErofsDumpChunk
            {
                Nid = nid,
                Index = (int)i,
                LogicalOffset = logicalOffset,
                LogicalLength = chunkLength,
                DeviceId = deviceId,
                StartBlock = startBlock,
                PhysicalOffset = isHole ? 0 : checked((long)startBlock * _blockSize),
                IsHole = isHole,
            };
            if (!isHole)
            {
                if (deviceId > (_sb?.ExtraDevices ?? 0))
                {
                    _issues.Add(ErofsIssueCode.ChunkDevice, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                        $"Chunk entry {i} of inode {nid} references device {deviceId}; only {(_sb?.ExtraDevices ?? 0) + 1} device(s) exist.",
                        path, nid);
                    chunk = null;
                }
                else if (deviceId == 0 && _extraDeviceSlots.Length > 0)
                {
                    for (var mappedId = 1; mappedId < _deviceSlots.Length; mappedId++)
                    {
                        var mapped = _deviceSlots[mappedId];
                        if (mapped is not null && mapped.UniAddr != 0 && startBlock >= mapped.UniAddr &&
                            startBlock - mapped.UniAddr < mapped.Blocks)
                        {
                            deviceId = mappedId;
                            startBlock -= mapped.UniAddr;
                            chunk = new ErofsDumpChunk
                            {
                                Nid = nid,
                                Index = (int)i,
                                LogicalOffset = logicalOffset,
                                LogicalLength = chunkLength,
                                DeviceId = deviceId,
                                StartBlock = startBlock,
                                PhysicalOffset = checked((long)startBlock * _blockSize),
                                IsHole = false,
                            };
                            break;
                        }
                    }
                }
            }

            if (chunk is not null && !isHole)
            {
                var capacity = ChunkDeviceCapacity(deviceId);
                var physicalOffset = checked((long)chunk.StartBlock * _blockSize);
                var boundsValid = capacity >= 0 && physicalOffset <= capacity && chunkLength <= capacity - physicalOffset;
                if (boundsValid && deviceId == 0 && _primaryBlocks > 0)
                {
                    boundsValid = physicalOffset <= _primaryLength && chunkLength <= _primaryLength - physicalOffset;
                }
                else if (boundsValid)
                {
                    var actual = _source.GetLength(deviceId);
                    if (actual is { } actualLength)
                    {
                        boundsValid = physicalOffset <= actualLength && chunkLength <= actualLength - physicalOffset;
                    }
                }

                if (!boundsValid)
                {
                    _issues.Add(ErofsIssueCode.ChunkData, ErofsCheckSeverity.Error, ErofsCheckCategory.Chunk,
                        $"Chunk entry {i} of inode {nid} data at device {deviceId} offset {physicalOffset} with length {chunkLength} lies outside its device.",
                        path, nid);
                }
                else
                {
                    summary.StoredBytes = checked(summary.StoredBytes + chunkLength);
                    if (deviceId == 0 && _collectDump)
                    {
                        AddPrimaryRange(physicalOffset, chunkLength);
                    }
                }

                if (deviceId > 0 && _source.GetLength(deviceId) is null)
                {
                    summary.RequiresExtraDevice = true;
                }
            }

            if (chunk is not null)
            {
                summary.Chunks.Add(chunk);
            }

            logicalOffset += chunkLength;
            remaining -= (ulong)chunkLength;
        }
    }

    private long ChunkDeviceCapacity(int deviceId)
    {
        if (deviceId == 0)
        {
            return _declaredBytes;
        }

        if (deviceId < 1 || deviceId >= _deviceSlots.Length || _deviceSlots[deviceId] is not { } slot)
        {
            return -1;
        }

        return slot.Blocks > (ulong)(long.MaxValue / _blockSize) ? long.MaxValue : (long)slot.Blocks * _blockSize;
    }

    private void AccumulateTreeStatistics(ErofsAnalyzedInode info)
    {
        _statInodeCount++;
        switch (info.Kind)
        {
            case ErofsEntryKind.Directory:
                _statDirectoryCount++;
                break;
            case ErofsEntryKind.RegularFile:
                _statFileCount++;
                break;
            case ErofsEntryKind.Symlink:
                _statSymlinkCount++;
                break;
            case ErofsEntryKind.CharacterDevice:
            case ErofsEntryKind.BlockDevice:
            case ErofsEntryKind.Fifo:
            case ErofsEntryKind.Socket:
                _statSpecialFileCount++;
                break;
        }

        switch (info.Inode.DataLayout)
        {
            case ErofsDataLayout.Flat:
                _statFlatInodeCount++;
                break;
            case ErofsDataLayout.Inline:
                _statInlineInodeCount++;
                break;
            case ErofsDataLayout.Compressed:
                _statCompressedInodeCount++;
                break;
            case ErofsDataLayout.CompactIndexes:
                _statCompactIndexInodeCount++;
                break;
            case ErofsDataLayout.ChunkBased:
                _statChunkInodeCount++;
                break;
        }

        if (info.Kind is not (ErofsEntryKind.Unknown or ErofsEntryKind.CharacterDevice or
            ErofsEntryKind.BlockDevice or ErofsEntryKind.Fifo or ErofsEntryKind.Socket))
        {
            _statLogicalDataBytes = SaturatingAdd(_statLogicalDataBytes, info.Inode.Size);
            _statStoredDataBytes = SaturatingAdd(_statStoredDataBytes, info.Dump.StoredBytes);
        }

        var algorithms = new HashSet<ErofsCompressionAlgorithm>();
        foreach (var extent in info.Extents)
        {
            switch (extent.Kind)
            {
                case ErofsDumpExtentKind.Plain:
                    _statPlainPclusterCount++;
                    _statPclusterCount++;
                    break;
                case ErofsDumpExtentKind.Compressed:
                    _statCompressedPclusterCount++;
                    _statPclusterCount++;
                    break;
                case ErofsDumpExtentKind.Fragment:
                    _statFragmentExtentCount++;
                    _statPclusterCount++;
                    break;
                case ErofsDumpExtentKind.Zero:
                    _statZeroExtentCount++;
                    break;
            }

            if (extent.TailPacked)
            {
                _statTailPackedPclusterCount++;
            }

            if (extent.PartialReference)
            {
                _statPartialReferenceCount++;
            }

            if (extent is { Kind: ErofsDumpExtentKind.Compressed, Algorithm: { } algorithm })
            {
                algorithms.Add(algorithm);
                if (!_algorithmStats.TryGetValue(algorithm, out var accumulator))
                {
                    _algorithmStats[algorithm] = accumulator = new ErofsAlgorithmAccumulator();
                }

                accumulator.PclusterCount++;
                accumulator.LogicalBytes += extent.LogicalLength;
                accumulator.StoredBytes += extent.PhysicalLength;
            }
        }

        foreach (var algorithm in algorithms)
        {
            _algorithmStats[algorithm].Inodes.Add(info.Inode.Nid);
        }

        _statChunkCount += info.Chunks.Count;
        foreach (var chunk in info.Chunks)
        {
            if (chunk.IsHole)
            {
                _statChunkHoleCount++;
            }
        }

        _statXattrEntryCount += info.Xattrs.Count;
        _statSharedXattrEntryCount += info.SharedXattrCount;
    }

    private static long SaturatingAdd(long left, ulong right)
        => right > (ulong)Math.Max(0, long.MaxValue - left) ? long.MaxValue : left + (long)right;

    private static long SaturatingAdd(long left, long right)
        => left > long.MaxValue - right ? long.MaxValue : left + right;

    internal static ErofsDumpInode CloneDumpInode(ErofsDumpInode source, string path)
        => new()
        {
            Path = path,
            Nid = source.Nid,
            Kind = source.Kind,
            Mode = source.Mode,
            Size = source.Size,
            Uid = source.Uid,
            Gid = source.Gid,
            LinkCount = source.LinkCount,
            ModificationTimeSeconds = source.ModificationTimeSeconds,
            ModificationTimeNanoseconds = source.ModificationTimeNanoseconds,
            HasModificationTime = source.HasModificationTime,
            IsExtended = source.IsExtended,
            IsMetaboxResident = source.IsMetaboxResident,
            DataLayout = source.DataLayout,
            IsCompressed = source.IsCompressed,
            CompressionAlgorithm = source.CompressionAlgorithm,
            LogicalClusterSize = source.LogicalClusterSize,
            PclusterCount = source.PclusterCount,
            ExtentCount = source.ExtentCount,
            ChunkCount = source.ChunkCount,
            StoredBytes = source.StoredBytes,
            XattrCount = source.XattrCount,
            IsTailPacked = source.IsTailPacked,
            IsFragment = source.IsFragment,
        };
}

internal sealed class ErofsAnalyzedInode
{
    internal required ErofsInode Inode { get; init; }
    internal required ErofsInodeLocation Location { get; init; }
    internal required ErofsEntryKind Kind { get; init; }
    internal required ErofsDumpInode Dump { get; init; }
    internal required List<ErofsDumpExtent> Extents { get; init; }
    internal required List<ErofsDumpChunk> Chunks { get; init; }
    internal required List<ErofsXattrEntry> Xattrs { get; set; }
    internal required int InlineXattrCount { get; set; }
    internal required int SharedXattrCount { get; set; }
    internal required bool RequiresExtraDevice { get; init; }
    internal required bool IsLayoutValid { get; init; }
}

internal sealed class ErofsInodeDataSummary
{
    internal List<ErofsDumpExtent> Extents { get; } = [];
    internal List<ErofsDumpChunk> Chunks { get; } = [];
    internal long StoredBytes { get; set; }
    internal int ExtentCount { get; set; }
    internal int? LogicalClusterSize { get; set; }
    internal ErofsCompressionAlgorithm? PrimaryAlgorithm { get; set; }
    internal bool IsTailPacked { get; set; }
    internal bool IsFragment { get; set; }
    internal bool RequiresExtraDevice { get; set; }
    internal int PclusterCount => Extents.Count(extent => extent.Kind != ErofsDumpExtentKind.Zero);
}