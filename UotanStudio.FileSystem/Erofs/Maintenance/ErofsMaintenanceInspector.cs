using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

internal sealed partial class ErofsMaintenanceInspector
{
    private readonly ErofsMaintenanceSource _source;
    private readonly ErofsCheckOptions _options;
    private readonly CancellationToken _ct;
    private readonly bool _collectDump;
    private readonly ErofsIssueSink _issues;
    private readonly List<ErofsRepairEdit> _edits = [];
    private readonly List<ErofsDumpInode> _dumpInodes = [];
    private readonly List<ErofsDumpDirectory> _dumpDirectories = [];
    private readonly List<ErofsDumpExtent> _dumpExtents = [];
    private readonly List<ErofsDumpChunk> _dumpChunks = [];
    private readonly List<ErofsDumpXattrSet> _dumpXattrSets = [];
    private readonly List<ErofsTreeEntry> _treeEntries = [];
    private readonly List<ErofsPayloadCandidate> _payloadCandidates = [];
    private readonly List<ErofsDumpDevice> _devices = [];
    private readonly List<(long Start, long End)> _primaryRanges = [];
    private readonly Dictionary<ulong, ErofsAnalyzedInode> _analyzed = [];
    private readonly HashSet<ulong> _visitedDirectories = [];
    private readonly HashSet<ulong> _allInodeNids = [];
    private readonly HashSet<ulong> _treeNids = [];
    private readonly Dictionary<ulong, int> _linkCounts = [];
    private readonly List<ErofsXattrPrefixRecord> _prefixRecords = [];
    private readonly Dictionary<ErofsCompressionAlgorithm, ErofsAlgorithmAccumulator> _algorithmStats = [];
    private ErofsSuperblock? _sb;
    private int _blockBits;
    private int _blockSize;
    private long _primaryLength;
    private ulong _primaryBlocks;
    private long _declaredBytes;
    private byte[]? _metaboxData;
    private ErofsDeviceSlot[] _deviceSlots = [];
    private ErofsDeviceSlot[] _extraDeviceSlots = [];
    private List<(byte BaseIndex, string Infix)>? _prefixTable;
    private bool _prefixTableLoaded;
    private int _sharedXattrReferenceCount;
    private long _sharedXattrUsedBytes;
    private ErofsParser? _parser;
    private bool _parserFailed;
    private string? _parserFailure;
    private ErofsDumpInode? _packedInodeDump;
    private ErofsDumpInode? _metaboxInodeDump;
    private long? _metaboxDataLength;
    private ulong? _packedInodeSize;
    private bool _packedInodeValid;
    private int _extentRecordBudgetUsed;
    private long _entriesVisited;
    private long _pathChars;
    private bool _wasStopped;
    private int _verifiedPayloadCount;
    private long _verifiedPayloadBytes;
    private long _statInodeCount;
    private long _statDirectoryCount;
    private long _statFileCount;
    private long _statSymlinkCount;
    private long _statSpecialFileCount;
    private long _statFlatInodeCount;
    private long _statInlineInodeCount;
    private long _statCompressedInodeCount;
    private long _statCompactIndexInodeCount;
    private long _statChunkInodeCount;
    private long _statLogicalDataBytes;
    private long _statStoredDataBytes;
    private long _statPclusterCount;
    private long _statPlainPclusterCount;
    private long _statCompressedPclusterCount;
    private long _statZeroExtentCount;
    private long _statFragmentExtentCount;
    private long _statTailPackedPclusterCount;
    private long _statPartialReferenceCount;
    private long _statChunkCount;
    private long _statChunkHoleCount;
    private long _statXattrEntryCount;
    private long _statSharedXattrEntryCount;
    private ErofsImageGeometry? _geometry;
    private ErofsDumpBlockUsage? _blockUsage;
    private ErofsCompressionStatistics? _compressionStatistics;
    private ErofsDumpMetadata? _metadataDump;

    private ErofsMaintenanceInspector(ErofsMaintenanceSource source, ErofsCheckOptions options, bool collectDump,
        CancellationToken cancellationToken)
    {
        _source = source;
        _options = options;
        _collectDump = collectDump;
        _ct = cancellationToken;
        _issues = new ErofsIssueSink(options.MaximumIssues);
        _primaryLength = source.PrimaryLength;
    }

    internal static ErofsAnalysis Analyze(ErofsMaintenanceSource source, ErofsCheckOptions options, bool collectDump,
        CancellationToken cancellationToken)
    {
        var inspector = new ErofsMaintenanceInspector(source, options, collectDump, cancellationToken);
        return inspector.Execute();
    }

