using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed partial class ErofsMaintenanceInspector
{
    private XattrValidationResult ValidateInodeXattrs(ErofsInode inode, ErofsInodeLocation location, string? path, ulong nid)
    {
        var result = new XattrValidationResult
        {
            Entries = [],
            Valid = true,
        };
        if (inode.XattrICount == 0)
        {
            return result;
        }

        if (_sb is not { } sb)
        {
            result.Valid = false;
            return result;
        }

        var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
        var ibodyOffset = location.Offset + inode.OnDiskSize;
        var ibodySize = inode.XattrISize;
        if (ibodySize < ErofsXattr.HeaderSize || ibodyOffset < location.Offset || ibodyOffset > metadataLength ||
            ibodySize > metadataLength - ibodyOffset)
        {
            _issues.Add(ErofsIssueCode.InodeBounds, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} xattr body [{ibodyOffset}, +{ibodySize}) lies outside the metadata source.", path, nid,
                location.InMetabox ? null : ibodyOffset);
            result.Valid = false;
            return result;
        }

        var ibody = new byte[ibodySize];
        if (!TryReadMetadata(location.InMetabox, ibodyOffset, ibodySize, ibody, out var failure))
        {
            _issues.Add(ErofsIssueCode.InodeBounds, ErofsCheckSeverity.Error, ErofsCheckCategory.Inode,
                $"Inode {nid} xattr body cannot be read: {failure}", path, nid,
                location.InMetabox ? null : ibodyOffset);
            result.Valid = false;
            return result;
        }

        var sharedCount = ibody[4];
        if (ErofsXattr.HeaderSize + sharedCount * ErofsXattr.SharedIdUnitSize > ibodySize)
        {
            _issues.Add(ErofsIssueCode.XattrMalformed, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Inode {nid} xattr body declares {sharedCount} shared reference(s), exceeding its {ibodySize}-byte size.",
                path, nid, location.InMetabox ? null : ibodyOffset);
            result.Valid = false;
            return result;
        }

        try
        {
            var inline = ErofsXattr.ParseInline(ibody, inode.XattrICount, _prefixTable);
            result.Entries.AddRange(inline);
            result.InlineCount = inline.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _issues.Add(ErofsIssueCode.XattrMalformed, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Inode {nid} inline extended attributes are invalid: {ex.Message}", path, nid,
                location.InMetabox ? null : ibodyOffset);
            result.Valid = false;
        }

        uint[] sharedIds;
        try
        {
            sharedIds = ErofsXattr.ParseSharedXattrIds(ibody, inode.XattrICount);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _issues.Add(ErofsIssueCode.XattrMalformed, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Inode {nid} shared xattr references are invalid: {ex.Message}", path, nid,
                location.InMetabox ? null : ibodyOffset);
            result.Valid = false;
            sharedIds = [];
        }

        if (sharedIds.Length > 0)
        {
            ReadSharedXattrs(sb, sharedIds, path, nid, result);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in result.Entries)
        {
            if (!names.Add(entry.Name))
            {
                _issues.Add(ErofsIssueCode.XattrDuplicateName, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} carries duplicate extended attribute name '{entry.Name}'.", path, nid,
                    location.InMetabox ? null : ibodyOffset);
                result.Valid = false;
            }
        }

        if (sb.HasCompatXattrFilter && result.Entries.Count > 0)
        {
            ValidateNameFilter(ibody, ibodyOffset, location, path, nid, result);
        }

        return result;
    }

    private void ReadSharedXattrs(ErofsSuperblock sb, uint[] sharedIds, string? path, ulong nid, XattrValidationResult result)
    {
        var sharedInMetabox = (sb.FeatureCompat & ErofsSuperblock.CompatSharedEaInMetabox) != 0;
        var sharedStart = (long)sb.XattrBlkAddr * _blockSize;
        var sourceLength = sharedInMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
        if (sharedInMetabox && _metaboxData is null)
        {
            _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Xattr,
                $"Shared extended attributes for inode {nid} live in METABOX data, which is unavailable.", path, nid);
            return;
        }

        if (sharedStart < 0 || sharedStart >= sourceLength ||
            (!sharedInMetabox && _primaryBlocks > 0 && sharedStart >= _declaredBytes) ||
            (sharedInMetabox && sharedStart >= _primaryLength))
        {
            _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                $"Inode {nid} references shared xattrs at offset {sharedStart}, outside the {sourceLength}-byte shared area source.",
                path, nid, sharedInMetabox ? null : sharedStart);
            result.Valid = false;
            return;
        }

        var areaLength = Math.Min(sourceLength - sharedStart, ErofsMaintenanceBinary.MaxMetadataComponentSize);
        Span<byte> header = stackalloc byte[ErofsXattr.EntryHeaderSize];
        foreach (var id in sharedIds)
        {
            _ct.ThrowIfCancellationRequested();
            var relative = (long)id * ErofsXattr.SharedIdUnitSize;
            if (relative < 0 || relative > areaLength - ErofsXattr.EntryHeaderSize)
            {
                _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} shared xattr id {id} points outside the shared area.", path, nid,
                    sharedInMetabox ? null : sharedStart + relative);
                result.Valid = false;
                continue;
            }

            if (!TryReadSharedAreaBytes(sharedInMetabox, sharedStart, relative, header))
            {
                _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} shared xattr header for id {id} cannot be read.", path, nid);
                result.Valid = false;
                continue;
            }

            var size = ErofsXattr.EntryHeaderSize + header[0] + BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
            if (size > areaLength - relative)
            {
                _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} shared xattr id {id} value extends past the shared area.", path, nid);
                result.Valid = false;
                continue;
            }

            var entryBytes = new byte[size];
            if (!TryReadSharedAreaBytes(sharedInMetabox, sharedStart, relative, entryBytes))
            {
                _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} shared xattr entry for id {id} cannot be read.", path, nid);
                result.Valid = false;
                continue;
            }

            try
            {
                if (!ErofsXattr.TryReadEntry(entryBytes, 0, _prefixTable, out var entry, out _))
                {
                    _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Inode {nid} shared xattr id {id} is malformed.", path, nid,
                        sharedInMetabox ? null : sharedStart + relative);
                    result.Valid = false;
                    continue;
                }

                result.Entries.Add(entry);
                result.SharedCount++;
                _sharedXattrReferenceCount++;
                _sharedXattrUsedBytes = Math.Max(_sharedXattrUsedBytes, relative + size);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _issues.Add(ErofsIssueCode.XattrMalformed, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                    $"Inode {nid} shared xattr id {id} is invalid: {ex.Message}", path, nid);
                result.Valid = false;
            }
        }
    }

    private bool TryReadSharedAreaBytes(bool sharedInMetabox, long sharedStart, long relative, Span<byte> destination)
    {
        if (sharedInMetabox)
        {
            var data = _metaboxData;
            if (data is null)
            {
                return false;
            }

            var start = sharedStart + relative;
            if (start < 0 || start > data.Length || destination.Length > data.Length - start)
            {
                return false;
            }

            data.AsSpan((int)start, destination.Length).CopyTo(destination);
            return true;
        }

        return _source.TryRead(0, sharedStart + relative, destination.Length, destination, out _);
    }

    private void ValidateNameFilter(byte[] ibody, long ibodyOffset, ErofsInodeLocation location, string? path, ulong nid,
        XattrValidationResult result)
    {
        var filterItems = new List<(string Name, byte BaseIndex)>(result.Entries.Count);
        foreach (var entry in result.Entries)
        {
            byte baseIndex;
            if ((entry.NameIndex & ErofsXattr.LongPrefixFlag) != 0)
            {
                var index = entry.NameIndex & ErofsXattr.LongPrefixMask;
                if (_prefixTable is null || index >= _prefixTable.Count)
                {
                    return;
                }

                baseIndex = _prefixTable[index].BaseIndex;
            }
            else
            {
                baseIndex = entry.NameIndex;
            }

            filterItems.Add((entry.Name, baseIndex));
        }

        var stored = BinaryPrimitives.ReadUInt32LittleEndian(ibody);
        var expected = ErofsXattr.ComputeNameFilter(filterItems);
        if (stored == expected)
        {
            return;
        }

        var canRepair = !location.InMetabox;
        _issues.Add(ErofsIssueCode.XattrNameFilter, ErofsCheckSeverity.Warning, ErofsCheckCategory.Xattr,
            $"Inode {nid} extended-attribute name filter 0x{stored:X8} differs from the computed filter 0x{expected:X8}.",
            path, nid, location.InMetabox ? null : ibodyOffset,
            canRepair ? ErofsRepairAction.XattrNameFilter : ErofsRepairAction.None);
        if (canRepair)
        {
            var value = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(value, expected);
            _edits.Add(new ErofsRepairEdit(ErofsRepairAction.XattrNameFilter, ibodyOffset, value, path, nid,
                $"Rewrote extended-attribute name filter to 0x{expected:X8}."));
        }
    }
}

internal sealed class XattrValidationResult
{
    internal required List<ErofsXattrEntry> Entries { get; init; }
    internal int InlineCount { get; set; }
    internal int SharedCount { get; set; }
    internal bool Valid { get; set; }
}