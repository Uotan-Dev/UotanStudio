using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal enum F2fsNodeRole
{
    Inode,
    Direct,
    Indirect,
    DoubleIndirect,
    Xattr,
}

internal enum F2fsInodeVisitResult
{
    Visited,
    AlreadyVisited,
    Failed,
    Cycle,
}

internal sealed class F2fsLiveNode
{
    public required uint Nid { get; init; }

    public required uint BlockAddress { get; init; }

    public required F2fsNodeRole Role { get; init; }

    public required uint OwnerInode { get; init; }

    public required byte NatVersion { get; init; }
}

internal sealed class F2fsLiveBlockUse
{
    public required uint BlockAddress { get; init; }

    public required uint SummaryNid { get; init; }

    public required byte SummaryVersion { get; init; }

    public required int SummaryOfs { get; init; }

    public required bool IsNode { get; init; }

    public required uint OwnerInode { get; init; }
}

internal sealed class F2fsExtentTracker
{
    public uint PreviousAddress { get; set; }

    public uint RunStartLogical { get; set; }

    public uint RunLength { get; set; }

    public uint BestFirstLogical { get; set; }

    public uint BestBlockAddress { get; set; }

    public uint BestLength { get; set; }

    public void Add(uint logicalBlock, uint address)
    {
        if (address != 0 && address != uint.MaxValue && address != uint.MaxValue - 1)
        {
            if (RunLength > 0 && address == PreviousAddress + 1)
            {
                RunLength++;
            }
            else
            {
                CompleteRun();
                RunStartLogical = logicalBlock;
                RunLength = 1;
            }

            PreviousAddress = address;
            return;
        }

        CompleteRun();
        PreviousAddress = address;
    }

    public void Complete()
    {
        CompleteRun();
    }

    private void CompleteRun()
    {
        if (RunLength > BestLength)
        {
            BestFirstLogical = RunStartLogical;
            BestBlockAddress = PreviousAddress - (RunLength - 1);
            BestLength = RunLength;
        }

        RunLength = 0;
    }
}

internal sealed class F2fsLiveInode
{
    public required uint Ino { get; init; }

    public string Path { get; set; } = string.Empty;

    public uint ParentInode { get; set; }

    public bool IsRoot { get; init; }

    public bool IsQuota { get; init; }

    public int QuotaType { get; init; } = -1;

    public required F2fsInode Inode { get; init; }

    public required uint BlockAddress { get; init; }

    public required byte NatVersion { get; init; }

    public required F2fsParser.F2fsEntryKind Kind { get; init; }

    public string? SymlinkTarget { get; set; }

    public Dictionary<string, byte[]> Xattrs { get; } = new(StringComparer.Ordinal);

    public List<uint>? LogicalData { get; set; }

    public int SubdirectoryCount { get; set; }

    public bool QuotaFileParsed { get; set; }

    public F2fsSloadQuotaFileInfo? QuotaInfo { get; set; }

    public bool QuotaFileValid { get; set; }

    public ulong QuotaSize { get; set; }

    public int AddressCapacity { get; set; }

    public bool HasValidExtent { get; set; }

    public F2fsExtentTracker? ExtentTracker { get; set; }

    public F2fsExtent ValidExtent { get; set; } = new();

    public bool ExtentIssueRecorded { get; set; }

    public bool InlineData { get; set; }
}

internal sealed class F2fsTreeRecord
{
    public required string Path { get; init; }

    public required uint Inode { get; init; }

    public required uint ParentInode { get; init; }

    public required string Name { get; init; }

    public required F2fsParser.F2fsEntryKind Kind { get; init; }
}

internal sealed class F2fsInodePatch
{
    private readonly List<(int Offset, byte[] Data)> _patches = [];

    public bool HasChanges => _patches.Count > 0;

    public void WriteBytes(int offset, byte[] data)
    {
        var copy = new byte[data.Length];
        data.CopyTo(copy, 0);
        _patches.Add((offset, copy));
    }

    public void WriteByte(int offset, byte value) => WriteBytes(offset, [value]);

    public void WriteUInt16(int offset, ushort value)
    {
        var bytes = new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        WriteBytes(offset, bytes);
    }

    public void WriteUInt32(int offset, uint value)
    {
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        WriteBytes(offset, bytes);
    }

    public void Apply(Span<byte> page)
    {
        foreach (var (offset, data) in _patches)
        {
            if (offset < 0 || offset > page.Length || data.Length > page.Length - offset)
            {
                continue;
            }

            data.CopyTo(page.Slice(offset, data.Length));
        }
    }
}

internal sealed class F2fsScanModel
{
    public Dictionary<uint, F2fsLiveInode> Inodes { get; } = [];

    public Dictionary<uint, F2fsLiveNode> Nodes { get; } = [];

    public Dictionary<uint, F2fsLiveBlockUse> Blocks { get; } = [];

    public Dictionary<uint, int> LinkReferences { get; } = [];

    public List<F2fsTreeRecord> Tree { get; } = [];

    public Dictionary<uint, F2fsInodePatch> InodePatches { get; } = [];

    public HashSet<uint> UnreachableInodes { get; } = [];

    public List<uint> OrphanInodes { get; } = [];

    public HashSet<uint> QuotaRebuildInodes { get; } = [];

    public int ValidBlockCount => Blocks.Count;

    public int ValidNodeCount => Blocks.Values.Count(static use => use.IsNode);

    public int ValidInodeCount => Inodes.Count;

    public ulong CompressedBlockExtra
    {
        get
        {
            var extra = 0UL;
            foreach (var inode in Inodes.Values)
            {
                if (!inode.IsQuota && inode.Inode.IsCompressed)
                {
                    extra += inode.Inode.CompressedBlocks;
                }
            }

            return extra;
        }
    }

    public uint MaxNidUsed
    {
        get
        {
            var max = 0u;
            foreach (var node in Nodes.Keys)
            {
                if (node > max)
                {
                    max = node;
                }
            }

            return max;
        }
    }

    public F2fsInodePatch GetOrAddPatch(uint ino)
    {
        if (!InodePatches.TryGetValue(ino, out var patch))
        {
            patch = new F2fsInodePatch();
            InodePatches[ino] = patch;
        }

        return patch;
    }
}