    private ErofsAnalysis Execute()
    {
        try
        {
            if (ReadSuperblock())
            {
                ValidateSuperblockFields();
                ValidateCompressionConfigs();
                ValidateDeviceTable();
                LoadMetaboxData();
                ValidatePackedInode();
                EnsurePrefixTable();
                FinishHiddenInodeMetadata();
                if (_sb is not null)
                {
                    TraverseRoot();
                }

                ValidateInodeCount();
                FinishLinkCounts();
                if (_options.VerifyPayloads)
                {
                    VerifyPayloads();
                }
            }
        }
        catch (ErofsAnalysisStoppedException)
        {
            _wasStopped = true;
        }
        finally
        {
            _parser?.Dispose();
            _parser = null;
        }

        FinalizeStatisticsAndDump();
        var report = new ErofsCheckReport
        {
            Geometry = _geometry,
            Issues = _issues.Issues,
            IssuesTruncated = _issues.Truncated || _wasStopped,
            PayloadVerificationRequested = _options.VerifyPayloads,
            VerifiedPayloadCount = _verifiedPayloadCount,
            VerifiedPayloadBytes = _verifiedPayloadBytes,
        };
        ErofsDumpReport? dump = null;
        if (_collectDump && _geometry is not null && _metadataDump is not null && _blockUsage is not null &&
            _compressionStatistics is not null)
        {
            dump = new ErofsDumpReport(_geometry, _devices, _metadataDump, _blockUsage, _dumpInodes,
                _dumpDirectories, _dumpExtents, _dumpChunks, _dumpXattrSets, _compressionStatistics, _issues.Issues);
        }

        return new ErofsAnalysis(report, dump, _edits, _treeEntries, _payloadCandidates, _wasStopped);
    }

    private bool ReadSuperblock()
    {
        _ct.ThrowIfCancellationRequested();
        if (_primaryLength < ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize)
        {
            _issues.Add(ErofsIssueCode.ImageTooSmall, ErofsCheckSeverity.Critical, ErofsCheckCategory.Image,
                $"Image length {_primaryLength} is shorter than the {ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize}-byte superblock window.");
            return false;
        }

        var baseBytes = new byte[ErofsSuperblock.SuperblockSize];
        if (!_source.TryRead(0, ErofsSuperblock.SuperblockOffset, baseBytes.Length, baseBytes, out var failure))
        {
            _issues.Add(ErofsIssueCode.ImageTooSmall, ErofsCheckSeverity.Critical, ErofsCheckCategory.Image,
                $"The superblock window cannot be read: {failure}");
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(baseBytes) != ErofsSuperblock.Magic)
        {
            _issues.Add(ErofsIssueCode.SuperblockMagic, ErofsCheckSeverity.Critical, ErofsCheckCategory.Superblock,
                $"The superblock magic at offset {ErofsSuperblock.SuperblockOffset} is not 0x{ErofsSuperblock.Magic:X8}.",
                offset: ErofsSuperblock.SuperblockOffset);
            return false;
        }

        ErofsSuperblock superblock;
        try
        {
            superblock = ErofsSuperblock.FromBytes(baseBytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _issues.Add(ErofsIssueCode.SuperblockMagic, ErofsCheckSeverity.Critical, ErofsCheckCategory.Superblock,
                $"The superblock cannot be decoded: {ex.Message}", offset: ErofsSuperblock.SuperblockOffset);
            return false;
        }

        if (superblock.BlockSizeBits is < 9 or > 16)
        {
            _issues.Add(ErofsIssueCode.SuperblockBlockSize, ErofsCheckSeverity.Critical, ErofsCheckCategory.Superblock,
                $"The block-size shift {superblock.BlockSizeBits} is outside 9..16.", offset: ErofsSuperblock.SuperblockOffset + 12);
            return false;
        }

        var superblockByteLength = ErofsSuperblock.SuperblockSize + superblock.SbExtSlots * ErofsSuperblock.ExtSlotSize;
        if (superblock.SbExtSlots > 0)
        {
            var available = (int)Math.Min(superblockByteLength, _primaryLength - ErofsSuperblock.SuperblockOffset);
            if (available < superblockByteLength)
            {
                _issues.Add(ErofsIssueCode.SuperblockExtension, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"The superblock declares {superblock.SbExtSlots} extension slot(s) but only {available} byte(s) of the {superblockByteLength}-byte region exist.",
                    offset: ErofsSuperblock.SuperblockOffset);
            }

            if (available >= ErofsSuperblock.SuperblockSize)
            {
                var wideBytes = new byte[available];
                if (_source.TryRead(0, ErofsSuperblock.SuperblockOffset, available, wideBytes, out var wideFailure))
                {
                    try
                    {
                        superblock = ErofsSuperblock.FromBytes(wideBytes);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockExtension, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"The extended superblock cannot be decoded: {ex.Message}", offset: ErofsSuperblock.SuperblockOffset);
                    }
                }
                else
                {
                    _issues.Add(ErofsIssueCode.SuperblockExtension, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                        $"The extended superblock cannot be read: {wideFailure}", offset: ErofsSuperblock.SuperblockOffset);
                }
            }
        }

        _sb = superblock;
        _blockBits = superblock.BlockSizeBits;
        _blockSize = 1 << _blockBits;
        _primaryBlocks = superblock.BlockCount64;
        if (superblock.Has48Bit && superblock.RootNid8b == 0 && superblock.RootNid == 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockInodeCount, ErofsCheckSeverity.Warning, ErofsCheckCategory.Superblock,
                "The root inode number is zero.", offset: ErofsSuperblock.SuperblockOffset + 14);
        }

