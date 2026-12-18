using UotanStudio.FileSystem.Metadata;
using UotanStudio.Hash.F2fsDentryHash;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Runtime metadata of one tree-loading input entry resolved from the manifest, carrying the inode and parent numbers assigned while building.
/// <para>从清单解析出的一个目录树装载输入条目的运行时元数据，携带构建时分配的 inode 与父目录号。</para>
/// </summary>
internal sealed class F2fsSloadBuildEntry
{
    public required F2fsSloadEntry Source { get; init; }

    public required byte[] NameBytes { get; init; }

    public required F2fsSloadEntryKind Kind { get; init; }

    public required byte FileType { get; init; }

    public required ushort Mode { get; init; }

    public required uint Uid { get; init; }

    public required uint Gid { get; init; }

    public required long Mtime { get; init; }

    public required uint MtimeNanoseconds { get; init; }

    public required long Atime { get; init; }

    public required uint AtimeNanoseconds { get; init; }

    public required long Ctime { get; init; }

    public required uint CtimeNanoseconds { get; init; }

    public required long BirthTime { get; init; }

    public required uint BirthTimeNanoseconds { get; init; }

    public required long Size { get; init; }

    public required string FilterPath { get; init; }

    public required string RelativePath { get; init; }

    public byte[] SymlinkTarget { get; init; } = [];

    public ulong Capabilities { get; init; }

    public byte[]? SelinuxLabel { get; init; }

    public IReadOnlyDictionary<string, byte[]>? Xattrs { get; init; }

    public bool Casefold { get; init; }

    public uint Ino { get; set; }

    public uint Pino { get; init; }
}

/// <summary>
/// Tree loading of the tree-loading stage: inode creation, directory link insertion, file data writes and inode initialization.
/// <para>目录树装载阶段的树加载：inode 创建、目录链接写入、文件数据写入与 inode 初始化。</para>
/// </summary>
internal sealed partial class F2fsSloadState
{
    private const uint InodeFlagCasefold = 0x4000_0000;

    private const int DentryBitmapResultSlots = F2fsPlannerConstants.DentrySlotsPerBlock;

    private const int MaxDirHashDepth = 63;

    private const byte FileTypeSymlink = 7;

    private const byte FileTypeUnknown = 0;

    private const int DefMaxInlineData = 4 * (F2fsPlannerConstants.DefAddrsPerInode - 50 - 36 - 1);

    private readonly Dictionary<string, F2fsSloadHardlinkInfo> _hardlinks = new(StringComparer.Ordinal);

    private F2fsSloadManifest? _manifest;

    private F2fsSloadCompressionOptions _compression = new();

    private bool _compressionEnabled;

    private F2fsSloadClusterCompressor? _compressor;

    private CancellationToken _cancellationToken;

    private IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? _fsConfig;

    private SelinuxFileContexts? _fileContexts;

    private byte[]? _rootSelinuxLabel;

    private IReadOnlyDictionary<string, byte[]>? _rootXattrs;

    private string _mountPoint = "/";

    private bool _withAndroid;

    private string? _kernelVersion;

    private long? _quotaRebuildTime;

    private uint _quotaRebuildUid;

    private uint _quotaRebuildGid;

    private sealed class F2fsSloadHardlinkInfo
    {
        public uint ToIno;

        public int Nbuild;
    }

    internal void BuildTree(F2fsSloadManifest manifest, F2fsSloadCompressionOptions compression, F2fsSloadOptions options)
    {
        _manifest = manifest;
        _compression = compression;
        _compressionEnabled = compression.Enabled;
        _cancellationToken = options.CancellationToken;
        _mountPoint = NormalizeMountPoint(options.MountPoint);
        _withAndroid = options.WithAndroid;
        _kernelVersion = options.KernelVersion;
        _quotaRebuildTime = options.QuotaRebuildTime;
        _quotaRebuildUid = options.QuotaRebuildUid;
        _quotaRebuildGid = options.QuotaRebuildGid;
        _fsConfig = NormalizeFsConfig(options.FsConfig ?? manifest.FsConfig);
        _fileContexts = options.FileContexts;
        _rootSelinuxLabel = options.RootSelinuxLabel;
        _rootXattrs = options.RootXattrs;
        if (_compressionEnabled && (FeatureWord & (uint)F2fsPlannerFeature.Compression) == 0)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS compression requires the compression feature in the superblock.");
        }

