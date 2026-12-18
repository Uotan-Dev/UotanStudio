using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Models;

internal static class Ext4Extent
{
    public const ushort MagicValue = 0xF30A;

    public const uint MaxExtentLength = 32768;

    public const int MaxExtentDepth = 5;

    public const int HeaderSize = 12;

    public const int EntrySize = 12;

    /// <summary>
    /// Resolves a logical block to its physical block, returning null for holes and unwritten extents.
    /// <para>将逻辑块解析为物理块，稀疏洞与未写 extent 返回 null。</para>
    /// </summary>
    /// <param name="extentBytes">Block or inode-body bytes starting with the extent header; a truncated header or a magic other than <see cref="MagicValue"/> is reported as corruption.
    /// <para>以 extent 头起始的数据块或 inode 体字节；头部被截断或魔数不是 <see cref="MagicValue"/> 时按损坏上报。</para></param>
    /// <param name="logicalBlock">Zero-based logical block index inside the file.
    /// <para>文件内从 0 开始的逻辑块序号。</para></param>
    /// <param name="readBlock">Reads the bytes of a filesystem block by its physical block number; it is called once per index level and never for a depth-0 tree.
    /// <para>按物理块号读取文件系统块字节；每层索引调用一次，深度为 0 的树不会调用。</para></param>
    /// <returns>Physical block number holding <paramref name="logicalBlock"/>, or <see langword="null"/> when no leaf entry covers the block (a hole) or the covering leaf entry has the unwritten flag.
    /// <para>承载 <paramref name="logicalBlock"/> 的物理块号；没有任何叶子项覆盖该块（空洞），或覆盖它的叶子项带未写标志时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The extent header, entry table or depth is inconsistent, or a child block is malformed.
    /// <para>extent 头、条目表或深度不一致，或子块畸形。</para></exception>
    public static long? Resolve(ReadOnlySpan<byte> extentBytes, uint logicalBlock, Func<ulong, byte[]> readBlock)
        => Resolve(extentBytes, logicalBlock, readBlock, null);

    /// <summary>
    /// Resolves a logical block while running a callback over every child block before it is parsed.
    /// <para>解析逻辑块，并在解析每个子块之前对其运行回调。</para>
    /// </summary>
    /// <param name="extentBytes">Block or inode-body bytes starting with the extent header.
    /// <para>以 extent 头起始的数据块或 inode 体字节。</para></param>
    /// <param name="logicalBlock">Zero-based logical block index inside the file.
    /// <para>文件内从 0 开始的逻辑块序号。</para></param>
    /// <param name="readBlock">Reads the bytes of a filesystem block by its physical block number.
    /// <para>按物理块号读取文件系统块字节。</para></param>
    /// <param name="validateBlock">Optional callback receiving the physical block number and bytes of every child extent block before it is parsed; may be <see langword="null"/>.
    /// <para>可选回调，在每个子 extent 块被解析前接收其物理块号与字节；可为 <see langword="null"/>。</para></param>
    /// <returns>Physical block number holding <paramref name="logicalBlock"/>, or <see langword="null"/> for a hole or unwritten extent.
    /// <para>承载 <paramref name="logicalBlock"/> 的物理块号；空洞或未写 extent 返回 <see langword="null"/>。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The extent header, entry table or depth is inconsistent, or a child block is malformed.
    /// <para>extent 头、条目表或深度不一致，或子块畸形。</para></exception>
    public static long? Resolve(ReadOnlySpan<byte> extentBytes, uint logicalBlock, Func<ulong, byte[]> readBlock,
        Action<ulong, ReadOnlySpan<byte>>? validateBlock)
    {
        ArgumentNullException.ThrowIfNull(readBlock);
        if (extentBytes.Length < HeaderSize)
        {
            throw new FileSystemCorruptedException("EXT4 extent header is truncated.");
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[0..2]) != MagicValue)
        {
            throw new FileSystemCorruptedException("EXT4 extent header has an invalid magic.");
        }