        if (_primaryBlocks == 0 || _primaryBlocks > (ulong)(long.MaxValue / _blockSize))
        {
            _issues.Add(ErofsIssueCode.ImageBlockCount, ErofsCheckSeverity.Error, ErofsCheckCategory.Image,
                $"Declared block count {_primaryBlocks} does not fit the block size {_blockSize}.",
                offset: ErofsSuperblock.SuperblockOffset + 36);
            _declaredBytes = _primaryBlocks == 0 ? 0 : long.MaxValue;
        }
        else
        {
            _declaredBytes = (long)_primaryBlocks * _blockSize;
            if (_declaredBytes > _primaryLength)
            {
                _issues.Add(ErofsIssueCode.ImageBlockCount, ErofsCheckSeverity.Error, ErofsCheckCategory.Image,
                    $"The declared device spans {_declaredBytes} bytes but the primary stream holds {_primaryLength} bytes.",
                    offset: ErofsSuperblock.SuperblockOffset + 36);
            }
            else if (_declaredBytes < _primaryLength)
            {
                _issues.Add(ErofsIssueCode.ImageBlockCount, ErofsCheckSeverity.Info, ErofsCheckCategory.Image,
                    $"The primary stream has {_primaryLength - _declaredBytes} trailing byte(s) beyond the declared device span {_declaredBytes}.",
                    offset: _declaredBytes);
            }
        }