        _compressor = _compressionEnabled ? new F2fsSloadClusterCompressor(compression) : null;
        _hardlinks.Clear();
        BuildDirectory(manifest.RootChildren, RootIno, string.Empty, casefold: false);
    }

    private void BuildDirectory(IReadOnlyList<F2fsSloadEntry> children, uint directoryIno, string relativePrefix, bool casefold)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var sorted = F2fsSloadManifest.SortChildren(children);
        if (casefold)
        {
            ValidateCasefoldNames(sorted);
        }

        var entries = new List<F2fsSloadBuildEntry>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            entries.Add(CreateBuildEntry(sorted[i], directoryIno, relativePrefix));
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Kind is F2fsSloadEntryKind.Directory or F2fsSloadEntryKind.RegularFile or F2fsSloadEntryKind.SymbolicLink)
            {
                CreateEntry(entry);
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[i];
            if (entry.Kind == F2fsSloadEntryKind.RegularFile)
            {
                BuildFile(entry);
            }
            else if (entry.Kind == F2fsSloadEntryKind.Directory)
            {
                BuildDirectory(entry.Source.Children, entry.Ino, relativePrefix + entry.Source.Name + "/", entry.Casefold);
            }

            ApplyEntryXattrs(entry);
        }
    }

    private static void ValidateCasefoldNames(IReadOnlyList<F2fsSloadEntry> entries)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = F2fsCasefold.TryNormalize(entry.Name, out var normalized) ? normalized : entry.Name;
            if (!names.Add(key))
            {
                throw new InvalidOperationException(
                    $"F2FS casefold directory contains conflicting entry name '{entry.Name}'.");
            }
        }
    }

    private F2fsSloadBuildEntry CreateBuildEntry(F2fsSloadEntry source, uint parentIno, string relativePrefix)
    {
        var fileType = source.Kind switch
        {
            F2fsSloadEntryKind.RegularFile => F2fsPlannerConstants.FileTypeRegularFile,
            F2fsSloadEntryKind.Directory => F2fsPlannerConstants.FileTypeDirectory,
            F2fsSloadEntryKind.SymbolicLink => FileTypeSymlink,
            _ => FileTypeUnknown,
        };
        var relative = relativePrefix + source.Name;
        var mode = (ushort)(source.Mode & 0x0FFF);
        var uid = source.Uid;
        var gid = source.Gid;
        var capabilities = source.Capabilities;
        byte[]? label = source.SelinuxLabel;
        if (_fsConfig is not null)
        {
            if (!TryLookupFsConfig(relative, out var config))
            {
                throw new InvalidOperationException($"F2FS fs_config has no entry for '{relative}'.");
            }

            uid = config.Uid;
            gid = config.Gid;
            mode = (ushort)(config.Mode & 0xFFFF);
            capabilities = config.Capabilities;
        }
        else if (_withAndroid)
        {
            var resolved = F2fsSloadDefaultFsConfig.Resolve(CanonicalPath(relative), source.Kind == F2fsSloadEntryKind.Directory);
            uid = resolved.Uid;
            gid = resolved.Gid;
            mode = (ushort)(resolved.Mode & 0xFFFF);
            capabilities = resolved.Capabilities;
        }

        if (source.Casefold && source.Kind != F2fsSloadEntryKind.Directory)
        {
            throw new InvalidOperationException($"F2FS casefold flag belongs only on directories: '{relative}'.");
        }

        if (source.Casefold)
        {
            if ((FeatureWord & (uint)F2fsPlannerFeature.Casefold) == 0)
            {
                throw new FileSystemUnsupportedFeatureException(
                    $"F2FS casefold directory '{relative}' requires the casefold feature.");
            }

            if (Encoding != F2fsPlannerConstants.EncodingUtf8)
            {
                throw new FileSystemUnsupportedFeatureException(
                    $"F2FS casefold directory '{relative}' requires the UTF-8 filename encoding.");
            }
        }

        var fixedTime = _manifest!.FixedTime;
        var mtime = fixedTime ?? source.Mtime;
        var mtimeNanoseconds = fixedTime is null ? source.MtimeNanoseconds : 0u;
        var atime = fixedTime ?? source.AtimeSeconds ?? source.Mtime;
        var atimeNanoseconds = fixedTime is null
            ? (source.AtimeSeconds is not null ? source.AtimeNanoseconds : source.MtimeNanoseconds)
            : 0u;
        var ctime = fixedTime ?? source.CtimeSeconds ?? source.Mtime;
        var ctimeNanoseconds = fixedTime is null
            ? (source.CtimeSeconds is not null ? source.CtimeNanoseconds : source.MtimeNanoseconds)
            : 0u;
        var birthTime = fixedTime ?? source.BirthTimeSeconds ?? source.Mtime;
        var birthTimeNanoseconds = fixedTime is null
            ? (source.BirthTimeSeconds is not null ? source.BirthTimeNanoseconds : source.MtimeNanoseconds)
            : 0u;
        return new F2fsSloadBuildEntry
        {
            Source = source,
            NameBytes = System.Text.Encoding.UTF8.GetBytes(source.Name),
            Kind = source.Kind,
            FileType = fileType,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            Atime = atime,
            AtimeNanoseconds = atimeNanoseconds,
            Ctime = ctime,
            CtimeNanoseconds = ctimeNanoseconds,
            BirthTime = birthTime,
            BirthTimeNanoseconds = birthTimeNanoseconds,
            Size = source.ResolveSize(),
            FilterPath = source.SourcePath ?? "/" + relative,
            RelativePath = relative,
            SymlinkTarget = source.SymlinkTarget ?? [],
            Capabilities = capabilities,
            SelinuxLabel = label,
            Xattrs = source.Xattrs,
            Casefold = source.Casefold,
            Pino = parentIno,
        };
    }

    private void CreateEntry(F2fsSloadBuildEntry entry)
    {
        var parentInfo = GetNodeInfo(entry.Pino);
        if (parentInfo.BlockAddr == 0)
        {
            throw new FileSystemCorruptedException("F2FS parent directory inode has no node block.");
        }

        var parentBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(parentInfo.BlockAddr, parentBlock);
        if ((parentBlock[3] & InlineDentryFlag) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("The sload planner does not convert inline-dentry directories.");
        }

        var existing = FindEntry(parentBlock, parentInfo.BlockAddr, entry.Pino, entry.NameBytes, entry.Source.Name);
        if (existing != 0)
        {
            entry.Ino = entry.Kind == F2fsSloadEntryKind.RegularFile ? 0u : existing;
            return;
        }

        F2fsSloadHardlinkInfo? hardlink = null;
        if (entry.Kind == F2fsSloadEntryKind.RegularFile && entry.Source.HardlinkKey is { } hardlinkKey)
        {
            if (!_hardlinks.TryGetValue(hardlinkKey, out hardlink))
            {
                hardlink = new F2fsSloadHardlinkInfo();
                _hardlinks[hardlinkKey] = hardlink;
            }
        }

        var aliasBlockAddress = 0u;
        var isAlias = false;
        if (hardlink is not null && hardlink.ToIno != 0)
        {
            var originalInfo = GetNodeInfo(hardlink.ToIno);
            if (originalInfo.BlockAddr == 0)
            {
                throw new FileSystemCorruptedException("F2FS hardlink target inode has no node block.");
            }

            entry.Ino = hardlink.ToIno;
            aliasBlockAddress = originalInfo.BlockAddr;
            isAlias = true;
        }
        else
        {
            entry.Ino = AllocateNid();
        }

        var childBlock = InitInodeBlock(entry);
        AddLink(parentBlock, parentInfo.BlockAddr, entry.Pino, entry.NameBytes, entry.Source.Name, entry.Ino, entry.FileType, 1);
        if (hardlink is not null)
        {
            if (hardlink.ToIno == 0)
            {
                hardlink.ToIno = entry.Ino;
            }
            else
            {
                var original = new byte[F2fsPlannerConstants.NodeSize];
                _device.ReadBlock(aliasBlockAddress, original);
                WriteU32(original, 12, ReadU32(original, 12) + 1);
                _device.WriteBlock(aliasBlockAddress, original);
                return;
            }
        }

        var nodeAddress = 0u;
        ReserveNewBlock(ref nodeAddress, entry.Ino, parentInfo.Version, 0, (int)F2fsPlannerCursegType.HotNode, true);
        WriteNatEntry(entry.Ino, entry.Ino, nodeAddress);
        _device.WriteBlock(nodeAddress, childBlock);
        if (isAlias)
        {
            throw new InvalidOperationException("A hardlink alias cannot allocate a new inode node block.");
        }
    }

    private byte[] InitInodeBlock(F2fsSloadBuildEntry entry)
    {
        var inode = new byte[F2fsPlannerConstants.NodeSize];
        ushort mode;
        uint links;
        ulong size;
        ulong blocks = 1;
        switch (entry.Kind)
        {
            case F2fsSloadEntryKind.Directory:
                mode = (ushort)(entry.Mode | 0x4000);
                links = 2;
                size = F2fsPlannerConstants.BlockSize;
                blocks = 2;
                break;
            case F2fsSloadEntryKind.SymbolicLink:
                mode = (ushort)(entry.Mode | 0xA000);
                links = 1;
                size = (ulong)entry.SymlinkTarget.Length;
                if ((long)size + 1 > MaxInlineData(inode))
                {
                    blocks = 2;
                }

                break;
            default:
                mode = (ushort)(entry.Mode | 0x8000);
                links = 1;
                size = 0;
                break;
        }

        WriteU16(inode, 0, mode);
        inode[2] = ComputeFileTemperature(entry.NameBytes);
        WriteU32(inode, 4, entry.Uid);
        WriteU32(inode, 8, entry.Gid);
        WriteU32(inode, 12, links);
        WriteU64(inode, 16, size);
        WriteU64(inode, 24, blocks);
        WriteU64(inode, 32, unchecked((ulong)entry.Atime));
        WriteU64(inode, 40, unchecked((ulong)entry.Ctime));
        WriteU64(inode, 48, unchecked((ulong)entry.Mtime));
        WriteU32(inode, 56, entry.AtimeNanoseconds);
        WriteU32(inode, 60, entry.CtimeNanoseconds);
        WriteU32(inode, 64, entry.MtimeNanoseconds);
        WriteU32(inode, 72, entry.Kind == F2fsSloadEntryKind.Directory ? 1u : 0u);
        inode[3] = InlineXattrFlag;
        if (entry.Casefold)
        {
            WriteU32(inode, 80, InodeFlagCasefold);
        }

        WriteU32(inode, 84, entry.Pino);
        WriteU32(inode, 88, (uint)entry.NameBytes.Length);
        entry.NameBytes.CopyTo(inode.AsSpan(92));
        if ((FeatureWord & (uint)F2fsPlannerFeature.ExtraAttr) != 0)
        {
            inode[3] |= InlineExtraAttrFlag;
            WriteU16(inode, F2fsPlannerConstants.ExtraIsizeOffset, F2fsPlannerInodeCodec.CalcExtraIsize((F2fsPlannerFeature)FeatureWord));
        }

        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeCrtime) != 0)
        {
            WriteU64(inode, F2fsPlannerConstants.InodeCrtimeOffset, unchecked((ulong)entry.BirthTime));
            WriteU32(inode, 380, entry.BirthTimeNanoseconds);
        }

        WriteU32(inode, F2fsPlannerConstants.FooterNidOffset, entry.Ino);
        WriteU32(inode, F2fsPlannerConstants.FooterInoOffset, entry.Ino);
        var flag = entry.Kind == F2fsSloadEntryKind.Directory ? 0u : 1u;
        WriteU32(inode, F2fsPlannerConstants.FooterFlagOffset, flag);
        WriteU64(inode, F2fsPlannerConstants.FooterCpVersionOffset, CheckpointVer);
        if (entry.Kind == F2fsSloadEntryKind.Directory)
        {
            MakeEmptyDirectory(inode, entry);
        }
        else if (entry.Kind == F2fsSloadEntryKind.SymbolicLink)
        {
            PageSymlink(inode, entry);
        }

        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeChecksum) != 0)
        {
            WriteU32(inode, F2fsPlannerConstants.InodeChecksumOffset, F2fsPlannerChecksum.InodeChecksum(ChecksumSeed, inode));
        }

        return inode;
    }

    private void MakeEmptyDirectory(byte[] inode, F2fsSloadBuildEntry entry)
    {
        var block = new byte[F2fsPlannerConstants.BlockSize];
        var entriesOffset = F2fsPlannerConstants.DentryEntriesOffset;
        var namesOffset = F2fsPlannerConstants.DentryNamesOffset;
        WriteU32(block, entriesOffset, 0);
        WriteU32(block, entriesOffset + 4, entry.Ino);
        WriteU16(block, entriesOffset + 8, 1);
        block[entriesOffset + 10] = F2fsPlannerConstants.FileTypeDirectory;
        block[namesOffset] = (byte)'.';
        var second = entriesOffset + F2fsPlannerConstants.DentrySize;
        WriteU32(block, second, 0);
        WriteU32(block, second + 4, entry.Pino);
        WriteU16(block, second + 8, 2);
        block[second + 10] = F2fsPlannerConstants.FileTypeDirectory;
        block[namesOffset + F2fsPlannerConstants.DentrySlotLength] = (byte)'.';
        block[namesOffset + F2fsPlannerConstants.DentrySlotLength + 1] = (byte)'.';
        SetBitLe(0, block);
        SetBitLe(1, block);
        var info = GetNodeInfo(entry.Ino);
        var address = 0u;
        ReserveNewBlock(ref address, entry.Ino, info.Version, 0, (int)F2fsPlannerCursegType.HotData, false);
        _device.WriteBlock(address, block);
        WriteU32(inode, FirstAddressOffset(inode), address);
    }

    private void PageSymlink(byte[] inode, F2fsSloadBuildEntry entry)
    {
        var target = entry.SymlinkTarget;
        if (target.Length + 1 <= MaxInlineData(inode))
        {
            inode[3] |= InlineDataFlag | 0x08;
            target.CopyTo(inode.AsSpan(FirstAddressOffset(inode) + 4));
            return;
        }

        var data = new byte[F2fsPlannerConstants.BlockSize];
        target.CopyTo(data);
        var info = GetNodeInfo(entry.Ino);
        var address = 0u;
        ReserveNewBlock(ref address, entry.Ino, info.Version, 0, (int)F2fsPlannerCursegType.WarmData, false);
        _device.WriteBlock(address, data);
        WriteU32(inode, FirstAddressOffset(inode), address);
    }

    private byte ComputeFileTemperature(ReadOnlySpan<byte> name)
    {
        var coldCount = (int)ExtensionCount;
        var total = coldCount + HotExtensionCount;
        for (var i = 0; i < total; i++)
        {
            if (IsExtensionExist(name, Extensions[i]))
            {
                return i < coldCount ? (byte)0x01 : (byte)0x20;
            }
        }

        return 0;
    }

    private static bool IsExtensionExist(ReadOnlySpan<byte> name, ReadOnlySpan<byte> extension)
    {
        var subLength = 0;
        while (subLength < extension.Length && extension[subLength] != 0)
        {
            subLength++;
        }

        if (name.Length < subLength + 2)
        {
            return false;
        }

        for (var i = 1; i < name.Length - subLength; i++)
        {
            if (name[i] != (byte)'.')
            {
                continue;
            }

            var match = true;
            for (var j = 0; j < subLength; j++)
            {
                var left = name[i + 1 + j];
                var right = extension[j];
                if (left is >= (byte)'A' and <= (byte)'Z')
                {
                    left = (byte)(left + 32);
                }

                if (right is >= (byte)'A' and <= (byte)'Z')
                {
                    right = (byte)(right + 32);
                }

                if (left != right)
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static int DirBuckets(int level, int dirLevel) => level + dirLevel < MaxDirHashDepth / 2 ? 1 << (level + dirLevel) : 1 << (MaxDirHashDepth / 2 - 1);

    private static int BucketBlocks(int level) => level < MaxDirHashDepth / 2 ? 2 : 4;

    private static uint DirBlockIndex(int level, int dirLevel, uint bucket)
    {
        ulong index = 0;
        for (var i = 0; i < level; i++)
        {
            index += (ulong)DirBuckets(i, dirLevel) * (uint)BucketBlocks(i);
        }

        index += (ulong)bucket * (uint)BucketBlocks(level);
        return checked((uint)index);
    }

    private static int FindNextZeroBitLe(ReadOnlySpan<byte> bitmap, int maxSlots, int start)
    {
        for (var i = start; i < maxSlots; i++)
        {
            if (!TestBitLe(i, bitmap))
            {
                return i;
            }
        }

        return maxSlots;
    }

    private static int FindNextBitLe(ReadOnlySpan<byte> bitmap, int maxSlots, int start)
    {
        for (var i = start; i < maxSlots; i++)
        {
            if (TestBitLe(i, bitmap))
            {
                return i;
            }
        }

        return maxSlots;
    }

    private static int RoomForFilename(ReadOnlySpan<byte> block, int slots)
    {
        var bitStart = 0;
        while (true)
        {
            var zeroStart = FindNextZeroBitLe(block, DentryBitmapResultSlots, bitStart);
            if (zeroStart >= DentryBitmapResultSlots)
            {
                return DentryBitmapResultSlots;
            }

            var zeroEnd = FindNextBitLe(block, DentryBitmapResultSlots, zeroStart + 1);
            if (zeroEnd - zeroStart >= slots)
            {
                return zeroStart;
            }

            bitStart = zeroEnd;
        }
    }

    private static void WriteDentry(byte[] block, int bitPos, uint hash, ReadOnlySpan<byte> name, uint ino, byte fileType, int slots)
    {
        var entryOffset = F2fsPlannerConstants.DentryEntriesOffset + bitPos * F2fsPlannerConstants.DentrySize;
        WriteU32(block, entryOffset, hash);
        WriteU32(block, entryOffset + 4, ino);
        WriteU16(block, entryOffset + 8, (ushort)name.Length);
        block[entryOffset + 10] = fileType;
        var nameOffset = F2fsPlannerConstants.DentryNamesOffset + bitPos * F2fsPlannerConstants.DentrySlotLength;
        name.CopyTo(block.AsSpan(nameOffset));
        if (nameOffset + name.Length < block.Length)
        {
            block[nameOffset + name.Length] = 0;
        }

        for (var i = 0; i < slots; i++)
        {
            SetBitLe(bitPos + i, block);
        }
    }

    private void AddLink(byte[] parent, uint parentBlockAddress, uint parentIno, ReadOnlySpan<byte> nameBytes, string name, uint childIno, byte fileType, int incLink)
    {
        var hash = ComputeDentryHash(parent, name);
        var pino = ReadU32(parent, F2fsPlannerConstants.FooterInoOffset);
        if (pino == 0)
        {
            throw new FileSystemCorruptedException("F2FS parent directory footer has no inode number.");
        }

        var dirLevel = parent[347];
        var currentDepth = (int)ReadU32(parent, 72);
        var slots = (nameBytes.Length + F2fsPlannerConstants.DentrySlotLength - 1) >> 3;
        var level = 0;
        while (true)
        {
            if (currentDepth == MaxDirHashDepth)
            {
                throw new F2fsPlannerCapacityExceededException("F2FS directory hash depth exhausted while adding an entry.");
            }

            if (level == currentDepth)
            {
                currentDepth++;
            }

            var nbucket = DirBuckets(level, dirLevel);
            var nblock = BucketBlocks(level);
            var bidx = DirBlockIndex(level, dirLevel, hash % (uint)nbucket);
            for (var block = bidx; block < bidx + (uint)nblock; block++)
            {
                var dnode = GetDnode(parent, parentBlockAddress, pino, block, true);
                var dentryBlock = new byte[F2fsPlannerConstants.BlockSize];
                if (dnode.DataBlockAddr == NullAddress)
                {
                    NewDataBlock(dnode, (int)F2fsPlannerCursegType.HotData);
                }
                else
                {
                    _device.ReadBlock(dnode.DataBlockAddr, dentryBlock);
                }

                var bitPos = RoomForFilename(dentryBlock, slots);
                if (bitPos >= DentryBitmapResultSlots)
                {
                    continue;
                }

                WriteDentry(dentryBlock, bitPos, hash, nameBytes, childIno, fileType, slots);
                _device.WriteBlock(dnode.DataBlockAddr, dentryBlock);
                if (ReadU32(parent, 72) != (uint)currentDepth)
                {
                    WriteU32(parent, 72, (uint)currentDepth);
                    dnode.InodeDirty = true;
                }

                if (incLink != 0 && fileType == F2fsPlannerConstants.FileTypeDirectory)
                {
                    WriteU32(parent, 12, ReadU32(parent, 12) + 1);
                    dnode.InodeDirty = true;
                }

                if ((ulong)((block + 1) * F2fsPlannerConstants.BlockSize) > ReadU64(parent, 16))
                {
                    WriteU64(parent, 16, (ulong)((block + 1) * F2fsPlannerConstants.BlockSize));
                    dnode.InodeDirty = true;
                }

                if (dnode.NodeDirty)
                {
                    WriteNodeBlock(dnode);
                    dnode.NodeDirty = false;
                }

                if (dnode.InodeDirty)
                {
                    UpdateInodeBlock(parent, parentBlockAddress);
                }

                return;
            }

            level++;
        }
    }

    private uint FindEntry(byte[] parent, uint parentBlockAddress, uint parentIno, ReadOnlySpan<byte> nameBytes, string name)
    {
        var hash = ComputeDentryHash(parent, name);
        var maxDepth = (int)ReadU32(parent, 72);
        var dirLevel = parent[347];
        for (var level = 0; level < maxDepth; level++)
        {
            var nbucket = DirBuckets(level, dirLevel);
            var bidx = DirBlockIndex(level, dirLevel, hash % (uint)nbucket);
            var end = bidx + (uint)BucketBlocks(level);
            for (var block = bidx; block < end; block++)
            {
                var dnode = GetDnode(parent, parentBlockAddress, parentIno, block, false);
                if (dnode.DataBlockAddr == NullAddress)
                {
                    continue;
                }

                var dentryBlock = new byte[F2fsPlannerConstants.BlockSize];
                _device.ReadBlock(dnode.DataBlockAddr, dentryBlock);
                var bitPos = 0;
                while (bitPos < DentryBitmapResultSlots)
                {
                    if (!TestBitLe(bitPos, dentryBlock))
                    {
                        bitPos++;
                        continue;
                    }

                    var entryOffset = F2fsPlannerConstants.DentryEntriesOffset + bitPos * F2fsPlannerConstants.DentrySize;
                    var nameLength = ReadU16(dentryBlock, entryOffset + 8);
                    if (nameLength == nameBytes.Length && ReadU32(dentryBlock, entryOffset) == hash)
                    {
                        var filenameOffset = F2fsPlannerConstants.DentryNamesOffset + bitPos * F2fsPlannerConstants.DentrySlotLength;
                        var equal = true;
                        for (var j = 0; j < nameLength; j++)
                        {
                            if (dentryBlock[filenameOffset + j] != nameBytes[j])
                            {
                                equal = false;
                                break;
                            }
                        }

                        if (equal)
                        {
                            return ReadU32(dentryBlock, entryOffset + 4);
                        }
                    }

                    bitPos += (nameLength + F2fsPlannerConstants.DentrySlotLength - 1) >> 3;
                }
            }
        }

        return 0;
    }

    private static uint ComputeDentryHash(ReadOnlySpan<byte> parentInode, string name)
        => (ReadU32(parentInode, 80) & InodeFlagCasefold) != 0
            ? F2fsCasefold.ComputeHash(name)
            : F2fsDentryHash.Compute(name);

    private void BuildFile(F2fsSloadBuildEntry entry)
    {
        if (entry.Ino == 0)
        {
            return;
        }

        if (entry.Source.HardlinkKey is { } hardlinkKey)
        {
            if (!_hardlinks.TryGetValue(hardlinkKey, out var info))
            {
                info = new F2fsSloadHardlinkInfo();
                _hardlinks[hardlinkKey] = info;
            }

            if (info.ToIno != 0 && info.Nbuild != 0)
            {
                return;
            }

            info.Nbuild++;
        }

        using var content = OpenContent(entry);
        if (entry.Size <= DefMaxInlineData)
        {
            var nodeInfo = GetNodeInfo(entry.Ino);
            var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
            _device.ReadBlock(nodeInfo.BlockAddr, inodeBlock);
            inodeBlock[3] |= InlineDataFlag | 0x08;
            if ((FeatureWord & (uint)F2fsPlannerFeature.ExtraAttr) != 0)
            {
                inodeBlock[3] |= InlineExtraAttrFlag;
                WriteU16(inodeBlock, F2fsPlannerConstants.ExtraIsizeOffset, F2fsPlannerInodeCodec.CalcExtraIsize((F2fsPlannerFeature)FeatureWord));
            }

            if (entry.Size > 0)
            {
                var contentBytes = new byte[entry.Size];
                ReadExactly(content, contentBytes);
                contentBytes.CopyTo(inodeBlock, FirstAddressOffset(inodeBlock) + 4);
            }

            WriteU64(inodeBlock, 16, (ulong)entry.Size);
            UpdateInodeBlock(inodeBlock, nodeInfo.BlockAddr);
        }
        else if (_compressionEnabled && _compression.Accepts(entry.FilterPath))
        {
            BuildCompressedFile(entry, content);
        }
        else
        {
            var buffer = new byte[F2fsPlannerConstants.BlockSize];
            var offset = 0ul;
            while (true)
            {
                var read = content.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                WriteData(entry.Ino, buffer, read, offset, F2fsSloadWriteMode.Normal);
                offset += (ulong)read;
            }
        }

        if (!_compressionEnabled || IsReadOnly)
        {
            UpdateLargestExtent(entry.Ino);
        }
    }

    private void BuildCompressedFile(F2fsSloadBuildEntry entry, Stream content)
    {
        var compressor = _compressor!;
        var ino = entry.Ino;
        var nodeInfo = GetNodeInfo(ino);
        var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(nodeInfo.BlockAddr, inodeBlock);
        inodeBlock[392] = _compression.KernelAlgorithmId();
        inodeBlock[393] = (byte)_compression.LogClusterSize;
        WriteU32(inodeBlock, 80, InodeFlagCompress);
        if (_compression.ReadOnly)
        {
            inodeBlock[3] |= 0x80;
        }

        UpdateInodeBlock(inodeBlock, nodeInfo.BlockAddr);
        var readLength = compressor.ClusterBytes;
        var cluster = new byte[readLength];
        var offset = 0ul;
        var compressedBlocks = 0u;
        while (true)
        {
            var read = ReadUpTo(content, cluster, readLength);
            if (read <= 0)
            {
                break;
            }

            if (read == readLength && compressor.TryCompress(cluster, readLength, out var compressed))
            {
                WriteData(ino, default, F2fsPlannerConstants.BlockSize, offset, F2fsSloadWriteMode.AddressTag, CompressAddress);
                var written = WriteData(ino, compressed, compressed.Length, offset + F2fsPlannerConstants.BlockSize, F2fsSloadWriteMode.CompressData);
                if (written != (ulong)compressed.Length)
                {
                    throw new InvalidOperationException("F2FS compressed cluster write length mismatch.");
                }

                var currentCompressedBlocks = (uint)((readLength - compressed.Length) / F2fsPlannerConstants.BlockSize);
                compressedBlocks += currentCompressedBlocks;
                if (!_compression.ReadOnly)
                {
                    var fixOffset = offset + F2fsPlannerConstants.BlockSize + (ulong)compressed.Length;
                    for (var i = 0u; i + 1 < currentCompressedBlocks; i++)
                    {
                        WriteData(ino, default, F2fsPlannerConstants.BlockSize, fixOffset + (ulong)i * F2fsPlannerConstants.BlockSize, F2fsSloadWriteMode.AddressTag, NewAddress);
                    }
                }
            }
            else
            {
                var written = WriteData(ino, cluster, read, offset, F2fsSloadWriteMode.Normal);
                if (written != (ulong)read)
                {
                    throw new InvalidOperationException("F2FS uncompressed fallback write length mismatch.");
                }
            }

            offset += (ulong)read;
        }

        var finalInfo = GetNodeInfo(ino);
        var finalBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(finalInfo.BlockAddr, finalBlock);
        WriteU64(finalBlock, 16, offset);
        if (!_compression.ReadOnly)
        {
            WriteU64(finalBlock, F2fsPlannerConstants.InodeComprBlocksOffset, compressedBlocks);
            WriteU64(finalBlock, 24, ReadU64(finalBlock, 24) + compressedBlocks);
        }

        UpdateInodeBlock(finalBlock, finalInfo.BlockAddr);
        if (!_compression.ReadOnly)
        {
            TotalValidBlockCount += compressedBlocks;
            if ((ulong)TotalValidBlockCount >= UserBlockCount)
            {
                throw new F2fsPlannerCapacityExceededException("F2FS image has no free user blocks after compressed block accounting.");
            }
        }
    }

    private static Stream OpenContent(F2fsSloadBuildEntry entry)
    {
        if (entry.Source.Content is { } content)
        {
            return new MemoryStream(content, writable: false);
        }

        if (entry.Source.SourcePath is { } path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        return new MemoryStream([], writable: false);
    }

    private static int ReadUpTo(Stream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = stream.Read(buffer, total, count - total);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void ReadExactly(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0)
            {
                throw new FileSystemCorruptedException("F2FS source file is shorter than its manifest size.");
            }

            total += read;
        }
    }

    private static string NormalizeMountPoint(string? mountPoint)
    {
        if (string.IsNullOrEmpty(mountPoint))
        {
            return "/";
        }

        var trimmed = mountPoint.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return "/";
        }

        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    private string CanonicalPath(string relativePath) => _mountPoint == "/" ? relativePath : F2fsSloadManifest.NormalizeRelativePath(_mountPoint) + "/" + relativePath;

    private bool TryLookupFsConfig(string relativePath, out F2fsSloadFsConfigEntry config)
    {
        var table = _fsConfig!;
        if (table.TryGetValue(relativePath, out var found))
        {
            config = found!;
            return true;
        }

        if (_mountPoint != "/" && table.TryGetValue(CanonicalPath(relativePath), out found))
        {
            config = found!;
            return true;
        }

        config = default!;
        return false;
    }

    private static Dictionary<string, F2fsSloadFsConfigEntry>? NormalizeFsConfig(IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? source)
    {
        if (source is null)
        {
            return null;
        }

        var result = new Dictionary<string, F2fsSloadFsConfigEntry>(StringComparer.Ordinal);
        foreach (var pair in source)
        {
            result[F2fsSloadManifest.NormalizeRelativePath(pair.Key)] = pair.Value;
        }

        return result;
    }

    internal void ApplyRootSelinux()
    {
        var wroteSelinux = false;
        if (_rootXattrs is { Count: > 0 } rootXattrs)
        {
            foreach (var pair in rootXattrs.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                F2fsXattrNames.Parse(pair.Key);
                F2fsXattrNames.ValidateValue(pair.Value);
                SetXattr(RootIno, pair.Key, pair.Value);
                if (pair.Key == "security.selinux")
                {
                    wroteSelinux = true;
                }
            }
        }

        if (wroteSelinux)
        {
            return;
        }

        if (_rootSelinuxLabel is not null)
        {
            if (_rootSelinuxLabel.Length != 0)
            {
                SetSelinuxXattr(RootIno, _rootSelinuxLabel);
            }

            return;
        }

        if (_fileContexts is null)
        {
            return;
        }

        var lookupPath = "/" + _mountPoint;
        var label = ResolveSelinuxLabel(lookupPath, 0x4000);
        SetSelinuxXattr(RootIno, label);
    }

    private void ApplyEntryXattrs(F2fsSloadBuildEntry entry)
    {
        if (entry.Xattrs is { Count: > 0 } xattrs)
        {
            foreach (var pair in xattrs.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                F2fsXattrNames.Parse(pair.Key);
                F2fsXattrNames.ValidateValue(pair.Value);
                SetXattr(entry.Ino, pair.Key, pair.Value);
            }
        }

        if (entry.Xattrs?.ContainsKey("security.selinux") == true)
        {
            return;
        }

        var label = entry.SelinuxLabel;
        if (label is null)
        {
            if (_fileContexts is null)
            {
                return;
            }

            var lookupPath = "/" + _mountPoint + "/" + entry.RelativePath;
            label = ResolveSelinuxLabel(lookupPath, SelinuxEntryMode(entry));
        }
        else if (label.Length == 0)
        {
            return;
        }

        SetSelinuxXattr(entry.Ino, label);
    }

    private static ushort SelinuxEntryMode(F2fsSloadBuildEntry entry)
    {
        var typeBits = entry.Kind switch
        {
            F2fsSloadEntryKind.Directory => 0x4000,
            F2fsSloadEntryKind.SymbolicLink => 0xA000,
            F2fsSloadEntryKind.RegularFile => 0x8000,
            _ => 0,
        };
        return (ushort)(typeBits | (entry.Mode & 0xFFFF));
    }

    private byte[] ResolveSelinuxLabel(string path, ushort mode)
    {
        var result = _fileContexts!.Lookup(path, mode);
        if (!result.IsFound)
        {
            throw new InvalidDataException(
                $"F2FS sload cannot lookup security context for '{path}' (status {result.Status}, errno {result.Errno}).");
        }

        return System.Text.Encoding.UTF8.GetBytes(result.Label!);
    }

    private void SetSelinuxXattr(uint ino, ReadOnlySpan<byte> label)
        => SetXattr(ino, "security.selinux", label);

    private void SetXattr(uint ino, string name, ReadOnlySpan<byte> value)
    {
        if (ino < 3)
        {
            return;
        }

        var parsed = F2fsXattrNames.Parse(name);
        var shortName = System.Text.Encoding.UTF8.GetBytes(parsed.Name);
        var nodeInfo = GetNodeInfo(ino);
        if (nodeInfo.BlockAddr == 0)
        {
            return;
        }

        var inode = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(nodeInfo.BlockAddr, inode);
        var inlineAddrs = GetInlineXattrAddrs(inode);
        var inlineSize = inlineAddrs * 4;
        var xattr = new byte[inlineSize + F2fsPlannerConstants.BlockSize];
        var inlineOffset = F2fsPlannerConstants.InodeAddrOffset + (F2fsPlannerConstants.DefAddrsPerInode - inlineAddrs) * 4;
        if (inlineSize > 0)
        {
            Array.Copy(inode, inlineOffset, xattr, 0, inlineSize);
        }

        var xnid = ReadU32(inode, 76);
        byte[]? xattrNode = null;
        var xattrNodeAddress = 0u;
        if (xnid != 0)
        {
            var xattrInfo = GetNodeInfo(xnid);
            if (xattrInfo.BlockAddr == 0)
            {
                return;
            }

            xattrNodeAddress = xattrInfo.BlockAddr;
            xattrNode = new byte[F2fsPlannerConstants.BlockSize];
            _device.ReadBlock(xattrNodeAddress, xattrNode);
            Array.Copy(xattrNode, 0, xattr, inlineSize, F2fsPlannerConstants.BlockSize);
            Array.Clear(xattr, inlineSize + F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.NodeFooterSize, F2fsPlannerConstants.NodeFooterSize);
        }

        if (ReadU32(xattr, 0) != 0xF2F52011)
        {
            WriteU32(xattr, 0, 0xF2F52011);
            WriteU32(xattr, 4, 1);
        }

        var xattrSize = (xnid != 0 ? F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.NodeFooterSize : 0) + inlineSize;
        var position = 24;
        var lastPosition = 24;
        var foundPosition = -1;
        while (position + 4 <= xattrSize)
        {
            if (ReadU32(xattr, position) == 0)
            {
                break;
            }

            var nameIndex = xattr[position];
            var nameLength = xattr[position + 1];
            var valueSize = ReadU16(xattr, position + 2);
            var entrySize = Align4(4 + nameLength + valueSize);
            if (position + entrySize > xattrSize)
            {
                return;
            }

            if (nameIndex == parsed.Index && nameLength == shortName.Length
                && xattr.AsSpan(position + 4, nameLength).SequenceEqual(shortName))
            {
                foundPosition = position;
            }

            lastPosition = position + entrySize;
            position = lastPosition;
        }

        var newEntrySize = Align4(4 + shortName.Length + value.Length);
        var capacity = inlineSize + F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.NodeFooterSize;
        var free = capacity - lastPosition;
        var oldEntrySize = 0;
        if (foundPosition >= 0)
        {
            oldEntrySize = Align4(4 + xattr[foundPosition + 1] + ReadU16(xattr, foundPosition + 2));
            free += oldEntrySize;
        }

        if (free < newEntrySize)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"F2FS extended attributes of inode {ino} exceed the inline and external node capacity.");
        }

        var newLast = lastPosition;
        if (foundPosition >= 0)
        {
            Buffer.BlockCopy(xattr, foundPosition + oldEntrySize, xattr, foundPosition, lastPosition - (foundPosition + oldEntrySize));
            newLast -= oldEntrySize;
            Array.Clear(xattr, newLast, oldEntrySize);
        }

        Array.Clear(xattr, newLast, newEntrySize);
        xattr[newLast] = parsed.Index;
        xattr[newLast + 1] = (byte)shortName.Length;
        WriteU16(xattr, newLast + 2, (ushort)value.Length);
        shortName.CopyTo(xattr.AsSpan(newLast + 4));
        value.CopyTo(xattr.AsSpan(newLast + 4 + shortName.Length));
        var newHeaderSize = newLast + newEntrySize;
        if (inlineSize > 0)
        {
            Array.Copy(xattr, 0, inode, inlineOffset, inlineSize);
        }

        if (newHeaderSize > inlineSize)
        {
            if (xnid == 0)
            {
                var newNid = AllocateNid();
                var newNode = NewXattrNodeBlock(inode, newNid, out var newAddress);
                WriteU32(inode, 76, newNid);
                Array.Copy(xattr, inlineSize, newNode, 0, F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.NodeFooterSize);
                _device.WriteBlock(newAddress, newNode);
            }
            else
            {
                Array.Copy(xattr, inlineSize, xattrNode!, 0, F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.NodeFooterSize);
                _device.WriteBlock(xattrNodeAddress, xattrNode!);
            }
        }

        UpdateInodeBlock(inode, nodeInfo.BlockAddr);
    }

    private byte[] NewXattrNodeBlock(byte[] inodeBlock, uint newNid, out uint blockAddress)
    {
        const uint xattrNodeOffset = 0x1FFFFFFF;
        var node = new byte[F2fsPlannerConstants.NodeSize];
        var ownerIno = ReadU32(inodeBlock, F2fsPlannerConstants.FooterInoOffset);
        var ownerIsDirectory = (ReadU16(inodeBlock, 0) & 0xF000) == 0x4000;
        WriteU32(node, F2fsPlannerConstants.FooterNidOffset, newNid);
        WriteU32(node, F2fsPlannerConstants.FooterInoOffset, ownerIno);
        var flag = xattrNodeOffset << 3;
        if (!ownerIsDirectory)
        {
            flag |= 1;
        }

        WriteU32(node, F2fsPlannerConstants.FooterFlagOffset, flag);
        WriteU64(node, F2fsPlannerConstants.FooterCpVersionOffset, CheckpointVer);
        var type = IsDnodeOffset((int)xattrNodeOffset)
            ? (ownerIsDirectory ? (int)F2fsPlannerCursegType.HotNode : (int)F2fsPlannerCursegType.WarmNode)
            : (int)F2fsPlannerCursegType.ColdNode;
        var version = GetNodeInfo(newNid).Version;
        var address = 0u;
        ReserveNewBlock(ref address, newNid, version, 0, type, false);
        WriteNatEntry(newNid, ownerIno, address);
        WriteU64(inodeBlock, 24, ReadU64(inodeBlock, 24) + 1);
        blockAddress = address;
        return node;
    }

    private static int Align4(int size) => (size + 3) & ~3;
}