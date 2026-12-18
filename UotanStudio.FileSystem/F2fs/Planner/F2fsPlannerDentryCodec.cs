using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.F2fsDentryHash;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Builds 4096-byte F2FS directory blocks: hash codes, 11-byte entries, LSB-first slot bitmap and 8-byte name slots.
/// <para>构造 4096 字节 F2FS 目录块：哈希码、11 字节条目、每字节低位在前的槽位位图与 8 字节名称槽。</para>
/// </summary>
internal static class F2fsPlannerDentryCodec
{
    /// <summary>
    /// Builds a dentry block from ordered entries, assigning each name the next free slots.
    /// <para>按顺序从条目构建目录块，为每个名称分配后续空闲槽。</para>
    /// </summary>
    /// <param name="entries">Names, inode numbers and file types in insertion order. <para>按插入顺序排列的名称、inode 号与文件类型。</para></param>
    internal static byte[] BuildBlock(IReadOnlyList<(string Name, uint Ino, byte FileType)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        var slot = 0;
        foreach (var (name, ino, fileType) in entries)
        {
            slot = AddDentry(block, slot, name, ino, fileType);
        }

        return block;
    }

    /// <summary>
    /// Appends one entry starting at <paramref name="didx"/> and returns the next free slot. The hash is computed from the UTF-8 name with <c>.</c> and <c>..</c> mapping to zero.
    /// <para>从 <paramref name="didx"/> 起追加一条目录项并返回下一个空闲槽。哈希由 UTF-8 名称计算，<c>.</c> 与 <c>..</c> 映射为零。</para>
    /// </summary>
    internal static int AddDentry(Span<byte> block, int didx, string name, uint ino, byte fileType)
    {
        ArgumentNullException.ThrowIfNull(name);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        if (nameBytes.Length > 255)
        {
            throw new ArgumentException("F2FS directory entry name exceeds 255 UTF-8 bytes.", nameof(name));
        }

        if (didx < 0 || didx + (nameBytes.Length + F2fsPlannerConstants.DentrySlotLength - 1) / F2fsPlannerConstants.DentrySlotLength > F2fsPlannerConstants.DentrySlotsPerBlock)
        {
            throw new InvalidOperationException("F2FS directory block has no room for the entry.");
        }

        var hash = F2fsDentryHash.Compute(name);
        var entryOffset = F2fsPlannerConstants.DentryEntriesOffset + didx * F2fsPlannerConstants.DentrySize;
        BinaryPrimitives.WriteUInt32LittleEndian(block[entryOffset..], hash);
        BinaryPrimitives.WriteUInt32LittleEndian(block[(entryOffset + 4)..], ino);
        BinaryPrimitives.WriteUInt16LittleEndian(block[(entryOffset + 8)..], (ushort)nameBytes.Length);
        block[entryOffset + 10] = fileType;
        var remaining = nameBytes.Length;
        var nameIndex = 0;
        var slot = didx;
        while (remaining > F2fsPlannerConstants.DentrySlotLength)
        {
            nameBytes.AsSpan(nameIndex, F2fsPlannerConstants.DentrySlotLength)
                .CopyTo(block.Slice(F2fsPlannerConstants.DentryNamesOffset + slot * F2fsPlannerConstants.DentrySlotLength, F2fsPlannerConstants.DentrySlotLength));
            SetDentrySlot(block, slot++);
            remaining -= F2fsPlannerConstants.DentrySlotLength;
            nameIndex += F2fsPlannerConstants.DentrySlotLength;
        }

        nameBytes.AsSpan(nameIndex, remaining)
            .CopyTo(block.Slice(F2fsPlannerConstants.DentryNamesOffset + slot * F2fsPlannerConstants.DentrySlotLength, remaining));
        SetDentrySlot(block, slot++);
        return slot;
    }

    private static void SetDentrySlot(Span<byte> block, int slot)
        => block[slot >> 3] |= (byte)(1 << (slot & 7));
}