        _geometry = BuildGeometry(superblock);
        return true;
    }

    private void ValidateSuperblockFields()
    {
        if (_sb is not { } sb)
        {
            return;
        }

        if (sb.DirBlkBits != 0 && sb.DirBlkBits != sb.BlockSizeBits)
        {
            _issues.Add(ErofsIssueCode.SuperblockDirectoryBlockSize, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Directory block shift {sb.DirBlkBits} differs from filesystem block shift {sb.BlockSizeBits}.",
                offset: ErofsSuperblock.SuperblockOffset + 90);
        }

        var unknownIncompat = sb.FeatureIncompat & ~ErofsSuperblock.AllIncompat;
        if (unknownIncompat != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockUnknownFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Incompatible feature word 0x{sb.FeatureIncompat:X8} carries unknown bits 0x{unknownIncompat:X8}.",
                offset: ErofsSuperblock.SuperblockOffset + 80);
        }

        if (sb.HasCompressionConfigs && (sb.AvailableComprAlgs & ~0x0F) != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockCompressionBitmap, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Compression algorithm bitmap 0x{sb.AvailableComprAlgs:X4} names algorithms outside the four defined ids.",
                offset: ErofsSuperblock.SuperblockOffset + 84);
        }

        if (sb.BuildTimeNsec >= 1_000_000_000)
        {
            _issues.Add(ErofsIssueCode.SuperblockBuildTimeNanoseconds, ErofsCheckSeverity.Warning, ErofsCheckCategory.Superblock,
                $"The fixed nanosecond field {sb.BuildTimeNsec} is not below one second.",
                offset: ErofsSuperblock.SuperblockOffset + 32);
        }

        if (sb.HasMetabox)
        {
            if (sb.SbExtSlots < 1)
            {
                _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    "The metadata-box feature is declared without a superblock extension slot.",
                    offset: ErofsSuperblock.SuperblockOffset + 13);
            }

            if (sb.MetaBoxNid == 0)
            {
                _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    "The metadata-box feature is declared with a zero container inode number.",
                    offset: ErofsSuperblock.SuperblockOffset + 128);
            }
            else if ((sb.MetaBoxNid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
            {
                _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Metadata-box container inode number 0x{sb.MetaBoxNid:X16} carries the metadata-box flag.",
                    offset: ErofsSuperblock.SuperblockOffset + 128);
            }
        }
        else if (sb.SbExtSlots >= 1 && sb.MetaBoxNid != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockReservedField, ErofsCheckSeverity.Warning, ErofsCheckCategory.Superblock,
                $"Metadata-box container inode number 0x{sb.MetaBoxNid:X16} is present without the metadata-box feature.",
                offset: ErofsSuperblock.SuperblockOffset + 128);
        }

        if ((sb.PackedNid & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockPackedNid, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Packed inode number 0x{sb.PackedNid:X16} carries the metadata-box flag.",
                offset: ErofsSuperblock.SuperblockOffset + 96);
        }

        if (sb.HasCompatIshareXattrs && sb.XattrPrefixCount != 0 && sb.IshareXattrPrefixId >= sb.XattrPrefixCount)
        {
            _issues.Add(ErofsIssueCode.SuperblockIsharePrefix, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Shared-xattr prefix id {sb.IshareXattrPrefixId} is outside the prefix table of length {sb.XattrPrefixCount}.",
                offset: ErofsSuperblock.SuperblockOffset + 105);
        }

        if (!sb.Has48Bit && sb.RootNid8b != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockReservedField, ErofsCheckSeverity.Warning, ErofsCheckCategory.Superblock,
                $"Wide root inode field 0x{sb.RootNid8b:X16} is nonzero without the wide-layout feature.",
                offset: ErofsSuperblock.SuperblockOffset + 112);
        }

        if (!sb.HasMetabox && (sb.RootNid64 & ErofsMaintenanceBinary.MetaboxNidFlag) != 0)
        {
            _issues.Add(ErofsIssueCode.SuperblockMetaboxFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                $"Root inode number 0x{sb.RootNid64:X16} carries the metadata-box flag without the metadata-box feature.",
                offset: ErofsSuperblock.SuperblockOffset + 14);
        }

        if (sb.HasCompatChecksum)
        {
            var windowLength = (int)Math.Min(sb.BlockSize > ErofsSuperblock.SuperblockOffset
                ? sb.BlockSize - ErofsSuperblock.SuperblockOffset : sb.BlockSize,
                _primaryLength - ErofsSuperblock.SuperblockOffset);
            if (windowLength < 8)
            {
                _issues.Add(ErofsIssueCode.SuperblockChecksum, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    "The superblock checksum window is shorter than eight bytes.", offset: ErofsSuperblock.SuperblockOffset);
            }
            else
            {
                var window = new byte[windowLength];
                if (_source.TryRead(0, ErofsSuperblock.SuperblockOffset, windowLength, window, out var failure))
                {
                    var computed = Crc32c.Compute(window.AsSpan(8), ErofsMaintenanceBinary.SuperblockChecksumSeed);
                    if (computed != sb.Checksum)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockChecksum, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"Superblock checksum mismatch: stored 0x{sb.Checksum:X8}, computed 0x{computed:X8}.",
                            offset: ErofsSuperblock.SuperblockOffset + 4, repair: ErofsRepairAction.SuperblockChecksum);
                        var value = new byte[4];
                        BinaryPrimitives.WriteUInt32LittleEndian(value, computed);
                        _edits.Add(new ErofsRepairEdit(ErofsRepairAction.SuperblockChecksum,
                            ErofsSuperblock.SuperblockOffset + 4, value, null, null,
                            $"Recomputed superblock checksum 0x{computed:X8}."));
                    }
                }
                else
                {
                    _issues.Add(ErofsIssueCode.SuperblockChecksum, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                        $"The superblock checksum window cannot be read: {failure}", offset: ErofsSuperblock.SuperblockOffset);
                }
            }
        }

        var metaOffset = (long)sb.MetaBlkAddr * _blockSize;
        if (metaOffset > _primaryLength || (_declaredBytes > 0 && metaOffset > _declaredBytes) ||
            sb.MetaBlkAddr == uint.MaxValue)
        {
            _issues.Add(ErofsIssueCode.MetaBlockAddress, ErofsCheckSeverity.Error, ErofsCheckCategory.Image,
                $"Metadata base block {sb.MetaBlkAddr} (offset {metaOffset}) lies outside the primary device.",
                offset: ErofsSuperblock.SuperblockOffset + 40);
        }

        if (sb.XattrBlkAddr != 0)
        {
            var sharedInMetabox = (sb.FeatureCompat & ErofsSuperblock.CompatSharedEaInMetabox) != 0;
            if (!sharedInMetabox)
            {
                var sharedOffset = (long)sb.XattrBlkAddr * _blockSize;
                if (sharedOffset > _primaryLength || (_declaredBytes > 0 && sharedOffset > _declaredBytes))
                {
                    _issues.Add(ErofsIssueCode.XattrSharedArea, ErofsCheckSeverity.Error, ErofsCheckCategory.Xattr,
                        $"Shared xattr area block {sb.XattrBlkAddr} (offset {sharedOffset}) lies outside the primary device.",
                        offset: ErofsSuperblock.SuperblockOffset + 44);
                }
            }
        }
    }

    private void ValidateCompressionConfigs()
    {
        if (_sb is not { } sb || !sb.HasCompressionConfigs)
        {
            return;
        }

        var bitmap = sb.AvailableComprAlgs;
        var offset = ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize
            + sb.SbExtSlots * ErofsSuperblock.ExtSlotSize;
        Span<byte> lengthBytes = stackalloc byte[2];
        for (var id = 0; id < 4; id++)
        {
            if ((bitmap & (1 << id)) == 0)
            {
                continue;
            }

            offset = checked((int)ErofsMaintenanceBinary.AlignUp(offset, 4));
            if (offset < 0 || offset > _primaryLength - 2)
            {
                _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Compression configuration record {id} starts outside the image at offset {offset}.");
                return;
            }

            if (!_source.TryRead(0, offset, 2, lengthBytes, out var failure))
            {
                _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Compression configuration record {id} cannot be read: {failure}", offset: offset);
                return;
            }

            var length = BinaryPrimitives.ReadUInt16LittleEndian(lengthBytes);
            var expected = id < 2 ? 14 : 6;
            if (length != expected)
            {
                _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Compression configuration record {id} has length {length}; expected {expected}.", offset: offset);
                return;
            }

            if (offset > _primaryLength - 2 - length)
            {
                _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Compression configuration record {id} exceeds the image bounds.", offset: offset);
                return;
            }

            var payload = new byte[length];
            if (!_source.TryRead(0, offset + 2, length, payload, out failure))
            {
                _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                    $"Compression configuration record {id} cannot be read: {failure}", offset: offset);
                return;
            }

            ValidateCompressionConfigPayload(id, payload, offset);
            offset = checked(offset + 2 + length);
        }
    }

    private void ValidateCompressionConfigPayload(int id, byte[] payload, int offset)
    {
        switch (id)
        {
            case 0:
                {
                    var distance = BinaryPrimitives.ReadUInt16LittleEndian(payload);
                    var pclusterBlocks = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2));
                    if (distance == 0 || pclusterBlocks == 0)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"The LZ4 configuration record has distance {distance} and pcluster blocks {pclusterBlocks}.",
                            offset: offset);
                    }

                    break;
                }
            case 1:
                {
                    var dictionary = BinaryPrimitives.ReadUInt32LittleEndian(payload);
                    var format = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4));
                    if (format != 0 || dictionary is < 4096 or > 8 << 20 || (dictionary & (dictionary - 1)) != 0)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"The LZMA configuration record has dictionary {dictionary} and format {format}.",
                            offset: offset);
                    }

                    break;
                }
            case 2:
                {
                    if (payload[0] is < 8 or > 15)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"The DEFLATE configuration record has window bits {payload[0]}.", offset: offset);
                    }

                    break;
                }
            case 3:
                {
                    if (payload[0] != 0 || payload[1] > 10)
                    {
                        _issues.Add(ErofsIssueCode.SuperblockCompressionConfig, ErofsCheckSeverity.Error, ErofsCheckCategory.Superblock,
                            $"The Zstandard configuration record has format {payload[0]} and window field {payload[1]}.",
                            offset: offset);
                    }

                    break;
                }
        }
    }

    private void ValidateDeviceTable()
    {
        if (_sb is not { } sb)
        {
            return;
        }

        _devices.Add(new ErofsDumpDevice
        {
            DeviceId = 0,
            IsPrimary = true,
            TagBytes = [],
            Tag = string.Empty,
            BlockCount = sb.BlockCount64,
            UnifiedStartBlock = 0,
            IsPresent = true,
            AvailableBytes = _primaryLength,
        });
        if (sb.ExtraDevices == 0)
        {
            return;
        }

        if (!sb.HasDeviceTable)
        {
            _issues.Add(ErofsIssueCode.DeviceTableFeature, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                $"The superblock declares {sb.ExtraDevices} extra device(s) without the device-table feature.",
                offset: ErofsSuperblock.SuperblockOffset + 86);
            return;
        }

        var tableOffset = (long)sb.DevtSlotoff * ErofsDeviceSlot.Size;
        var tableLength = (long)sb.ExtraDevices * ErofsDeviceSlot.Size;
        var superblockEnd = ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize
            + sb.SbExtSlots * ErofsSuperblock.ExtSlotSize;
        if (tableOffset < 0 || tableLength <= 0 || tableOffset > _primaryLength || tableLength > _primaryLength - tableOffset ||
            (_declaredBytes > 0 && tableLength > _declaredBytes - tableOffset) ||
            (tableOffset < superblockEnd && tableOffset + tableLength > ErofsSuperblock.SuperblockOffset))
        {
            _issues.Add(ErofsIssueCode.DeviceTableOffset, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                $"Device table at offset {tableOffset} with length {tableLength} exceeds the primary device or overlaps the superblock.",
                offset: tableOffset);
            return;
        }

        _extraDeviceSlots = new ErofsDeviceSlot[sb.ExtraDevices];
        _deviceSlots = new ErofsDeviceSlot[sb.ExtraDevices + 1];
        _deviceSlots[0] = new ErofsDeviceSlot { Blocks = sb.BlockCount64, UniAddr = 0 };
        var runningUnified = sb.BlockCount64;
        for (var i = 0; i < sb.ExtraDevices; i++)
        {
            _ct.ThrowIfCancellationRequested();
            var slotOffset = tableOffset + (long)i * ErofsDeviceSlot.Size;
            var slotBytes = new byte[ErofsDeviceSlot.Size];
            if (!_source.TryRead(0, slotOffset, slotBytes.Length, slotBytes, out var failure))
            {
                _issues.Add(ErofsIssueCode.DeviceTableOffset, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                    $"Device slot {i + 1} cannot be read: {failure}", offset: slotOffset);
                return;
            }

            ErofsDeviceSlot slot;
            try
            {
                slot = ErofsDeviceSlot.FromBytes(slotBytes, sb.Has48Bit);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _issues.Add(ErofsIssueCode.DeviceTableSlot, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                    $"Device slot {i + 1} cannot be decoded: {ex.Message}", offset: slotOffset);
                continue;
            }

            _extraDeviceSlots[i] = slot;
            _deviceSlots[i + 1] = slot;
            if (slot.Blocks == 0)
            {
                _issues.Add(ErofsIssueCode.DeviceTableSlot, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                    $"Device slot {i + 1} declares zero blocks.", offset: slotOffset);
            }

            if (slot.UniAddr != runningUnified)
            {
                _issues.Add(ErofsIssueCode.DeviceTableUnifiedAddress, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                    $"Device slot {i + 1} unified start {slot.UniAddr} differs from the contiguous start {runningUnified}.",
                    offset: slotOffset + 68);
            }

            if (ulong.MaxValue - runningUnified < slot.Blocks)
            {
                _issues.Add(ErofsIssueCode.DeviceTableUnifiedAddress, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                    $"Device slot {i + 1} overflows the unified block address space.", offset: slotOffset + 64);
                runningUnified = ulong.MaxValue;
            }
            else
            {
                runningUnified += slot.Blocks;
            }

            var deviceId = i + 1;
            var available = _source.GetLength(deviceId);
            var declared = slot.Blocks > (ulong)(long.MaxValue / _blockSize)
                ? long.MaxValue : (long)slot.Blocks * _blockSize;
            if (available is { } actual)
            {
                if (declared > actual)
                {
                    _issues.Add(ErofsIssueCode.DeviceTableStream, ErofsCheckSeverity.Error, ErofsCheckCategory.DeviceTable,
                        $"Device {deviceId} stream length {actual} is shorter than its declared span {declared}.", offset: 0);
                }
            }

            _devices.Add(new ErofsDumpDevice
            {
                DeviceId = deviceId,
                IsPrimary = false,
                TagBytes = ErofsMaintenanceBinary.TrimTag(slot.Tag),
                Tag = ErofsMaintenanceBinary.TagText(slot.Tag),
                BlockCount = slot.Blocks,
                UnifiedStartBlock = slot.UniAddr,
                IsPresent = available is not null,
                AvailableBytes = available,
            });
        }
    }

    private ErofsImageGeometry BuildGeometry(ErofsSuperblock sb)
    {
        var names = new List<string>();
        var compatNames = ErofsSuperblock.DescribeCompat(sb.FeatureCompat);
        if (!string.Equals(compatNames, "none", StringComparison.Ordinal) && compatNames.Length > 0)
        {
            names.AddRange(compatNames.Split(", ", StringSplitOptions.RemoveEmptyEntries));
        }

        var incompatNames = ErofsSuperblock.DescribeIncompat(sb.FeatureIncompat, sb.ExtraDevices);
        if (!string.Equals(incompatNames, "none", StringComparison.Ordinal) && incompatNames.Length > 0)
        {
            names.AddRange(incompatNames.Split(", ", StringSplitOptions.RemoveEmptyEntries));
        }

        var algorithms = new List<ErofsCompressionAlgorithm>();
        if (sb.HasCompressionConfigs)
        {
            for (var id = 0; id < 4; id++)
            {
                if ((sb.AvailableComprAlgs & (1 << id)) != 0)
                {
                    algorithms.Add((ErofsCompressionAlgorithm)id);
                }
            }
        }

        var uuidBytes = new byte[16];
        sb.Uuid.AsSpan(0, Math.Min(16, sb.Uuid.Length)).CopyTo(uuidBytes);
        return new ErofsImageGeometry
        {
            BlockSize = sb.BlockSize,
            BlockCount = sb.BlockCount64,
            ImageLength = _primaryLength,
            MetaBlockAddress = sb.MetaBlkAddr,
            MetaByteOffset = (long)sb.MetaBlkAddr * sb.BlockSize,
            XattrBlockAddress = sb.XattrBlkAddr,
            RootNid = sb.RootNid64,
            InodeCount = sb.Inos,
            BuildTimeSeconds = sb.BuildTime,
            BuildTimeNanoseconds = sb.BuildTimeNsec,
            BuildTimeFlags = sb.BuildTime32,
            Uuid = new Guid(uuidBytes),
            VolumeName = sb.VolumeName,
            CompatFeatures = sb.FeatureCompat,
            IncompatFeatures = sb.FeatureIncompat,
            FeatureNames = names,
            SuperblockChecksum = sb.Checksum,
            HasSuperblockChecksum = sb.HasCompatChecksum,
            HasDeviceTable = sb.HasDeviceTable,
            HasMetabox = sb.HasMetabox,
            HasBigPcluster = sb.HasBigPcluster,
            HasChunkedFile = sb.HasChunkedFile,
            HasZtailpacking = sb.HasZtailpacking,
            HasFragments = sb.HasFragments,
            HasXattrPrefixes = sb.HasXattrPrefixes,
            Has48Bit = sb.Has48Bit,
            HasCompressionConfigs = sb.HasCompressionConfigs,
            CompressionConfigurationBitmap = sb.AvailableComprAlgs,
            CompressionAlgorithms = algorithms,
            ExtraDeviceCount = sb.ExtraDevices,
            SuperblockExtensionSlots = sb.SbExtSlots,
            SuperblockByteLength = ErofsSuperblock.SuperblockSize + sb.SbExtSlots * ErofsSuperblock.ExtSlotSize,
        };
    }

    private bool TryReadMetadata(bool inMetabox, long offset, int length, Span<byte> destination, out string? failure)
    {
        _ct.ThrowIfCancellationRequested();
        if (inMetabox)
        {
            var data = _metaboxData;
            if (data is null)
            {
                failure = "METABOX data is unavailable.";
                return false;
            }

            if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
            {
                failure = $"Range [{offset}, +{length}) exceeds the METABOX data length {data.Length}.";
                return false;
            }

            data.AsSpan((int)offset, length).CopyTo(destination);
            failure = null;
            return true;
        }

        if (_declaredBytes >= 0 && _primaryBlocks > 0 &&
            (offset < 0 || length < 0 || offset > _declaredBytes || length > _declaredBytes - offset))
        {
            failure = $"Range [{offset}, +{length}) exceeds the declared primary device span {_declaredBytes}.";
            return false;
        }

        return _source.TryRead(0, offset, length, destination, out failure);
    }

    private bool TryReadPrimary(long offset, int length, Span<byte> destination, out string? failure)
        => _source.TryRead(0, offset, length, destination, out failure);

    private ErofsParser? GetParser()
    {
        if (_parser is not null)
        {
            return _parser;
        }

        if (_parserFailed || _sb is not { } sb)
        {
            return null;
        }

        try
        {
            for (var index = 0; index < _source.StreamCount; index++)
            {
                _source.Streams[index].Seek(_source.GetBase(index), SeekOrigin.Begin);
            }

            _parser = _source.StreamCount > 1 && _source.StreamCount == sb.ExtraDevices + 1
                ? new ErofsParser(_source.Streams, _options.MaximumEntries, _options.MaximumPathCharacters, _ct)
                : new ErofsParser(_source.Primary, _options.MaximumEntries, _options.MaximumPathCharacters, _ct)
                {
                    MaximumOutputBytes = Math.Max(ErofsMaintenanceBinary.MaxMetadataComponentSize,
                        Math.Min(long.MaxValue, _options.MaximumVerifiedBytes)),
                };
            return _parser;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _parserFailed = true;
            _parserFailure = ex.Message;
            return null;
        }
    }

    private void AddPrimaryRange(long start, long length)
    {
        if (length <= 0)
        {
            return;
        }

        _primaryRanges.Add((start, checked(start + length)));
    }

    private void FinalizeStatisticsAndDump()
    {
        if (_geometry is null)
        {
            return;
        }

        var ranges = new List<(long Start, long End)>(_primaryRanges);
        ranges.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        var merged = new List<(long Start, long End)>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = (last.Start, Math.Max(last.End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }

        long referencedBytes = 0;
        long referencedBlocks = 0;
        foreach (var (start, end) in merged)
        {
            referencedBytes += end - start;
            if (_blockSize > 0)
            {
                var firstBlock = start / _blockSize;
                var lastBlock = (end - 1) / _blockSize;
                referencedBlocks += lastBlock - firstBlock + 1;
            }
        }

        _blockUsage = new ErofsDumpBlockUsage
        {
            TotalBlocks = _primaryBlocks,
            MetadataBaseBlock = _geometry.MetaBlockAddress,
            ReferencedDataBlocks = referencedBlocks,
            ReferencedDataBytes = referencedBytes,
        };

        var algorithms = new List<ErofsAlgorithmStatistics>();
        foreach (var pair in _algorithmStats.OrderBy(pair => pair.Key))
        {
            algorithms.Add(new ErofsAlgorithmStatistics
            {
                Algorithm = pair.Key,
                InodeCount = pair.Value.Inodes.Count,
                PclusterCount = pair.Value.PclusterCount,
                LogicalBytes = pair.Value.LogicalBytes,
                StoredBytes = pair.Value.StoredBytes,
            });
        }

        _compressionStatistics = new ErofsCompressionStatistics
        {
            InodeCount = _statInodeCount,
            DirectoryCount = _statDirectoryCount,
            FileCount = _statFileCount,
            SymlinkCount = _statSymlinkCount,
            SpecialFileCount = _statSpecialFileCount,
            FlatInodeCount = _statFlatInodeCount,
            InlineInodeCount = _statInlineInodeCount,
            CompressedInodeCount = _statCompressedInodeCount,
            CompactIndexInodeCount = _statCompactIndexInodeCount,
            ChunkInodeCount = _statChunkInodeCount,
            LogicalDataBytes = _statLogicalDataBytes,
            StoredDataBytes = _statStoredDataBytes,
            CompressionRatio = _statStoredDataBytes == 0 ? 0 : (double)_statLogicalDataBytes / _statStoredDataBytes,
            PclusterCount = _statPclusterCount,
            PlainPclusterCount = _statPlainPclusterCount,
            CompressedPclusterCount = _statCompressedPclusterCount,
            ZeroExtentCount = _statZeroExtentCount,
            FragmentExtentCount = _statFragmentExtentCount,
            TailPackedPclusterCount = _statTailPackedPclusterCount,
            PartialReferenceCount = _statPartialReferenceCount,
            ChunkCount = _statChunkCount,
            ChunkHoleCount = _statChunkHoleCount,
            XattrEntryCount = _statXattrEntryCount,
            SharedXattrEntryCount = _statSharedXattrEntryCount,
            Algorithms = algorithms,
        };

        if (!_collectDump)
        {
            return;
        }

        var sb = _sb!;
        _metadataDump = new ErofsDumpMetadata
        {
            Checksum = sb.Checksum,
            HasSuperblockChecksum = sb.HasCompatChecksum,
            CompressionConfigurationBitmap = sb.AvailableComprAlgs,
            DeviceSlotOffset = sb.DevtSlotoff,
            PackedNid = sb.PackedNid,
            PackedInode = _packedInodeDump,
            MetaboxNid = sb.MetaBoxNid,
            MetaboxInode = _metaboxInodeDump,
            MetaboxDataLength = _metaboxDataLength,
            XattrPrefixCount = sb.XattrPrefixCount,
            XattrPrefixStart = sb.XattrPrefixStart,
            XattrPrefixes = _prefixRecords,
            SharedXattrBlockAddress = sb.XattrBlkAddr,
            SharedXattrByteOffset = (long)sb.XattrBlkAddr * _blockSize,
            SharedXattrReferenceCount = _sharedXattrReferenceCount,
            SharedXattrUsedBytes = _sharedXattrUsedBytes,
        };
    }
}

