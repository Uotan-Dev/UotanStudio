using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// One 72-byte v2 quota dquot record with the usage and limit fields the post-load rebuild writes.
/// <para>一条 72 字节 v2 quota dquot 记录，携带装载后重建阶段写入的用量与限制字段。</para>
/// </summary>
internal sealed class F2fsSloadQuotaEntry
{
    public uint Id { get; set; }

    public ulong HardInodes { get; set; }

    public ulong SoftInodes { get; set; }

    public ulong CurInodes { get; set; }

    public ulong HardSpace { get; set; }

    public ulong SoftSpace { get; set; }

    public ulong CurSpace { get; set; }

    public ulong BTime { get; set; }

    public ulong ITime { get; set; }

    public F2fsSloadQuotaEntry Clone() => (F2fsSloadQuotaEntry)MemberwiseClone();

    public void CopyLimitsFrom(F2fsSloadQuotaEntry source)
    {
        HardInodes = source.HardInodes;
        SoftInodes = source.SoftInodes;
        HardSpace = source.HardSpace;
        SoftSpace = source.SoftSpace;
    }

    public bool IsZeroUsageAndLimits() => CurSpace == 0 && CurInodes == 0 && SoftSpace == 0 && SoftInodes == 0 && HardSpace == 0 && HardInodes == 0;
}

/// <summary>Parsed or built v2 quota file metadata plus its dquots keyed by identifier. <para>已解析或构建的 v2 quota 文件元数据，以及按标识符索引的 dquot。</para></summary>
internal sealed class F2fsSloadQuotaFileInfo
{
    public uint Blocks { get; set; }

    public uint FreeBlock { get; set; }

    public uint FreeEntry { get; set; }

    public Dictionary<uint, F2fsSloadQuotaEntry> Entries { get; } = [];
}

/// <summary>
/// Reads and builds Linux v2 quota files: 1024-byte blocks, four-level quota tree rooted at block 1, 72-byte dquot entries and the 16-byte data-block header.
/// <para>读取并构建 Linux v2 quota 文件：1024 字节块、根在块 1 的四层配额树、72 字节 dquot 条目与 16 字节数据块头。</para>
/// </summary>
internal static class F2fsSloadQuotaFile
{
    internal const int BlockSize = 1024;

    private const int TreeOffset = 1;

    private const int TreeDepth = 4;

    private const int EntrySize = 72;

    private const int DataHeaderSize = 16;

    private const int EntriesPerBlock = (BlockSize - DataHeaderSize) / EntrySize;

    private const uint GraceSeconds = 604800;

    internal static readonly uint[] Magics = [0xD9C01F11u, 0xD9C01927u, 0xD9C03F14u];

    /// <summary>Parses a v2 quota file; malformed headers, tree references or data blocks make the parse fail. <para>解析 v2 quota 文件；头部、树引用或数据块畸形时解析失败。</para></summary>
    internal static bool TryParse(ReadOnlySpan<byte> file, int qtype, out F2fsSloadQuotaFileInfo info)
    {
        info = new F2fsSloadQuotaFileInfo();
        if (file.Length < BlockSize * 2)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(file) != Magics[qtype] || BinaryPrimitives.ReadUInt32LittleEndian(file[4..]) != 1)
        {
            return false;
        }

        info.Blocks = BinaryPrimitives.ReadUInt32LittleEndian(file[20..]);
        info.FreeBlock = BinaryPrimitives.ReadUInt32LittleEndian(file[24..]);
        info.FreeEntry = BinaryPrimitives.ReadUInt32LittleEndian(file[28..]);
        if (info.Blocks < 2 || (long)info.Blocks * BlockSize > file.Length)
        {
            return false;
        }

        if (info.FreeBlock >= info.Blocks || info.FreeEntry >= info.Blocks)
        {
            return false;
        }

