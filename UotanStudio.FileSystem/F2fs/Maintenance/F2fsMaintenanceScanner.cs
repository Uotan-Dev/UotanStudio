using System.Buffers.Binary;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed partial class F2fsMaintenanceScanner
{
    internal const int MaxDirectoryBytes = 128 * 1024 * 1024;

    private const int NodeFooterOffset = 4072;

    private const int InodeNidArrayOffset = 360 + 923 * 4;

    private const uint ReservedNodeCount = 3;

    private const uint NoBlock = 0;

    private const uint NewBlock = uint.MaxValue;

    private const uint CompressedBlock = uint.MaxValue - 1;

    private readonly F2fsMaintenanceVolume _volume;

    private readonly F2fsIssueCollector _issues;

    private readonly bool _repair;

    private readonly CancellationToken _cancellationToken;

    private readonly F2fsScanModel _model = new();

    private readonly HashSet<uint> _stack = [];

    private readonly HashSet<uint> _attempted = [];

    private readonly uint _feature;

    private readonly uint _checksumSeed;

    private readonly uint _rootIno;

    private readonly bool _hasQuotaFeature;

    private int _depth;

    private F2fsMaintenanceScanner(F2fsMaintenanceVolume volume, F2fsIssueCollector issues, bool repair,
        CancellationToken cancellationToken)
    {
        _volume = volume;
        _issues = issues;
        _repair = repair;
        _cancellationToken = cancellationToken;
        var sb = volume.Geometry!.Superblock;
        _feature = sb.Feature;
        _rootIno = sb.RootIno;
        _hasQuotaFeature = (_feature & 0x0080) != 0;
        _checksumSeed = (_feature & 0x0020) != 0
            ? F2fsPlannerChecksum.Crc32(0xFFFFFFFFu, sb.Uuid)
            : 0u;
    }

    internal static F2fsScanModel Scan(F2fsMaintenanceVolume volume, F2fsIssueCollector issues, bool repair,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(issues);
        var scanner = new F2fsMaintenanceScanner(volume, issues, repair, cancellationToken);
        return scanner.Run();
    }

    private F2fsScanModel Run()
    {
        var geometry = _volume.Geometry!;
        var sb = geometry.Superblock;
        var rootResult = VisitInode(sb.RootIno, string.Empty, sb.RootIno, isRoot: true, isQuota: false);
        if (rootResult == F2fsInodeVisitResult.Failed)
        {
            Report(F2fsMaintenanceArea.Tree, "RootInodeUnreadable", F2fsMaintenanceSeverity.Error,
                $"Root inode {sb.RootIno} could not be read.", inode: sb.RootIno);
        }

        if (_hasQuotaFeature)
        {
            for (var qtype = 0; qtype < sb.QuotaInodeNumbers.Length; qtype++)
            {
                var ino = sb.QuotaInodeNumbers[qtype];
                if (ino == 0)
                {
                    continue;
                }

                if (_model.Inodes.ContainsKey(ino))
                {
                    Report(F2fsMaintenanceArea.Quota, "QuotaInodeShared", F2fsMaintenanceSeverity.Error,
                        $"Quota inode {ino} is already used by another inode.", inode: ino);
                    continue;
                }

                var result = VisitInode(ino, $"[quota:{qtype}]", 0, isRoot: false, isQuota: true);
                if (result == F2fsInodeVisitResult.Failed)
                {
                    Report(F2fsMaintenanceArea.Quota, "QuotaInodeUnreadable", F2fsMaintenanceSeverity.Error,
                        $"Quota inode {ino} could not be read.", inode: ino);
                }
            }
        }

        ValidateLinks();
        ValidateQuotaFiles();
        ScanNatEntries();
        ValidateSitAgainstModel();
        ValidateSsaAgainstModel();
        ValidateCheckpointCounters();
        return _model;
    }

    private F2fsIssueBuilder Report(F2fsMaintenanceArea area, string code, F2fsMaintenanceSeverity severity,
        string message, string? path = null, uint? inode = null, uint? block = null, uint? segment = null,
        bool repairable = false, string? repairAction = null)
    {
        var item = _issues.Add(area, code, severity, message, path, inode, block, segment);
        if (_repair && repairable)
        {
            item.Repaired = true;
            item.RepairAction = repairAction ?? "repaired";
        }

        return item;
    }

    private bool IsMainBlock(uint address)
        => address >= _volume.MainBlockAddress && address < _volume.EndMainBlock
           && address < _volume.Geometry!.Superblock.BlockCount;

    private void ValidateSitMark(uint address, string? path, uint? inode)
    {
        if (!IsMainBlock(address))
        {
            return;
        }

        var main = _volume.MainBlockAddress;
        var blocksPerSegment = _volume.BlocksPerSegment;
        var relative = address - main;
        var segno = relative / blocksPerSegment;
        var offset = (int)(relative % blocksPerSegment);
        if (segno >= _volume.Segments.Length)
        {
            return;
        }

        var segment = _volume.Segments[segno];
        if (!segment.IsValidBlock(offset))
        {
            Report(F2fsMaintenanceArea.Sit, "SitBlockNotMarkedValid", F2fsMaintenanceSeverity.Error,
                $"Block {address} is referenced by live metadata but is not marked valid in segment {segno}.",
                path, inode, address, segno, repairable: true, repairAction: "rebuilt segment information table");
        }
    }

    private F2fsInodePatch PatchFor(uint ino) => _model.GetOrAddPatch(ino);

    private bool ValidateInodeChecksum(uint ino, byte[] page, string? path)
    {
        if ((_feature & 0x0020) == 0)
        {
            return true;
        }

        var stored = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(368));
        var computed = F2fsPlannerChecksum.InodeChecksum(_checksumSeed, page);
        if (stored == computed)
        {
            return true;
        }

        Report(F2fsMaintenanceArea.Inode, "InodeChecksumMismatch", F2fsMaintenanceSeverity.Error,
            $"Inode checksum mismatch for inode {ino}: stored=0x{stored:X8}, computed=0x{computed:X8}.",
            path, ino, repairable: true, repairAction: "recomputed inode checksum");
        if (_repair)
        {
            PatchFor(ino).WriteBytes(368, page.AsSpan(368, 4).ToArray());
        }

        return false;
    }

    internal F2fsInodeVisitResult VisitInode(uint ino, string path, uint parentIno, bool isRoot, bool isQuota)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_stack.Contains(ino))
        {
            return F2fsInodeVisitResult.Cycle;
        }

        if (_model.Inodes.TryGetValue(ino, out var existing))
        {
            return existing.Kind == F2fsParser.F2fsEntryKind.Directory
                ? F2fsInodeVisitResult.AlreadyVisited
                : F2fsInodeVisitResult.AlreadyVisited;
        }

        if (_attempted.Contains(ino))
        {
            return F2fsInodeVisitResult.Failed;
        }

        _attempted.Add(ino);
        if (_depth > 512)
        {
            Report(F2fsMaintenanceArea.Tree, "TreeDepthExceeded", F2fsMaintenanceSeverity.Error,
                $"Directory tree depth exceeds 512 at inode {ino}.", path, ino);
            return F2fsInodeVisitResult.Failed;
        }

        if (ino < ReservedNodeCount || ino >= _volume.MaxNid)
        {
            Report(F2fsMaintenanceArea.Inode, "InodeNumberInvalid", F2fsMaintenanceSeverity.Error,
                $"Inode number {ino} is outside the addressable node range.", path, ino);
            return F2fsInodeVisitResult.Failed;
        }

        if (!_volume.TryReadNatEntry(ino, out var nat))
        {
            Report(F2fsMaintenanceArea.Nat, "InodeNatEntryMissing", F2fsMaintenanceSeverity.Error,
                $"NAT entry for inode {ino} is outside the node address table.", path, ino);
            return F2fsInodeVisitResult.Failed;
        }

        if (!IsMainBlock(nat.BlockAddress))
        {
            Report(F2fsMaintenanceArea.Nat, "InodeBlockOutOfRange", F2fsMaintenanceSeverity.Error,
                $"NAT entry for inode {ino} points to out-of-range block {nat.BlockAddress}.", path, ino, nat.BlockAddress);
            return F2fsInodeVisitResult.Failed;
        }

        if (_model.Blocks.ContainsKey(nat.BlockAddress))
        {
            Report(F2fsMaintenanceArea.Inode, "InodeBlockCrossLinked", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} block {nat.BlockAddress} is already referenced by another structure.",
                path, ino, nat.BlockAddress);
            return F2fsInodeVisitResult.Failed;
        }

        if (nat.Ino != ino)
        {
            Report(F2fsMaintenanceArea.Nat, "NatInoMismatch", F2fsMaintenanceSeverity.Error,
                $"NAT entry for inode {ino} records inode {nat.Ino}.", path, ino, nat.BlockAddress,
                repairable: true, repairAction: "rebuilt node address table");
        }

        if (nat.Version != 0)
        {
            Report(F2fsMaintenanceArea.Nat, "NatVersionNonZero", F2fsMaintenanceSeverity.Warning,
                $"NAT entry for inode {ino} has version {nat.Version}.", path, ino, nat.BlockAddress);
        }

        ValidateSitMark(nat.BlockAddress, path, ino);

        var page = _volume.ReadBlockBytes(nat.BlockAddress);
        var footerNid = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(NodeFooterOffset));
        var footerIno = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(NodeFooterOffset + 4));
        if (footerNid != ino || footerIno != ino)
        {
            Report(F2fsMaintenanceArea.Inode, "InodeFooterMismatch", F2fsMaintenanceSeverity.Error,
                $"Inode node {ino} footer records nid={footerNid}, ino={footerIno}.", path, ino,
                nat.BlockAddress, repairable: true, repairAction: "rewrote inode footer");
            if (_repair)
            {
                var patch = PatchFor(ino);
                patch.WriteUInt32(NodeFooterOffset, ino);
                patch.WriteUInt32(NodeFooterOffset + 4, ino);
            }
        }

        F2fsInode inode;
        try
        {
            inode = F2fsInode.FromBytes(page, (_feature & 0x0040) != 0);
        }
        catch (Exception ex) when (ex is FormatException or FileSystemException)
        {
            Report(F2fsMaintenanceArea.Inode, "InodeInvalid", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} cannot be parsed: {ex.Message}", path, ino, nat.BlockAddress);
            return F2fsInodeVisitResult.Failed;
        }

        if ((inode.Mode & 0xF000) == 0)
        {
            Report(F2fsMaintenanceArea.Inode, "InodeModeInvalid", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} has no file type bits in mode 0x{inode.Mode:X4}.", path, ino, nat.BlockAddress);
        }

        var kind = ClassifyKind(inode);
        var symlinkTarget = (string?)null;
        var live = new F2fsLiveInode
        {
            Ino = ino,
            Path = path,
            ParentInode = parentIno,
            IsRoot = isRoot,
            IsQuota = isQuota,
            QuotaType = isQuota ? FindQuotaType(ino) : -1,
            Inode = inode,
            BlockAddress = nat.BlockAddress,
            NatVersion = nat.Version,
            Kind = kind,
        };
        _model.Inodes[ino] = live;
        _model.Nodes[ino] = new F2fsLiveNode
        {
            Nid = ino,
            BlockAddress = nat.BlockAddress,
            Role = F2fsNodeRole.Inode,
            OwnerInode = ino,
            NatVersion = nat.Version,
        };
        _model.Blocks[nat.BlockAddress] = new F2fsLiveBlockUse
        {
            BlockAddress = nat.BlockAddress,
            SummaryNid = ino,
            SummaryVersion = nat.Version,
            SummaryOfs = 0,
            IsNode = true,
            OwnerInode = ino,
        };
        ValidateInodeChecksum(ino, page, path);

        if (inode.HasInlineDentry && !inode.IsDirectory)
        {
            Report(F2fsMaintenanceArea.Inode, "InlineDentryOnNonDirectory", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} marks an inline dentry on a non-directory.", path, ino, nat.BlockAddress,
                repairable: true, repairAction: "cleared inline dentry flag");
            if (_repair)
            {
                PatchFor(ino).WriteByte(3, (byte)(inode.Inline & ~F2fsInode.InlineDentryFlag));
            }
        }

        var logicalData = PrepareLogicalData(live, page, inode, path);
        live.LogicalData = logicalData;

        if (inode.HasInlineData && inode.IsDirectory && inode.HasInlineDentry)
        {
            Report(F2fsMaintenanceArea.Inode, "InlineDataAndDentryConflict", F2fsMaintenanceSeverity.Warning,
                $"Inode {ino} marks both inline data and inline dentry.", path, ino, nat.BlockAddress);
        }

        if (inode.HasInlineData && inode.Size > (ulong)inode.MaxInlineData && !inode.HasInlineDentry)
        {
            Report(F2fsMaintenanceArea.Inode, "InlineDataExceedsCapacity", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} inline size {inode.Size} exceeds inline capacity {inode.MaxInlineData}.", path, ino,
                nat.BlockAddress);
        }

        ValidateExtent(live, inode, path);

        live.AddressCapacity = ComputeAddressCapacity(inode);
        var logicalBlocks = inode.Size == 0 ? 0UL : (inode.Size + 4095UL) / 4096UL;
        if (!inode.HasInlineData && logicalBlocks > (ulong)live.AddressCapacity)
        {
            Report(F2fsMaintenanceArea.Inode, "InodeSizeExceedsMapping", F2fsMaintenanceSeverity.Error,
                $"Inode {ino} size {inode.Size} needs {logicalBlocks} blocks but its mapping addresses at most {live.AddressCapacity}.",
                path, ino, nat.BlockAddress);
        }

        if (!inode.HasInlineData && !inode.IsCompressed)
        {
            live.ExtentTracker = new F2fsExtentTracker();
        }

        _stack.Add(ino);
        _depth++;
        try
        {
            ReadAndValidateXattrs(live, page, inode, path);
            TraverseInodeMapping(live, page, inode, path);
            if (isRoot)
            {
                _model.Tree.Add(new F2fsTreeRecord
                {
                    Path = ".",
                    Inode = ino,
                    ParentInode = ino,
                    Name = ".",
                    Kind = F2fsParser.F2fsEntryKind.Directory,
                });
            }

            if (inode.IsDirectory)
            {
                ScanDirectory(live, page, inode, path);
            }
            else if (inode.IsSymlink)
            {
                symlinkTarget = ReadSymlinkTarget(live, page, inode, path);
                live.SymlinkTarget = symlinkTarget;
            }
            else if (isQuota)
            {
                ReadQuotaFile(live);
            }
        }
        finally
        {
            _depth--;
            _stack.Remove(ino);
        }

        if (live.ExtentTracker is not null)
        {
            live.ExtentTracker.Complete();
            if ((inode.Extent.Len != 0 && !live.HasValidExtent) && !live.ExtentIssueRecorded)
            {
                Report(F2fsMaintenanceArea.Extent, "ExtentInvalid", F2fsMaintenanceSeverity.Error,
                    $"Inode {ino} extent is inconsistent with its block mapping.", path, ino, nat.BlockAddress,
                    repairable: _repair, repairAction: "recomputed inode extent");
            }

            if (_repair && inode.Extent.Len != 0 && !live.HasValidExtent)
            {
                ApplyExtentPatch(live, inode);
            }
        }
        else if (_repair && inode.Extent.Len != 0 && !live.HasValidExtent)
        {
            PatchFor(ino).WriteBytes(348, new byte[12]);
        }

        return F2fsInodeVisitResult.Visited;
    }

    private int FindQuotaType(uint ino)
    {
        var numbers = _volume.Geometry!.Superblock.QuotaInodeNumbers;
        for (var i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] == ino)
            {
                return i;
            }
        }

        return -1;
    }

    private static F2fsParser.F2fsEntryKind ClassifyKind(F2fsInode inode)
    {
        var type = inode.Mode & 0xF000;
        return type switch
        {
            0x4000 => F2fsParser.F2fsEntryKind.Directory,
            0xA000 => F2fsParser.F2fsEntryKind.Symlink,
            _ => F2fsParser.F2fsEntryKind.File,
        };
    }

    private List<uint>? PrepareLogicalData(F2fsLiveInode live, byte[] page, F2fsInode inode, string path)
    {
        int blocks;
        if (inode.IsDirectory)
        {
            if (inode.HasInlineDentry)
            {
                return null;
            }

            if (inode.Size > (ulong)MaxDirectoryBytes)
            {
                Report(F2fsMaintenanceArea.Dentry, "DirectoryTooLarge", F2fsMaintenanceSeverity.Error,
                    $"Directory inode {live.Ino} has size {inode.Size}, above the {MaxDirectoryBytes}-byte maintenance limit.",
                    path, live.Ino, live.BlockAddress);
                return null;
            }

            blocks = (int)((inode.Size + 4095UL) / 4096UL);
        }
        else if (inode.IsSymlink)
        {
            blocks = inode.Size > 4096 ? 2 : 1;
        }
        else if (live.IsQuota)
        {
            if (inode.Size > (ulong)F2fsMaintenanceConstants.MaxQuotaFileBytes)
            {
                Report(F2fsMaintenanceArea.Quota, "QuotaFileTooLarge", F2fsMaintenanceSeverity.Error,
                    $"Quota inode {live.Ino} size {inode.Size} exceeds the maintenance limit.", path, live.Ino, live.BlockAddress);
                return null;
            }

            blocks = (int)((inode.Size + 4095UL) / 4096UL);
        }
        else
        {
            return null;
        }

        if (blocks <= 0)
        {
            return [];
        }

        var list = new List<uint>(blocks);
        for (var i = 0; i < blocks; i++)
        {
            list.Add(0);
        }

        return list;
    }

    private static int ComputeAddressCapacity(F2fsInode inode)
    {
        var addressCount = Math.Max(0, inode.AddressCount);
        var perNode = Math.Max(0, inode.DataAddressesPerNode);
        var perIndirect = (long)F2fsNode.AddrsPerBlock * perNode;
        var capacity = addressCount + 2L * perNode + 2L * perIndirect
            + perIndirect * F2fsNode.AddrsPerBlock;
        return capacity > int.MaxValue ? int.MaxValue : (int)capacity;
    }

    private void ValidateExtent(F2fsLiveInode live, F2fsInode inode, string path)
    {
        var extent = inode.Extent;
        if (extent.Len == 0)
        {
            return;
        }

        var logicalBlocks = inode.Size == 0 ? 0UL : (inode.Size + 4095UL) / 4096UL;
        var outOfRange = (ulong)extent.Fofs + extent.Len > logicalBlocks
            || extent.Blk < _volume.MainBlockAddress
            || (ulong)extent.Blk + extent.Len > _volume.EndMainBlock;
        if (inode.HasInlineData || inode.IsCompressed)
        {
            Report(F2fsMaintenanceArea.Extent, "ExtentOnInlineOrCompressedInode", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} carries extent fields on an inline or compressed inode.", path, live.Ino,
                live.BlockAddress, repairable: _repair, repairAction: "cleared inode extent");
            live.ExtentIssueRecorded = true;
            return;
        }

        if (outOfRange)
        {
            Report(F2fsMaintenanceArea.Extent, "ExtentOutOfRange", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} extent fofs={extent.Fofs} blk={extent.Blk} len={extent.Len} is out of range.", path,
                live.Ino, live.BlockAddress, repairable: _repair, repairAction: "recomputed inode extent");
            live.ExtentIssueRecorded = true;
            return;
        }

        live.HasValidExtent = true;
        live.ValidExtent = extent;
    }

    private void ApplyExtentPatch(F2fsLiveInode live, F2fsInode inode)
    {
        var tracker = live.ExtentTracker;
        if (tracker is null)
        {
            return;
        }

        F2fsExtent computed;
        if (tracker.BestLength > 0)
        {
            computed = new F2fsExtent { Fofs = tracker.BestFirstLogical, Blk = tracker.BestBlockAddress, Len = tracker.BestLength };
        }
        else
        {
            computed = new F2fsExtent { Fofs = 0, Blk = 0, Len = 0 };
        }

        var bytes = new byte[12];
        computed.WriteTo(bytes);
        PatchFor(live.Ino).WriteBytes(348, bytes);
        live.HasValidExtent = computed.Len != 0;
        live.ValidExtent = computed;
    }

    private NodeHandle? LoadNode(uint nid, F2fsNodeRole role, F2fsLiveInode owner, string path)
    {
        if (nid < ReservedNodeCount || nid >= _volume.MaxNid)
        {
            Report(F2fsMaintenanceArea.Inode, "NodeReferenceInvalid", F2fsMaintenanceSeverity.Error,
                $"Node reference {nid} in inode {owner.Ino} is outside the addressable node range.", path, owner.Ino);
            return null;
        }

        if (_model.Nodes.ContainsKey(nid) || _model.Inodes.ContainsKey(nid))
        {
            Report(F2fsMaintenanceArea.Inode, "NodeReferenceDuplicate", F2fsMaintenanceSeverity.Error,
                $"Node id {nid} is referenced more than once.", path, owner.Ino);
            return null;
        }

        if (!_volume.TryReadNatEntry(nid, out var nat))
        {
            Report(F2fsMaintenanceArea.Nat, "NodeNatEntryMissing", F2fsMaintenanceSeverity.Error,
                $"NAT entry for node {nid} is missing.", path, owner.Ino);
            return null;
        }

        if (!IsMainBlock(nat.BlockAddress))
        {
            Report(F2fsMaintenanceArea.Nat, "NodeBlockOutOfRange", F2fsMaintenanceSeverity.Error,
                $"NAT entry for node {nid} points to out-of-range block {nat.BlockAddress}.", path, owner.Ino,
                nat.BlockAddress);
            return null;
        }

        if (_model.Blocks.ContainsKey(nat.BlockAddress))
        {
            Report(F2fsMaintenanceArea.Inode, "BlockCrossLinked", F2fsMaintenanceSeverity.Error,
                $"Node {nid} block {nat.BlockAddress} is already referenced by another structure.", path, owner.Ino,
                nat.BlockAddress);
            return null;
        }

        if (nat.Ino != owner.Ino)
        {
            Report(F2fsMaintenanceArea.Nat, "NatInoMismatch", F2fsMaintenanceSeverity.Error,
                $"NAT entry for node {nid} records inode {nat.Ino} instead of {owner.Ino}.", path, owner.Ino,
                nat.BlockAddress, repairable: true, repairAction: "rebuilt node address table");
        }

        ValidateSitMark(nat.BlockAddress, path, owner.Ino);
        var page = _volume.ReadBlockBytes(nat.BlockAddress);
        var footerNid = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(NodeFooterOffset));
        var footerIno = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(NodeFooterOffset + 4));
        var dirty = false;
        if (footerNid != nid || footerIno != owner.Ino)
        {
            Report(F2fsMaintenanceArea.Inode, "NodeFooterMismatch", F2fsMaintenanceSeverity.Error,
                $"Node {nid} footer records nid={footerNid}, ino={footerIno}; expected nid={nid}, ino={owner.Ino}.",
                path, owner.Ino, nat.BlockAddress, repairable: _repair, repairAction: "rewrote node footer");
            if (_repair)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(NodeFooterOffset), nid);
                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(NodeFooterOffset + 4), owner.Ino);
                dirty = true;
            }
        }

        var handle = new NodeHandle(page, nat, dirty);
        _model.Nodes[nid] = new F2fsLiveNode
        {
            Nid = nid,
            BlockAddress = nat.BlockAddress,
            Role = role,
            OwnerInode = owner.Ino,
            NatVersion = nat.Version,
        };
        _model.Blocks[nat.BlockAddress] = new F2fsLiveBlockUse
        {
            BlockAddress = nat.BlockAddress,
            SummaryNid = nid,
            SummaryVersion = nat.Version,
            SummaryOfs = 0,
            IsNode = true,
            OwnerInode = owner.Ino,
        };
        return handle;
    }

    private void WriteNodeIfDirty(NodeHandle? handle)
    {
        if (_repair && handle is { Dirty: true })
        {
            _volume.WriteBlock(handle.Nat.BlockAddress, handle.Page);
            handle.Dirty = false;
        }
    }

    private void TraverseInodeMapping(F2fsLiveInode live, byte[] page, F2fsInode inode, string path)
    {
        if (inode.HasInlineData || inode.HasInlineDentry)
        {
            return;
        }

        var extraWords = Math.Max(0, inode.ExtraIsizeWords);
        var addressCount = Math.Max(0, inode.AddressCount);
        var addressBase = 360 + extraWords * 4;
        var addressesPerNode = Math.Max(0, inode.DataAddressesPerNode);
        var patch = PatchFor(live.Ino);
        for (var i = 0; i < addressCount; i++)
        {
            ProcessDataSlot(live, inode, page, patch, isInodePage: true, slotOffset: addressBase + i * 4, slotIndex: i,
                ownerNodeNid: live.Ino, ownerVersion: live.NatVersion, logical: (uint)i, path);
        }

        var directBase = (uint)addressCount;
        for (var nidIndex = 0; nidIndex < 2; nidIndex++)
        {
            var nid = inode.Nid.Length > nidIndex ? inode.Nid[nidIndex] : 0;
            var slotOffset = InodeNidArrayOffset + nidIndex * 4;
            if (nid == 0)
            {
                live.ExtentTracker?.Complete();
                continue;
            }

            if (!ProcessDirectNode(live, inode, nid, directBase, addressesPerNode, path))
            {
                live.ExtentTracker?.Complete();
                if (_repair)
                {
                    page.AsSpan(slotOffset, 4).Clear();
                    patch.WriteUInt32(slotOffset, 0);
                }
            }

            directBase = checked(directBase + (uint)addressesPerNode);
        }

        var indirectBase = directBase;
        var indirectSpan = checked((uint)addressesPerNode * F2fsNode.AddrsPerBlock);
        for (var nidIndex = 2; nidIndex < 4; nidIndex++)
        {
            var nid = inode.Nid.Length > nidIndex ? inode.Nid[nidIndex] : 0;
            var slotOffset = InodeNidArrayOffset + nidIndex * 4;
            if (nid != 0)
            {
                if (!ProcessIndirectNode(live, inode, nid, indirectBase, addressesPerNode, path))
                {
                    live.ExtentTracker?.Complete();
                    if (_repair)
                    {
                        page.AsSpan(slotOffset, 4).Clear();
                        patch.WriteUInt32(slotOffset, 0);
                    }
                }
            }
            else
            {
                live.ExtentTracker?.Complete();
            }

            indirectBase = checked(indirectBase + indirectSpan);
        }

        var doubleBase = indirectBase;
        var doubleNid = inode.Nid.Length > 4 ? inode.Nid[4] : 0;
        if (doubleNid != 0)
        {
            if (!ProcessDoubleIndirectNode(live, inode, doubleNid, doubleBase, addressesPerNode, path))
            {
                live.ExtentTracker?.Complete();
                if (_repair)
                {
                    page.AsSpan(InodeNidArrayOffset + 16, 4).Clear();
                    patch.WriteUInt32(InodeNidArrayOffset + 16, 0);
                }
            }
        }
    }

    private bool ProcessDirectNode(F2fsLiveInode live, F2fsInode inode, uint nid, uint logicalBase,
        int addressesPerNode, string path)
    {
        var handle = LoadNode(nid, F2fsNodeRole.Direct, live, path);
        if (handle is null)
        {
            return false;
        }

        for (var i = 0; i < addressesPerNode; i++)
        {
            ProcessDataSlot(live, inode, handle.Page, patch: null, isInodePage: false, slotOffset: i * 4, slotIndex: i,
                ownerNodeNid: nid, ownerVersion: handle.Nat.Version, logical: checked(logicalBase + (uint)i), path,
                handle);
        }

        WriteNodeIfDirty(handle);
        return true;
    }

    private bool ProcessIndirectNode(F2fsLiveInode live, F2fsInode inode, uint nid, uint logicalBase,
        int addressesPerNode, string path)
    {
        var handle = LoadNode(nid, F2fsNodeRole.Indirect, live, path);
        if (handle is null)
        {
            return false;
        }

        var span = checked((uint)addressesPerNode * F2fsNode.AddrsPerBlock);
        for (var i = 0; i < F2fsNode.AddrsPerBlock; i++)
        {
            var childNid = BinaryPrimitives.ReadUInt32LittleEndian(handle.Page.AsSpan(i * 4));
            if (childNid == 0)
            {
                live.ExtentTracker?.Complete();
                continue;
            }

            if (!ProcessDirectNode(live, inode, childNid, checked(logicalBase + (uint)i * (uint)addressesPerNode),
                    addressesPerNode, path))
            {
                live.ExtentTracker?.Complete();
                if (_repair)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(handle.Page.AsSpan(i * 4), 0);
                    handle.Dirty = true;
                }
            }
        }

        WriteNodeIfDirty(handle);
        return true;
    }

    private bool ProcessDoubleIndirectNode(F2fsLiveInode live, F2fsInode inode, uint nid, uint logicalBase,
        int addressesPerNode, string path)
    {
        var handle = LoadNode(nid, F2fsNodeRole.DoubleIndirect, live, path);
        if (handle is null)
        {
            return false;
        }

        var indirectSpan = checked((uint)addressesPerNode * F2fsNode.AddrsPerBlock);
        for (var i = 0; i < F2fsNode.AddrsPerBlock; i++)
        {
            var childNid = BinaryPrimitives.ReadUInt32LittleEndian(handle.Page.AsSpan(i * 4));
            if (childNid == 0)
            {
                live.ExtentTracker?.Complete();
                continue;
            }

            if (!ProcessIndirectNode(live, inode, childNid, checked(logicalBase + (uint)i * indirectSpan),
                    addressesPerNode, path))
            {
                live.ExtentTracker?.Complete();
                if (_repair)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(handle.Page.AsSpan(i * 4), 0);
                    handle.Dirty = true;
                }
            }
        }

        WriteNodeIfDirty(handle);
        return true;
    }

    private void ProcessDataSlot(F2fsLiveInode live, F2fsInode inode, byte[] page, F2fsInodePatch? patch,
        bool isInodePage, int slotOffset, int slotIndex, uint ownerNodeNid, byte ownerVersion, uint logical,
        string path, NodeHandle? node = null)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var address = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(slotOffset));
        if (live.LogicalData is { } logicalData && logical < (uint)logicalData.Count)
        {
            logicalData[(int)logical] = 0;
        }

        if (address is NoBlock or NewBlock or CompressedBlock)
        {
            live.ExtentTracker?.Add(logical, address);
            return;
        }

        if (!IsMainBlock(address))
        {
            Report(F2fsMaintenanceArea.Inode, "DataBlockOutOfRange", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} logical block {logical} references out-of-range block {address}.", path, live.Ino,
                address, repairable: _repair, repairAction: "cleared invalid block address");
            live.ExtentTracker?.Add(logical, 0);
            if (_repair)
            {
                page.AsSpan(slotOffset, 4).Clear();
                if (isInodePage)
                {
                    patch?.WriteUInt32(slotOffset, 0);
                }
                else if (node is not null)
                {
                    node.Dirty = true;
                }
            }

            return;
        }

        if (live.HasValidExtent && logical >= live.ValidExtent.Fofs
            && logical < live.ValidExtent.Fofs + live.ValidExtent.Len)
        {
            var expected = live.ValidExtent.Map(logical);
            if (expected != address && !live.ExtentIssueRecorded)
            {
                Report(F2fsMaintenanceArea.Extent, "ExtentMappingMismatch", F2fsMaintenanceSeverity.Error,
                    $"Inode {live.Ino} extent maps logical block {logical} to {expected} but the address slot holds {address}.",
                    path, live.Ino, address, repairable: _repair, repairAction: "recomputed inode extent");
                live.ExtentIssueRecorded = true;
                live.HasValidExtent = false;
            }
        }

        ValidateSitMark(address, path, live.Ino);
        if (_model.Blocks.ContainsKey(address))
        {
            Report(F2fsMaintenanceArea.Inode, "BlockCrossLinked", F2fsMaintenanceSeverity.Error,
                $"Block {address} referenced by inode {live.Ino} logical block {logical} is already in use.", path,
                live.Ino, address, repairable: _repair, repairAction: "cleared duplicate block address");
            live.ExtentTracker?.Add(logical, 0);
            if (_repair)
            {
                page.AsSpan(slotOffset, 4).Clear();
                if (isInodePage)
                {
                    patch?.WriteUInt32(slotOffset, 0);
                }
                else if (node is not null)
                {
                    node.Dirty = true;
                }
            }

            return;
        }

        _model.Blocks[address] = new F2fsLiveBlockUse
        {
            BlockAddress = address,
            SummaryNid = ownerNodeNid,
            SummaryVersion = ownerVersion,
            SummaryOfs = slotIndex,
            IsNode = false,
            OwnerInode = live.Ino,
        };
        if (live.LogicalData is { } data && logical < (uint)data.Count)
        {
            data[(int)logical] = address;
        }

        live.ExtentTracker?.Add(logical, address);
    }

    private sealed class NodeHandle
    {
        internal NodeHandle(byte[] page, F2fsMaintenanceNatEntry nat, bool dirty)
        {
            Page = page;
            Nat = nat;
            Dirty = dirty;
        }

        internal byte[] Page { get; }

        internal F2fsMaintenanceNatEntry Nat { get; }

        internal bool Dirty { get; set; }
    }
}