        var depth = BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[6..8]);
        if (depth > MaxExtentDepth)
        {
            throw new FileSystemCorruptedException(
                $"ext4 extent tree depth {depth} exceeds the supported maximum of {MaxExtentDepth}.");
        }

        return ResolveAtDepth(extentBytes, logicalBlock, readBlock, validateBlock, (int)depth);
    }

    private static long? ResolveAtDepth(
        ReadOnlySpan<byte> extentBytes, uint logicalBlock, Func<ulong, byte[]> readBlock,
        Action<ulong, ReadOnlySpan<byte>>? validateBlock, int expectedDepth)
    {
        if (extentBytes.Length < HeaderSize)
        {
            throw new FileSystemCorruptedException("EXT4 extent block is truncated.");
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[0..2]) != MagicValue)
        {
            throw new FileSystemCorruptedException("EXT4 extent block has an invalid magic.");
        }

        var entryCount = BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[2..4]);
        var maxEntries = BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[4..6]);
        var depth = BinaryPrimitives.ReadUInt16LittleEndian(extentBytes[6..8]);
        if (depth != expectedDepth)
        {
            throw new FileSystemCorruptedException(
                $"EXT4 extent tree depth {depth} does not match the expected depth {expectedDepth}.");
        }

        if (maxEntries == 0 || entryCount > maxEntries
            || (long)HeaderSize + (long)maxEntries * EntrySize > extentBytes.Length)
        {
            throw new FileSystemCorruptedException("EXT4 extent header declares an out-of-bounds entry table.");
        }

        return depth == 0
            ? ResolveLeaf(extentBytes, logicalBlock, entryCount)
            : ResolveIndex(extentBytes, logicalBlock, entryCount, depth - 1, readBlock, validateBlock);
    }

    private static long? ResolveLeaf(ReadOnlySpan<byte> block, uint logicalBlock, int entryCount)
    {
        var offset = HeaderSize;
        for (var i = 0; i < entryCount; i++)
        {
            var eeBlock = BinaryPrimitives.ReadUInt32LittleEndian(block[offset..(offset + 4)]);
            var eeRawLength = BinaryPrimitives.ReadUInt16LittleEndian(block[(offset + 4)..(offset + 6)]);
            var eeStartHi = BinaryPrimitives.ReadUInt16LittleEndian(block[(offset + 6)..(offset + 8)]);
            var eeStartLo = BinaryPrimitives.ReadUInt32LittleEndian(block[(offset + 8)..(offset + 12)]);

            var isUnwritten = eeRawLength > MaxExtentLength;
            var eeLength = isUnwritten ? eeRawLength & (MaxExtentLength - 1) : eeRawLength;
            if (eeLength == 0)
            {
                throw new FileSystemCorruptedException("EXT4 extent leaf declares a zero length extent.");
            }

            if (logicalBlock >= eeBlock && logicalBlock - eeBlock < eeLength)
            {
                if (isUnwritten)
                {
                    return null;
                }

                var start = (long)(((ulong)eeStartHi << 32) | eeStartLo);
                return start + (logicalBlock - eeBlock);
            }

            offset += EntrySize;
        }

        return null;
    }

    private static long? ResolveIndex(
        ReadOnlySpan<byte> block, uint logicalBlock, int entryCount, int childDepth,
        Func<ulong, byte[]> readBlock, Action<ulong, ReadOnlySpan<byte>>? validateBlock)
    {
        var low = 0;
        var high = entryCount - 1;
        var found = -1;
        while (low <= high)
        {
            var mid = low + ((high - low) >> 1);
            var entryOffset = HeaderSize + mid * EntrySize;
            var eiBlock = BinaryPrimitives.ReadUInt32LittleEndian(block[entryOffset..(entryOffset + 4)]);
            if (eiBlock <= logicalBlock)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        if (found < 0)
        {
            return null;
        }

        var leafOffset = HeaderSize + found * EntrySize;
        var eiLeafLo = BinaryPrimitives.ReadUInt32LittleEndian(block[(leafOffset + 4)..(leafOffset + 8)]);
        var eiLeafHi = BinaryPrimitives.ReadUInt16LittleEndian(block[(leafOffset + 8)..(leafOffset + 10)]);
        var leafBlock = ((ulong)eiLeafHi << 32) | eiLeafLo;
        var leafBytes = readBlock(leafBlock);
        if (leafBytes is null)
        {
            throw new FileSystemCorruptedException("EXT4 extent block reader returned no data.");
        }

        validateBlock?.Invoke(leafBlock, leafBytes);
        return ResolveAtDepth(leafBytes, logicalBlock, readBlock, validateBlock, childDepth);
    }
}