        return ScanTree(file, info.Blocks, TreeOffset, 0, info);
    }

    private static bool ScanTree(ReadOnlySpan<byte> file, uint totalBlocks, uint treeBlock, int depth, F2fsSloadQuotaFileInfo info)
    {
        if (treeBlock == 0 || treeBlock >= totalBlocks)
        {
            return false;
        }

        var block = file.Slice((int)(treeBlock * BlockSize), BlockSize);
        for (var index = 0; index < 256; index++)
        {
            var reference = BinaryPrimitives.ReadUInt32LittleEndian(block[(index * 4)..]);
            if (reference == 0)
            {
                continue;
            }

            if (depth < TreeDepth - 1)
            {
                if (!ScanTree(file, totalBlocks, reference, depth + 1, info))
                {
                    return false;
                }
            }
            else
            {
                if (!ScanDataBlock(file, totalBlocks, reference, info))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool ScanDataBlock(ReadOnlySpan<byte> file, uint totalBlocks, uint dataBlock, F2fsSloadQuotaFileInfo info)
    {
        if (dataBlock == 0 || dataBlock >= totalBlocks)
        {
            return false;
        }

        var block = file.Slice((int)(dataBlock * BlockSize), BlockSize);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(block[8..]);
        if (count > EntriesPerBlock)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            var offset = DataHeaderSize + i * EntrySize;
            var slice = block.Slice(offset, EntrySize);
            if (IsUnused(slice))
            {
                continue;
            }

            var entry = ParseEntry(slice);
            info.Entries[entry.Id] = entry;
        }

        return true;
    }

    private static bool IsUnused(ReadOnlySpan<byte> slice)
    {
        foreach (var value in slice)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static F2fsSloadQuotaEntry ParseEntry(ReadOnlySpan<byte> slice)
    {
        return new F2fsSloadQuotaEntry
        {
            Id = BinaryPrimitives.ReadUInt32LittleEndian(slice),
            HardInodes = BinaryPrimitives.ReadUInt64LittleEndian(slice[8..]),
            SoftInodes = BinaryPrimitives.ReadUInt64LittleEndian(slice[16..]),
            CurInodes = BinaryPrimitives.ReadUInt64LittleEndian(slice[24..]),
            HardSpace = BinaryPrimitives.ReadUInt64LittleEndian(slice[32..]),
            SoftSpace = BinaryPrimitives.ReadUInt64LittleEndian(slice[40..]),
            CurSpace = BinaryPrimitives.ReadUInt64LittleEndian(slice[48..]),
            BTime = BinaryPrimitives.ReadUInt64LittleEndian(slice[56..]),
            ITime = BinaryPrimitives.ReadUInt64LittleEndian(slice[64..]),
        };
    }

    /// <summary>Builds a v2 quota file from dquots in ascending id order with the qtree block allocation sequence. <para>按 id 升序与 qtree 块分配顺序从 dquot 构建 v2 quota 文件。</para></summary>
    internal static byte[] Build(int qtype, IEnumerable<F2fsSloadQuotaEntry> entries, long nowSeconds)
    {
        var blocks = new List<byte[]> { new byte[BlockSize], new byte[BlockSize] };
        var info = new F2fsSloadQuotaFileInfo { Blocks = 2 };
        var header = blocks[0];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magics[qtype]);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1);
        WriteInfo(header, info);
        var writer = new QTreeWriter(blocks, info);
        foreach (var source in entries.OrderBy(static entry => entry.Id))
        {
            var entry = source.Clone();
            UpdateGraceTimes(entry, nowSeconds);
            if (entry.IsZeroUsageAndLimits())
            {
                continue;
            }

            var offset = writer.WriteDquot(entry);
            WriteEntry(blocks, offset, entry);
        }

        WriteInfo(blocks[0], info);
        var result = new byte[blocks.Count * BlockSize];
        for (var i = 0; i < blocks.Count; i++)
        {
            blocks[i].CopyTo(result, i * BlockSize);
        }

        return result;
    }

    private static void UpdateGraceTimes(F2fsSloadQuotaEntry entry, long nowSeconds)
    {
        var now = nowSeconds + GraceSeconds;
        if (entry.SoftSpace != 0 && (entry.CurSpace + 1023) / 1024 > entry.SoftSpace)
        {
            if (entry.BTime == 0)
            {
                entry.BTime = unchecked((ulong)now);
            }
        }
        else
        {
            entry.BTime = 0;
        }

        if (entry.SoftInodes != 0 && entry.CurInodes > entry.SoftInodes)
        {
            if (entry.ITime == 0)
            {
                entry.ITime = unchecked((ulong)now);
            }
        }
        else
        {
            entry.ITime = 0;
        }
    }

    private static void WriteInfo(byte[] header, F2fsSloadQuotaFileInfo info)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), GraceSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), GraceSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), info.Blocks);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), info.FreeBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), info.FreeEntry);
    }

    private static void WriteEntry(List<byte[]> blocks, uint offset, F2fsSloadQuotaEntry entry)
    {
        var block = blocks[(int)(offset / BlockSize)];
        var slice = block.AsSpan((int)(offset % BlockSize), EntrySize);
        slice.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(slice, entry.Id);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[8..], entry.HardInodes);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[16..], entry.SoftInodes);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[24..], entry.CurInodes);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[32..], entry.HardSpace);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[40..], entry.SoftSpace);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[48..], entry.CurSpace);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[56..], entry.BTime);
        BinaryPrimitives.WriteUInt64LittleEndian(slice[64..], entry.ITime);
    }

    private sealed class QTreeWriter
    {
        private readonly List<byte[]> _blocks;

        private readonly F2fsSloadQuotaFileInfo _info;

        internal QTreeWriter(List<byte[]> blocks, F2fsSloadQuotaFileInfo info)
        {
            _blocks = blocks;
            _info = info;
        }

        internal uint WriteDquot(F2fsSloadQuotaEntry entry)
        {
            uint treeBlock = TreeOffset;
            uint dquotOffset = 0;
            InsertTree(entry.Id, ref treeBlock, 0, ref dquotOffset);
            return dquotOffset;
        }

        private void InsertTree(uint id, ref uint treeBlock, int depth, ref uint dquotOffset)
        {
            byte[] buffer;
            if (treeBlock == 0)
            {
                treeBlock = GetFreeDqBlock();
                buffer = new byte[BlockSize];
            }
            else
            {
                buffer = _blocks[(int)treeBlock];
            }

            var index = GetIndex(id, depth);
            var child = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(index * 4));
            var newSon = child == 0;
            if (depth == TreeDepth - 1)
            {
                child = FindFreeDqEntry(out dquotOffset);
            }
            else
            {
                InsertTree(id, ref child, depth + 1, ref dquotOffset);
            }

            if (newSon)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(index * 4), child);
            }

            buffer.CopyTo(_blocks[(int)treeBlock], 0);
        }

        private uint GetFreeDqBlock()
        {
            uint block;
            if (_info.FreeBlock != 0)
            {
                block = _info.FreeBlock;
                var buffer = _blocks[(int)block];
                _info.FreeBlock = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
            }
            else
            {
                block = _info.Blocks;
                _blocks.Add(new byte[BlockSize]);
                _info.Blocks++;
            }

            return block;
        }

        private uint FindFreeDqEntry(out uint dquotOffset)
        {
            uint block;
            byte[] buffer;
            if (_info.FreeEntry != 0)
            {
                block = _info.FreeEntry;
                buffer = _blocks[(int)block];
            }
            else
            {
                block = GetFreeDqBlock();
                buffer = _blocks[(int)block];
                Array.Clear(buffer);
                _info.FreeEntry = block;
            }

            var entries = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(8));
            if (entries + 1 >= EntriesPerBlock)
            {
                RemoveFreeDqEntry(buffer, block);
            }

            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(8), (ushort)(entries + 1));
            for (var i = 0; i < EntriesPerBlock; i++)
            {
                var offset = DataHeaderSize + i * EntrySize;
                if (!IsUnused(buffer.AsSpan(offset, EntrySize)))
                {
                    continue;
                }

                buffer.CopyTo(_blocks[(int)block], 0);
                dquotOffset = block * BlockSize + (uint)offset;
                return block;
            }

            throw new InvalidOperationException("F2FS quota data block has no free entry.");
        }

        private void RemoveFreeDqEntry(byte[] buffer, uint block)
        {
            var nextBlock = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
            var prevBlock = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4));
            if (nextBlock != 0)
            {
                var next = _blocks[(int)nextBlock];
                BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan(4), prevBlock);
            }

            if (prevBlock != 0)
            {
                var prev = _blocks[(int)prevBlock];
                BinaryPrimitives.WriteUInt32LittleEndian(prev, nextBlock);
            }
            else
            {
                _info.FreeEntry = nextBlock;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), 0);
            buffer.CopyTo(_blocks[(int)block], 0);
        }

        private static int GetIndex(uint id, int depth) => (int)((id >> ((TreeDepth - depth - 1) * 8)) & 0xff);
    }
}