internal sealed class ErofsAnalysis
{
    internal ErofsAnalysis(ErofsCheckReport report, ErofsDumpReport? dump, IReadOnlyList<ErofsRepairEdit> repairEdits,
        IReadOnlyList<ErofsTreeEntry> treeEntries, IReadOnlyList<ErofsPayloadCandidate> payloadCandidates, bool stopped)
    {
        Report = report;
        Dump = dump;
        RepairEdits = repairEdits;
        TreeEntries = treeEntries;
        PayloadCandidates = payloadCandidates;
        Stopped = stopped;
    }

    internal ErofsCheckReport Report { get; }

    internal ErofsDumpReport? Dump { get; }

    internal IReadOnlyList<ErofsRepairEdit> RepairEdits { get; }

    internal IReadOnlyList<ErofsTreeEntry> TreeEntries { get; }

    internal IReadOnlyList<ErofsPayloadCandidate> PayloadCandidates { get; }

    internal bool Stopped { get; }
}

internal sealed class ErofsTreeEntry
{
    internal required string Path { get; init; }
    internal required ulong Nid { get; init; }
    internal required ErofsEntryKind Kind { get; init; }
    internal required ulong Size { get; init; }
}

internal sealed class ErofsPayloadCandidate
{
    internal required string Path { get; init; }
    internal required ulong Nid { get; init; }
    internal required ulong Size { get; init; }
    internal required bool RequiresExtraDevice { get; init; }
}

internal sealed class ErofsAlgorithmAccumulator
{
    internal HashSet<ulong> Inodes { get; } = [];
    internal long PclusterCount { get; set; }
    internal long LogicalBytes { get; set; }
    internal long StoredBytes { get; set; }
}