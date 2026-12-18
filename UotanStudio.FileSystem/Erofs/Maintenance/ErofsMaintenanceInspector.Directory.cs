using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed partial class ErofsMaintenanceInspector
{
    private readonly record struct ParsedDirent(ErofsDirectoryEntry Entry, string Name, byte[] NameBytes, int EntryIndex,
        long? FileTypeOffset, long? ReservedOffset);

    private void TraverseRoot()
    {
        if (_sb is not { } sb)
        {
            return;
        }

        var rootNid = sb.RootNid64;
        if ((rootNid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0 && _metaboxData is null)
        {
            _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                $"Root inode {rootNid} is resident in METABOX data, which is unavailable; the tree was not traversed.");
            return;
        }

        _visitedDirectories.Add(rootNid);
        var rootInfo = AnalyzeInodeCore(rootNid, ".", hidden: false, null, null, validateXattrs: true);
        if (rootInfo is null)
        {
            return;
        }

        if (rootInfo.Kind != ErofsEntryKind.Directory)
        {
            _issues.Add(ErofsIssueCode.DirectoryPayload, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                $"Root inode {rootNid} has kind {rootInfo.Kind}; a directory is required.", ".", rootNid);
            return;
        }

        VisitDirectory(rootNid, rootNid, ".", null, 0);
    }

    private void VisitDirectory(ulong nid, ulong expectedParentNid, string path, string? parentPath, int depth)
    {
        _ct.ThrowIfCancellationRequested();
        if (depth > _options.MaximumDepth)
        {
            _issues.Stop(ErofsIssueCode.BudgetDepth, ErofsCheckCategory.Budget,
                $"The directory depth budget of {_options.MaximumDepth} was exhausted at '{path}'.", path, nid);
        }

        var directory = AnalyzeInodeCore(nid, path, hidden: false, null, null, validateXattrs: true);
        if (directory is null)
        {
            return;
        }

        if (directory.Kind != ErofsEntryKind.Directory)
        {
            _issues.Add(ErofsIssueCode.DirectoryPayload, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                $"Inode {nid} is not a directory.", path, nid);
            return;
        }

        var entries = ParseDirectory(directory.Inode, directory.Location, path, nid);
        if (entries is null)
        {
            return;
        }

        var dumpEntries = new List<ErofsDumpDirectoryEntry>(entries.Count);
        var childDirectories = new List<(ulong Nid, string Path, int Depth)>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var dotSeen = false;
        var dotDotSeen = false;
        var orderReported = false;
        byte[]? previousName = null;
        long subdirectoryCount = 0;
        foreach (var item in entries)
        {
            var entry = item.Entry;
            if (previousName is not null && CompareBytes(previousName, item.NameBytes) > 0 && !orderReported)
            {
                orderReported = true;
                _issues.Add(ErofsIssueCode.DirectoryOrder, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                    $"Directory '{path}' entries are not in ascending byte order at '{item.Name}'.", path, nid,
                    item.FileTypeOffset is { } orderOffset ? orderOffset - 10 : null);
            }

            previousName = item.NameBytes;
            if (!names.Add(item.Name))
            {
                _issues.Add(ErofsIssueCode.DirectoryDuplicateName, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                    $"Directory '{path}' contains duplicate entry name '{item.Name}'.", path, nid,
                    item.FileTypeOffset is { } duplicateOffset ? duplicateOffset - 10 : null);
                continue;
            }

            if (item.Name.Length == 0 || item.Name.Contains('/') || item.Name.Contains('\0'))
            {
                _issues.Add(ErofsIssueCode.DirectoryName, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                    $"Directory '{path}' contains invalid entry name bytes.", path, nid,
                    item.FileTypeOffset is { } nameOffset ? nameOffset - 10 : null);
                continue;
            }

            if (item.Name is "." or "..")
            {
                var expectedNid = item.Name == "." ? nid : expectedParentNid;
                if (entry.Nid != expectedNid)
                {
                    _issues.Add(ErofsIssueCode.DirectoryDotEntry, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                        $"Directory '{path}' entry '{item.Name}' points at inode {entry.Nid}; expected {expectedNid}.",
                        path, nid, item.FileTypeOffset is { } dotOffset ? dotOffset - 10 : null);
                }

                if (item.Name == ".")
                {
                    dotSeen = true;
                }
                else
                {
                    dotDotSeen = true;
                }

                CheckDirectoryEntryMetadata(item, expectedNid, ErofsInode.FileTypeDirectory, path,
                    item.Name == "." ? path : parentPath ?? ".", ErofsEntryKind.Directory);
                if (_collectDump)
                {
                    dumpEntries.Add(new ErofsDumpDirectoryEntry
                    {
                        Name = item.Name,
                        Path = item.Name == "." ? path : parentPath ?? ".",
                        Nid = entry.Nid,
                        Kind = ErofsEntryKind.Directory,
                        RawFileType = entry.FileType,
                    });
                }

                continue;
            }

            var candidatePath = path == "." ? item.Name : path + "/" + item.Name;
            if (_entriesVisited >= _options.MaximumEntries ||
                candidatePath.Length > _options.MaximumPathCharacters - _pathChars)
            {
                _issues.Stop(ErofsIssueCode.BudgetEntries, ErofsCheckCategory.Budget,
                    $"The entry or path-character budget was exhausted at '{candidatePath}'.", candidatePath, entry.Nid);
            }

            _entriesVisited++;
            _pathChars += candidatePath.Length;
            var alreadyAnalyzed = _analyzed.ContainsKey(entry.Nid);
            var target = AnalyzeInodeCore(entry.Nid, candidatePath, hidden: false, null, null, validateXattrs: true);
            if (target is null)
            {
                continue;
            }

            CheckDirectoryEntryMetadata(item, entry.Nid, target.Inode.FileType, candidatePath, candidatePath, target.Kind);
            if (alreadyAnalyzed && target.Kind != ErofsEntryKind.Directory)
            {
                if (_collectDump)
                {
                    _dumpInodes.Add(CloneDumpInode(target.Dump, candidatePath));
                }

                _treeEntries.Add(new ErofsTreeEntry
                {
                    Path = candidatePath,
                    Nid = entry.Nid,
                    Kind = target.Kind,
                    Size = target.Inode.Size,
                });
                if (target.Kind is ErofsEntryKind.RegularFile or ErofsEntryKind.Symlink)
                {
                    _payloadCandidates.Add(new ErofsPayloadCandidate
                    {
                        Path = candidatePath,
                        Nid = entry.Nid,
                        Size = target.Inode.Size,
                        RequiresExtraDevice = target.RequiresExtraDevice,
                    });
                }
            }

            if (_collectDump)
            {
                dumpEntries.Add(new ErofsDumpDirectoryEntry
                {
                    Name = item.Name,
                    Path = candidatePath,
                    Nid = entry.Nid,
                    Kind = target.Kind,
                    RawFileType = entry.FileType,
                });
            }

            if (target.Kind == ErofsEntryKind.Directory)
            {
                subdirectoryCount++;
                if (!_visitedDirectories.Add(entry.Nid))
                {
                    _issues.Add(ErofsIssueCode.DirectoryLoop, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                        $"Directory inode {entry.Nid} is referenced by '{candidatePath}' more than once or forms a cycle.",
                        candidatePath, entry.Nid, item.FileTypeOffset is { } loopOffset ? loopOffset - 10 : null);
                    continue;
                }

                childDirectories.Add((entry.Nid, candidatePath, depth + 1));
            }
            else if (target.Kind != ErofsEntryKind.Unknown)
            {
                _linkCounts[entry.Nid] = _linkCounts.GetValueOrDefault(entry.Nid) + 1;
            }
        }

        if (!dotSeen && !directory.Inode.DotOmitted)
        {
            _issues.Add(ErofsIssueCode.DirectoryDotEntry, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                $"Directory '{path}' has no '.' entry while the dot-omitted bit is clear.", path, nid);
        }

        if (!dotDotSeen)
        {
            _issues.Add(ErofsIssueCode.DirectoryDotEntry, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                $"Directory '{path}' has no '..' entry.", path, nid);
        }

        var expectedLinks = 2UL + (ulong)subdirectoryCount;
        if (directory.Inode.Nlink != expectedLinks &&
            !(expectedLinks > ushort.MaxValue && directory.Inode.Nlink == 1))
        {
            _issues.Add(ErofsIssueCode.InodeLinkCount, ErofsCheckSeverity.Warning, ErofsCheckCategory.Inode,
                $"Directory '{path}' link count {directory.Inode.Nlink} differs from the expected {expectedLinks}.",
                path, nid);
        }

        if (_collectDump)
        {
            _dumpDirectories.Add(new ErofsDumpDirectory
            {
                Path = path,
                Nid = nid,
                ParentPath = parentPath,
                Size = directory.Inode.Size,
                Entries = dumpEntries,
            });
        }

        foreach (var child in childDirectories)
        {
            VisitDirectory(child.Nid, nid, child.Path, path, child.Depth);
        }
    }

    private void CheckDirectoryEntryMetadata(ParsedDirent item, ulong nid, byte expectedFileType, string path,
        string entryPath, ErofsEntryKind kind)
    {
        if (item.Entry.FileType != 0 && item.Entry.FileType != expectedFileType)
        {
            var canRepair = item.FileTypeOffset is not null && expectedFileType != 0;
            _issues.Add(ErofsIssueCode.DirectoryFileType, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                $"Directory entry '{entryPath}' records file type {item.Entry.FileType}; inode {nid} is kind {kind} (type {expectedFileType}).",
                entryPath, nid, item.FileTypeOffset, canRepair ? ErofsRepairAction.DirectoryFileType : ErofsRepairAction.None);
            if (canRepair)
            {
                _edits.Add(new ErofsRepairEdit(ErofsRepairAction.DirectoryFileType, item.FileTypeOffset!.Value,
                    [expectedFileType], entryPath, nid,
                    $"Rewrote directory entry file type to {expectedFileType}."));
            }
        }

        if (item.Entry.Reserved != 0)
        {
            _issues.Add(ErofsIssueCode.DirectoryReservedByte, ErofsCheckSeverity.Warning, ErofsCheckCategory.Directory,
                $"Directory entry '{entryPath}' has nonzero reserved byte 0x{item.Entry.Reserved:X2}.",
                entryPath, nid, item.ReservedOffset);
        }
    }

    private List<ParsedDirent>? ParseDirectory(ErofsInode inode, ErofsInodeLocation location, string path, ulong nid)
    {
        if (inode.Size > (ulong)ErofsMaintenanceBinary.MaxMetadataComponentSize)
        {
            _issues.Add(ErofsIssueCode.DirectoryPayload, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                $"Directory '{path}' size {inode.Size} exceeds the metadata component limit.", path, nid);
            return null;
        }

        var size = (long)inode.Size;
        var result = new List<ParsedDirent>();
        if (size == 0)
        {
            return result;
        }

        var buffer = new byte[_blockSize];
        for (var done = 0L; done < size; done += _blockSize)
        {
            _ct.ThrowIfCancellationRequested();
            var blockLength = (int)Math.Min(_blockSize, size - done);
            if (!TryReadDirectoryBlock(inode, location, size, done, blockLength, buffer, out var primaryBlockStart,
                out var error))
            {
                _issues.Add(ErofsIssueCode.DirectoryPayload, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                    $"Directory '{path}' block at offset {done} cannot be read: {error}", path, nid,
                    primaryBlockStart);
                return null;
            }

            List<ErofsDirectoryEntry> blockEntries;
            try
            {
                blockEntries = ErofsDirectoryEntry.ParseBlock(buffer.AsSpan(0, blockLength), _blockSize);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ErofsAnalysisStoppedException)
            {
                _issues.Add(ErofsIssueCode.DirectoryMalformed, ErofsCheckSeverity.Error, ErofsCheckCategory.Directory,
                    $"Directory '{path}' block at offset {done} is malformed: {ex.Message}", path, nid,
                    primaryBlockStart);
                return null;
            }

            for (var i = 0; i < blockEntries.Count; i++)
            {
                var entry = blockEntries[i];
                var nameBytes = Encoding.UTF8.GetBytes(entry.Name);
                long? fileTypeOffset = primaryBlockStart is { } blockStart
                    ? blockStart + (long)i * ErofsDirectoryEntry.DirentSize + 10
                    : null;
                long? reservedOffset = primaryBlockStart is { } reservedBlockStart
                    ? reservedBlockStart + (long)i * ErofsDirectoryEntry.DirentSize + 11
                    : null;
                result.Add(new ParsedDirent(entry, entry.Name, nameBytes, i, fileTypeOffset, reservedOffset));
            }
        }

        return result;
    }

    private bool TryReadDirectoryBlock(ErofsInode inode, ErofsInodeLocation location, long size, long done,
        int blockLength, byte[] buffer, out long? primaryBlockStart, out string? error)
    {
        primaryBlockStart = null;
        switch (inode.DataLayout)
        {
            case ErofsDataLayout.Flat:
                {
                    var start = (long)inode.AddressField() * _blockSize + done;
                    if (start < 0)
                    {
                        error = "directory block offset is negative.";
                        return false;
                    }

                    if (!TryReadMetadata(false, start, blockLength, buffer.AsSpan(0, blockLength), out error))
                    {
                        return false;
                    }

                    primaryBlockStart = start;
                    return true;
                }
            case ErofsDataLayout.Inline:
                {
                    var flatLength = size / _blockSize * _blockSize;
                    var flatStart = (long)inode.AddressField() * _blockSize;
                    if (done < flatLength)
                    {
                        var start = flatStart + done;
                        if (start < 0)
                        {
                            error = "directory block offset is negative.";
                            return false;
                        }

                        if (!TryReadMetadata(false, start, blockLength, buffer.AsSpan(0, blockLength), out error))
                        {
                            return false;
                        }

                        primaryBlockStart = start;
                        return true;
                    }

                    var tailStart = location.Offset + inode.InlineDataOffset + (done - flatLength);
                    if (!TryReadMetadata(location.InMetabox, tailStart, blockLength, buffer.AsSpan(0, blockLength),
                        out error))
                    {
                        return false;
                    }

                    primaryBlockStart = location.InMetabox ? null : tailStart;
                    return true;
                }
            case ErofsDataLayout.Compressed:
            case ErofsDataLayout.CompactIndexes:
                {
                    var metadataLength = location.InMetabox ? _metaboxData?.Length ?? 0 : _primaryLength;
                    var headerOffset = ErofsMaintenanceBinary.AlignUp(location.Offset + inode.OnDiskSize + inode.XattrISize, 8);
                    Span<byte> headerBytes = stackalloc byte[ZErofsMapHeader.Size];
                    string? failure = null;
                    if (headerOffset < location.Offset || headerOffset > metadataLength ||
                        metadataLength - headerOffset < ZErofsMapHeader.Size ||
                        !TryReadMetadata(location.InMetabox, headerOffset, ZErofsMapHeader.Size, headerBytes, out failure))
                    {
                        error = $"map header cannot be read ({failure ?? "out of bounds"})";
                        return false;
                    }

                    var header = ZErofsMapHeader.FromBytes(headerBytes);
                    if (!header.IsFragmentInode)
                    {
                        error = "compressed directory data is not a whole-file fragment and cannot be expanded.";
                        return false;
                    }

                    var fragmentOffset = BinaryPrimitives.ReadUInt64LittleEndian(headerBytes) & ~(1UL << 63);
                    if (fragmentOffset > long.MaxValue || (ulong)done > long.MaxValue - fragmentOffset)
                    {
                        error = "compressed directory fragment offset overflows.";
                        return false;
                    }

                    if (!TryReadPackedRange((long)fragmentOffset + done, blockLength, buffer.AsSpan(0, blockLength)))
                    {
                        error = "compressed directory fragment bytes cannot be read from the packed inode.";
                        return false;
                    }

                    error = null;
                    return true;
                }
            default:
                error = $"directory data layout {inode.DataLayout} cannot be expanded.";
                return false;
        }
    }

    private void ValidateInodeCount()
    {
        if (_sb is not { } sb)
        {
            return;
        }

        var discovered = (ulong)_allInodeNids.Count;
        if (sb.Inos < discovered)
        {
            _issues.Add(ErofsIssueCode.SuperblockInodeCount, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"The superblock reports {sb.Inos} inode(s), fewer than the {discovered} reachable inode(s).",
                offset: ErofsSuperblock.SuperblockOffset + 16);
        }
        else if (sb.Inos > discovered)
        {
            _issues.Add(ErofsIssueCode.SuperblockInodeCount, ErofsCheckSeverity.Warning, ErofsCheckCategory.Superblock,
                $"The superblock reports {sb.Inos} inode(s), more than the {discovered} reachable inode(s).",
                offset: ErofsSuperblock.SuperblockOffset + 16);
        }
    }

    private void FinishLinkCounts()
    {
        foreach (var pair in _analyzed)
        {
            var info = pair.Value;
            if (!_treeNids.Contains(pair.Key) || info.Kind is ErofsEntryKind.Directory or ErofsEntryKind.Unknown)
            {
                continue;
            }

            var expected = (ulong)_linkCounts.GetValueOrDefault(pair.Key);
            if (info.Inode.Nlink != expected)
            {
                _issues.Add(ErofsIssueCode.InodeLinkCount, ErofsCheckSeverity.Warning, ErofsCheckCategory.Inode,
                    $"Inode {pair.Key} link count {info.Inode.Nlink} differs from the {expected} directory reference(s).",
                    info.Dump.Path, pair.Key);
            }
        }
    }

    private void VerifyPayloads()
    {
        if (_sb is not { } sb)
        {
            return;
        }

        var parser = GetParser();
        if (parser is null)
        {
            _issues.Add(ErofsIssueCode.VerificationIncomplete, ErofsCheckSeverity.Warning, ErofsCheckCategory.Data,
                $"Payload verification is unavailable: {_parserFailure ?? "the image parser could not be created"}.");
            return;
        }

        var verified = new HashSet<ulong>();
        foreach (var candidate in _payloadCandidates)
        {
            _ct.ThrowIfCancellationRequested();
            if (!verified.Add(candidate.Nid))
            {
                continue;
            }

            if (candidate.Size > (ulong)long.MaxValue)
            {
                _issues.Add(ErofsIssueCode.DataVerifyFailed, ErofsCheckSeverity.Error, ErofsCheckCategory.Data,
                    $"Inode {candidate.Nid} declared size {candidate.Size} exceeds the addressable byte range.",
                    candidate.Path, candidate.Nid);
                continue;
            }

            var expected = (long)candidate.Size;
            if (_verifiedPayloadBytes > _options.MaximumVerifiedBytes - expected)
            {
                _issues.Stop(ErofsIssueCode.BudgetPayloadBytes, ErofsCheckCategory.Budget,
                    $"The verified payload budget of {_options.MaximumVerifiedBytes} bytes was exhausted at '{candidate.Path}'.",
                    candidate.Path, candidate.Nid);
            }

            var sink = new ErofsPayloadSink(expected, _ct);
            try
            {
                ErofsParserMaintenanceAccess.ReadInodeData(parser, candidate.Nid, sink);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FileSystemUnsupportedFeatureException ex) when (sb.ExtraDevices > 0 &&
                _source.StreamCount < sb.ExtraDevices + 1)
            {
                _issues.Add(ErofsIssueCode.DataDeviceUnavailable, ErofsCheckSeverity.Warning, ErofsCheckCategory.Data,
                    $"Payload verification for '{candidate.Path}' needs the declared external device streams: {ex.Message}",
                    candidate.Path, candidate.Nid);
                continue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ErofsAnalysisStoppedException)
            {
                _issues.Add(ErofsIssueCode.DataVerifyFailed, ErofsCheckSeverity.Error, ErofsCheckCategory.Data,
                    $"Payload of '{candidate.Path}' failed to decode: {Truncate(ex.Message, 400)}",
                    candidate.Path, candidate.Nid);
                continue;
            }

            if (sink.Written != expected)
            {
                _issues.Add(ErofsIssueCode.DataSizeMismatch, ErofsCheckSeverity.Error, ErofsCheckCategory.Data,
                    $"Payload of '{candidate.Path}' produced {sink.Written} byte(s); inode size is {expected}.",
                    candidate.Path, candidate.Nid);
                continue;
            }

            _verifiedPayloadCount++;
            _verifiedPayloadBytes += expected;
        }
    }

    private static string Truncate(string text, int maximum)
        => text.Length <= maximum ? text : text[..maximum] + "...";

    private static int CompareBytes(byte[] left, byte[] right)
    {
        var length = Math.Min(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            if (left[i] != right[i])
            {
                return left[i] < right[i] ? -1 : 1;
            }
        }

        return left.Length.CompareTo(right.Length);
    }
}

internal sealed class ErofsPayloadSink : Stream
{
    private readonly long _maximum;
    private readonly CancellationToken _cancellationToken;

    internal ErofsPayloadSink(long maximum, CancellationToken cancellationToken)
    {
        _maximum = maximum;
        _cancellationToken = cancellationToken;
    }

    internal long Written { get; private set; }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => Written;
    public override long Position
    {
        get => Written;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
        => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Length == 0)
        {
            return;
        }

        if (Written > _maximum - buffer.Length)
        {
            throw new FileSystemCorruptedException(
                $"Decoded payload exceeds its declared size of {_maximum} bytes.");
        }

        Written += buffer.Length;
    }

    public override void WriteByte(byte value)
    {
        Span<byte> single = stackalloc byte[1];
        single[0] = value;
        Write(single);
    }
}