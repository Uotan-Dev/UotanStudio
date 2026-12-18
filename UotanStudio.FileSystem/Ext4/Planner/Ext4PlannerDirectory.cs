using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Hash.HalfMd4Hash;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Outcome of applying the directory linking logic to one directory block. <para>对一个目录块应用目录链接逻辑的结果。</para></summary>
/// <param name="Changed">The block bytes changed and must be checksummed and written back. <para>块字节已改变，必须重新计算校验和并写回。</para></param>
/// <param name="Linked">The new entry was inserted; <paramref name="Changed"/> is also true. <para>新目录项已插入；此时 <paramref name="Changed"/> 也为真。</para></param>
internal readonly record struct Ext4DirLinkBlockResult(bool Changed, bool Linked);

/// <summary>
/// Byte-level ext4 directory block codec, checksum handling and linking logic.
/// <para>字节级 ext4 目录块编解码、校验和处理与链接逻辑。</para>
/// </summary>
internal static class Ext4PlannerDirectory
{
    /// <summary>Size of the fixed part of a directory entry. <para>目录项固定头部的字节数。</para></summary>
    internal const int EntryHeaderLength = 8;

    /// <summary>Size of the metadata checksum trailer in a leaf directory block. <para>叶目录块中元数据校验和尾部的字节数。</para></summary>
    internal const int ChecksumTailLength = 12;

    /// <summary>Fake <c>rec_len</c> used by the checksum trailer. <para>校验和尾部使用的伪 <c>rec_len</c>。</para></summary>
    internal const int ChecksumTailRecLen = 12;

    /// <summary>Fake <c>name_len</c>/<c>file_type</c> word (<c>0xDE00</c>) marking the checksum trailer. <para>标记校验和尾部的伪 <c>name_len</c>/<c>file_type</c> 字（<c>0xDE00</c>）。</para></summary>
    internal const ushort NameLenCsum = 0xDE00;

    /// <summary>Size of the dx checksum trailer. <para>dx 校验和尾部的字节数。</para></summary>
    internal const int DxTailLength = 8;

    /// <summary>Offset of the dx root block's count/limit structure. <para>dx 根块 count/limit 结构的偏移。</para></summary>
    internal const int DxRootCountOffset = 32;

    /// <summary>Directory file type for regular files. <para>普通文件的目录文件类型。</para></summary>
    internal const byte TypeRegularFile = 1;

    /// <summary>Directory file type for directories. <para>目录的目录文件类型。</para></summary>
    internal const byte TypeDirectory = 2;

    /// <summary>Directory file type for symlinks. <para>符号链接的目录文件类型。</para></summary>
    internal const byte TypeSymlink = 7;

    /// <summary>Fixed directory record length for a name length, rounded to four bytes. <para>按名称长度计算并四字节对齐的目录项记录长度。</para></summary>
    /// <param name="nameLength">Name length in bytes. <para>名称的字节长度。</para></param>
    /// <returns>The four-byte-aligned record length for the name. <para>名称对应的四字节对齐记录长度。</para></returns>
    internal static int RecLen(int nameLength) => (nameLength + EntryHeaderLength + 3) & ~3;

    /// <summary>Maps a POSIX file type nibble to the directory entry file type byte. <para>把 POSIX 文件类型位映射为目录项文件类型字节。</para></summary>
    /// <param name="linuxMode">Mode carrying POSIX file type bits. <para>带 POSIX 文件类型位的模式。</para></param>
    /// <returns>The directory file type byte, or zero for unknown types. <para>目录文件类型字节；未知类型返回零。</para></returns>
    internal static byte FileTypeFromMode(uint linuxMode)
    {
        const uint TypeMask = 0xF000;
        return (linuxMode & TypeMask) switch
        {
            0x8000 => 1,
            0x4000 => 2,
            0x2000 => 3,
            0x6000 => 4,
            0x1000 => 5,
            0xC000 => 6,
            0xA000 => 7,
            _ => 0,
        };
    }

    /// <summary>Reads the on-disk raw 16-bit <c>name_len</c>/<c>file_type</c> word. <para>读取盘上的 16 位 <c>name_len</c>/<c>file_type</c> 原始字。</para></summary>
    /// <param name="block">Directory block bytes. <para>目录块字节。</para></param>
    /// <param name="offset">Entry offset in the block. <para>目录项在块内的偏移。</para></param>
    /// <returns>Low byte name length, high byte file type. <para>低字节为名称长度，高字节为文件类型。</para></returns>
    internal static ushort GetNameLenWord(ReadOnlySpan<byte> block, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(offset + 6, 2));

    /// <summary>Reads the entry name length (<c>name_len &amp; 0xff</c>). <para>读取目录项名称长度（<c>name_len &amp; 0xff</c>）。</para></summary>
    internal static int GetNameLength(ReadOnlySpan<byte> block, int offset) => GetNameLenWord(block, offset) & 0xFF;

    /// <summary>Reads the entry file type byte. <para>读取目录项文件类型字节。</para></summary>
    internal static int GetFileType(ReadOnlySpan<byte> block, int offset) => (GetNameLenWord(block, offset) >> 8) & 0xFF;

    /// <summary>Sets the entry name length while preserving the file type byte. <para>设置目录项名称长度并保留文件类型字节。</para></summary>
    internal static void SetNameLength(Span<byte> block, int offset, int nameLength)
    {
        var word = GetNameLenWord(block, offset);
        BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(offset + 6, 2), (ushort)((word & 0xFF00) | (nameLength & 0xFF)));
    }

    /// <summary>Sets the entry file type byte while preserving the name length byte. <para>设置目录项文件类型字节并保留名称长度字节。</para></summary>
    internal static void SetFileType(Span<byte> block, int offset, int fileType)
    {
        var word = GetNameLenWord(block, offset);
        BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(offset + 6, 2), (ushort)((word & 0x00FF) | ((fileType & 0xFF) << 8)));
    }

    /// <summary>Reads a logical record length with 64 KiB block handling. <para>按 64 KiB 块规则读取逻辑记录长度。</para></summary>
    internal static int GetRecLen(int blockSize, ReadOnlySpan<byte> block, int offset) => GetRecLen(blockSize, BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(offset + 4, 2)));

    /// <summary>Converts a raw record length word to the logical record length. <para>把原始记录长度字转换为逻辑记录长度。</para></summary>
    internal static int GetRecLen(int blockSize, ushort raw)
    {
        if (blockSize < 65536)
        {
            return raw;
        }

        if (raw is 0xFFFF or 0)
        {
            return blockSize;
        }

        return (raw & 65532) | ((raw & 3) << 16);
    }

    /// <summary>Writes a record length with bounds validation and 64 KiB encoding. <para>按边界校验与 64 KiB 编码写入记录长度。</para></summary>
    /// <exception cref="InvalidOperationException">The length is not aligned to four bytes or exceeds the block size. <para>长度未按四字节对齐或超过块大小。</para></exception>
    internal static void SetRecLen(int blockSize, Span<byte> block, int offset, int length)
    {
        if (length > blockSize || blockSize > (1 << 18) || (length & 3) != 0)
        {
            throw new InvalidOperationException($"Invalid directory record length {length} for block size {blockSize}.");
        }

        ushort raw;
        if (length < 65536)
        {
            raw = (ushort)length;
        }
        else if (length == blockSize)
        {
            raw = blockSize == 65536 ? (ushort)0xFFFF : (ushort)0;
        }
        else
        {
            raw = (ushort)((length & 65532) | ((length >> 16) & 3));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(offset + 4, 2), raw);
    }

    /// <summary>Initializes the 12-byte checksum trailer. <para>初始化 12 字节校验和尾部。</para></summary>
    internal static void InitializeDirentTail(Span<byte> block, int blockSize)
    {
        var tail = blockSize - ChecksumTailLength;
        block.Slice(tail, ChecksumTailLength).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(tail, 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(tail + 4, 2), ChecksumTailRecLen);
        BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(tail + 6, 2), NameLenCsum);
    }

    /// <summary>Builds a fresh directory block with optional <c>.</c>/<c>..</c> entries and checksum trailer. <para>构建新目录块，可选写入 <c>.</c>/<c>..</c> 目录项与校验和尾部。</para></summary>
    /// <param name="blockSize">Filesystem block size. <para>文件系统块大小。</para></param>
    /// <param name="directoryInode">Inode written to <c>.</c>; zero creates an empty expansion block. <para>写入 <c>.</c> 的 inode；为零时创建空的扩展块。</para></param>
    /// <param name="parentInode">Inode written to <c>..</c>. <para>写入 <c>..</c> 的 inode。</para></param>
    /// <param name="fileTypeFeature">Whether the <c>filetype</c> feature stores type bytes. <para><c>filetype</c> 特性是否写入类型字节。</para></param>
    /// <param name="metadataCsum">Whether a metadata checksum trailer is reserved. <para>是否预留元数据校验和尾部。</para></param>
    /// <returns>A zeroed block with the initial layout and a zero checksum field. <para>具有初始布局且校验和字段为零的块。</para></returns>
    internal static byte[] BuildNewDirectoryBlock(int blockSize, uint directoryInode, uint parentInode, bool fileTypeFeature, bool metadataCsum)
    {
        if (blockSize < 512 || (blockSize & (blockSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(blockSize), blockSize, "Block size must be a power of two of at least 512 bytes.");
        }

        var block = new byte[blockSize];
        var checksumSize = metadataCsum ? ChecksumTailLength : 0;
        SetRecLen(blockSize, block, 0, blockSize - checksumSize);
        if (directoryInode != 0)
        {
            var fileType = fileTypeFeature ? TypeDirectory : (byte)0;
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), directoryInode);
            SetNameLength(block, 0, 1);
            SetFileType(block, 0, fileType);
            block[8] = (byte)'.';
            SetRecLen(blockSize, block, 0, 12);
            const int DotDotOffset = 12;
            SetRecLen(blockSize, block, DotDotOffset, blockSize - checksumSize - 12);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(DotDotOffset, 4), parentInode);
            SetNameLength(block, DotDotOffset, 2);
            SetFileType(block, DotDotOffset, fileType);
            block[DotDotOffset + 8] = (byte)'.';
            block[DotDotOffset + 9] = (byte)'.';
        }

        if (metadataCsum)
        {
            InitializeDirentTail(block, blockSize);
        }

        return block;
    }

    /// <summary>Walks a block's entries to locate the directory checksum trailer. <para>遍历块内目录项以定位目录校验和尾部。</para></summary>
    /// <param name="block">Directory block bytes. <para>目录块字节。</para></param>
    /// <param name="blockSize">Expected block size. <para>期望的块大小。</para></param>
    /// <param name="tailOffset">Offset of the valid trailer when found. <para>找到有效尾部时的偏移。</para></param>
    /// <returns><see langword="true"/> when the block ends with a valid checksum trailer. <para>块以有效校验和尾部结束时为 <see langword="true"/>。</para></returns>
    internal static bool TryFindDirentTail(ReadOnlySpan<byte> block, int blockSize, out int tailOffset)
    {
        tailOffset = -1;
        if (blockSize < 1024 || block.Length < blockSize)
        {
            return false;
        }

        var top = blockSize - ChecksumTailLength;
        var offset = 0;
        while (offset < top)
        {
            if (offset + EntryHeaderLength > blockSize)
            {
                return false;
            }

            var recLen = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(offset + 4, 2));
            if (recLen < 8 || (recLen & 3) != 0)
            {
                return false;
            }

            offset += recLen;
        }

        if (offset != top)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(top, 4)) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(top + 4, 2)) != ChecksumTailRecLen ||
            BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(top + 6, 2)) != NameLenCsum)
        {
            return false;
        }

        tailOffset = top;
        return true;
    }

    /// <summary>Locates the dx count/limit structure using <c>__get_dx_countlimit</c> rules. <para>按 <c>__get_dx_countlimit</c> 规则定位 dx count/limit 结构。</para></summary>
    /// <param name="block">Directory block bytes. <para>目录块字节。</para></param>
    /// <param name="blockSize">Expected block size. <para>期望的块大小。</para></param>
    /// <param name="countOffset">Offset of the count/limit structure. <para>count/limit 结构的偏移。</para></param>
    /// <param name="limit">Maximum entry count announced by the structure. <para>结构声明的最大条目数。</para></param>
    /// <param name="count">Current entry count announced by the structure. <para>结构声明的当前条目数。</para></param>
    /// <returns><see langword="true"/> when a sane htree root or node block was found. <para>找到合理的 htree 根块或节点块时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetDxCountLimit(ReadOnlySpan<byte> block, int blockSize, out int countOffset, out int limit, out int count)
    {
        countOffset = -1;
        limit = 0;
        count = 0;
        if (block.Length < blockSize)
        {
            return false;
        }

        var firstRecLen = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(4, 2));
        var firstWord = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(6, 2));
        if (firstRecLen == blockSize && firstWord == 0)
        {
            countOffset = 8;
        }
        else if (firstRecLen == 12)
        {
            var dotDotRecLen = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(12 + 4, 2));
            if (dotDotRecLen != blockSize - 12)
            {
                return false;
            }

            const int RootInfoOffset = 24;
            if (BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(RootInfoOffset, 4)) != 0 || block[RootInfoOffset + 5] != 8)
            {
                return false;
            }

            countOffset = DxRootCountOffset;
        }
        else
        {
            return false;
        }

        limit = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(countOffset, 2));
        count = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(countOffset + 2, 2));
        var maxSane = (blockSize - countOffset) / 8;
        return limit <= maxSane && count <= maxSane;
    }

    /// <summary>Computes the leaf directory checksum over inode, generation and the block prefix. <para>基于 inode、generation 与块前缀计算叶目录校验和。</para></summary>
    internal static uint ComputeDirentChecksum(ReadOnlySpan<byte> block, int contentLength, uint inode, uint generation, uint csumSeed)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inode);
        var crc = Crc32c.Compute(word, csumSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        return Crc32c.Compute(block[..contentLength], crc);
    }

    /// <summary>Computes the htree block checksum over inode, generation, entries and the dx tail. <para>基于 inode、generation、条目与 dx 尾部计算 htree 块校验和。</para></summary>
    internal static uint ComputeDxChecksum(ReadOnlySpan<byte> block, int blockSize, int countOffset, int limit, int count, uint inode, uint generation, uint csumSeed)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inode);
        var crc = Crc32c.Compute(word, csumSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        var size = countOffset + (count * 8);
        crc = Crc32c.Compute(block[..size], crc);
        var tail = countOffset + (limit * 8);
        crc = Crc32c.Compute(block.Slice(tail, 4), crc);
        word.Clear();
        return Crc32c.Compute(word, crc);
    }

    /// <summary>Sets the leaf or htree checksum of a directory block. <para>设置目录块的叶或 htree 校验和。</para></summary>
    /// <returns><see langword="true"/> on success or when checksums are disabled; <see langword="false"/> when no trailer/htree header exists. <para>成功或未启用校验和时为 <see langword="true"/>；不存在尾部或 htree 头时为 <see langword="false"/>。</para></returns>
    internal static bool SetDirBlockChecksum(Span<byte> block, int blockSize, uint inode, uint generation, uint csumSeed, bool metadataCsum)
    {
        if (!metadataCsum)
        {
            return true;
        }

        if (TryFindDirentTail(block, blockSize, out var tail))
        {
            var crc = ComputeDirentChecksum(block, tail, inode, generation, csumSeed);
            BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(tail + 8, 4), crc);
            return true;
        }

        if (TryGetDxCountLimit(block, blockSize, out var countOffset, out var limit, out var count))
        {
            if (countOffset + (limit * 8) > blockSize - DxTailLength)
            {
                return false;
            }

            var crc = ComputeDxChecksum(block, blockSize, countOffset, limit, count, inode, generation, csumSeed);
            BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(countOffset + (limit * 8) + 4, 4), crc);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Applies the directory linking state machine to a single directory block: absorb the following unused
    /// entry, split a used entry or fill an unused entry.
    /// <para>对单个目录块应用目录链接状态机：吞并后一个未使用目录项、拆分已使用目录项或填充未使用目录项。</para>
    /// </summary>
    /// <param name="block">Directory block bytes, modified in place when changed. <para>目录块字节；发生变化时原地修改。</para></param>
    /// <param name="blockSize">Filesystem block size. <para>文件系统块大小。</para></param>
    /// <param name="name">UTF-8 entry name bytes. <para>UTF-8 目录项名称字节。</para></param>
    /// <param name="inode">Inode number stored in the new entry. <para>新目录项中保存的 inode 号。</para></param>
    /// <param name="fileType">File type stored when the <c>filetype</c> feature is enabled. <para>启用 <c>filetype</c> 特性时写入的文件类型。</para></param>
    /// <param name="fileTypeFeature">Whether the <c>filetype</c> feature is enabled. <para>是否启用 <c>filetype</c> 特性。</para></param>
    /// <param name="metadataCsum">Whether the block carries a metadata checksum trailer. <para>块是否带元数据校验和尾部。</para></param>
    /// <param name="directoryInode">Directory inode used for the checksum. <para>用于校验和的目录 inode。</para></param>
    /// <param name="directoryGeneration">Directory inode generation used for the checksum. <para>用于校验和的目录 inode generation。</para></param>
    /// <param name="csumSeed">Filesystem checksum seed. <para>文件系统校验和种子。</para></param>
    /// <returns>Whether the block changed and whether the entry was linked; the block already carries its new checksum when checksums are enabled. <para>块是否改变以及目录项是否已插入；启用校验和时块已带有新校验和。</para></returns>
    /// <exception cref="FileSystemCorruptedException">A directory entry is malformed or no checksum trailer could be found. <para>目录项畸形或找不到校验和尾部。</para></exception>
    internal static Ext4DirLinkBlockResult LinkInBlock(
        Span<byte> block,
        int blockSize,
        ReadOnlySpan<byte> name,
        uint inode,
        byte fileType,
        bool fileTypeFeature,
        bool metadataCsum,
        uint directoryInode,
        uint directoryGeneration,
        uint csumSeed)
    {
        var newEntryLength = RecLen(name.Length);
        var checksumSize = metadataCsum ? ChecksumTailLength : 0;
        var changed = false;
        var linked = false;
        var offset = 0;
        while (offset < blockSize - EntryHeaderLength)
        {
            var recLen = GetRecLen(blockSize, block, offset);
            if (recLen < EntryHeaderLength || (recLen & 3) != 0 || offset + recLen > blockSize || GetNameLength(block, offset) + EntryHeaderLength > recLen)
            {
                throw new FileSystemCorruptedException($"EXT4 directory block entry at offset {offset} is malformed.");
            }

            var entryInode = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(offset, 4));
            if (metadataCsum && entryInode == 0 && offset == blockSize - ChecksumTailLength &&
                GetRecLen(blockSize, block, offset) == ChecksumTailLength && GetNameLenWord(block, offset) == NameLenCsum)
            {
                offset += recLen;
                continue;
            }

            var nextOffset = offset + recLen;
            if (nextOffset < blockSize - (EntryHeaderLength + checksumSize))
            {
                var nextInode = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(nextOffset, 4));
                var nextRawRecLen = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(nextOffset + 4, 2));
                if (nextInode == 0 && nextOffset + nextRawRecLen <= blockSize)
                {
                    recLen += nextRawRecLen;
                    SetRecLen(blockSize, block, offset, recLen);
                    changed = true;
                }
            }

            if (entryInode != 0)
            {
                var minRecLen = RecLen(GetNameLength(block, offset));
                if (recLen < minRecLen + newEntryLength)
                {
                    offset += recLen;
                    continue;
                }

                var remaining = recLen - minRecLen;
                SetRecLen(blockSize, block, offset, minRecLen);
                var next = offset + minRecLen;
                BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(next, 4), 0);
                SetNameLength(block, next, 0);
                SetFileType(block, next, 0);
                SetRecLen(blockSize, block, next, remaining);
                changed = true;
                offset = next;
                continue;
            }

            if (recLen < newEntryLength)
            {
                offset += recLen;
                continue;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(offset, 4), inode);
            SetNameLength(block, offset, name.Length);
            name.CopyTo(block.Slice(offset + EntryHeaderLength, name.Length));
            if (fileTypeFeature)
            {
                SetFileType(block, offset, fileType);
            }

            changed = true;
            linked = true;
            break;
        }

        if (changed && metadataCsum && !SetDirBlockChecksum(block, blockSize, directoryInode, directoryGeneration, csumSeed, true))
        {
            throw new FileSystemCorruptedException("EXT4 directory block has no space for a checksum.");
        }

        return new Ext4DirLinkBlockResult(changed, linked);
    }

    /// <summary>Scans a block for a named entry. <para>在块中扫描指定名称的目录项。</para></summary>
    /// <param name="block">Directory block bytes. <para>目录块字节。</para></param>
    /// <param name="blockSize">Filesystem block size. <para>文件系统块大小。</para></param>
    /// <param name="name">UTF-8 name bytes to match. <para>要匹配的 UTF-8 名称字节。</para></param>
    /// <param name="inode">Matched inode number. <para>命中的 inode 号。</para></param>
    /// <param name="fileType">Matched file type byte. <para>命中的文件类型字节。</para></param>
    /// <returns><see langword="true"/> when a used entry with an equal name was found. <para>找到名称相同的已用目录项时为 <see langword="true"/>。</para></returns>
    internal static bool TryLookupInBlock(ReadOnlySpan<byte> block, int blockSize, ReadOnlySpan<byte> name, out uint inode, out byte fileType)
    {
        inode = 0;
        fileType = 0;
        var offset = 0;
        while (offset < blockSize - EntryHeaderLength)
        {
            var recLen = GetRecLen(blockSize, block, offset);
            if (recLen < EntryHeaderLength || (recLen & 3) != 0 || offset + recLen > blockSize)
            {
                throw new FileSystemCorruptedException($"EXT4 directory block entry at offset {offset} is malformed.");
            }

            var entryInode = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(offset, 4));
            var nameLength = GetNameLength(block, offset);
            if (entryInode != 0 && nameLength == name.Length &&
                block.Slice(offset + EntryHeaderLength, nameLength).SequenceEqual(name))
            {
                inode = entryInode;
                fileType = (byte)GetFileType(block, offset);
                return true;
            }

            offset += recLen;
        }

        return false;
    }
}

/// <summary>
/// Implements the directory name hash versions (<c>legacy</c>, <c>half_md4</c> and <c>tea</c>, signed and
/// unsigned). Half-MD4 unsigned hashing delegates to <see cref="HalfMd4Hash"/>.
/// <para>实现目录名称哈希版本（<c>legacy</c>、<c>half_md4</c> 与 <c>tea</c>，含符号与无符号）。无符号 Half-MD4
/// 委托给 <see cref="HalfMd4Hash"/>。</para>
/// </summary>
internal static class Ext4PlannerDirHash
{
    /// <summary>Signed legacy directory hash version. <para><c>legacy</c> 有符号目录哈希版本。</para></summary>
    internal const int Legacy = 0;

    /// <summary>Signed Half-MD4 directory hash version. <para>有符号 Half-MD4 目录哈希版本。</para></summary>
    internal const int HalfMd4 = 1;

    /// <summary>Signed TEA directory hash version. <para>有符号 TEA 目录哈希版本。</para></summary>
    internal const int Tea = 2;

    /// <summary>Unsigned legacy directory hash version. <para><c>legacy</c> 无符号目录哈希版本。</para></summary>
    internal const int LegacyUnsigned = 3;

    /// <summary>Unsigned Half-MD4 directory hash version. <para>无符号 Half-MD4 目录哈希版本。</para></summary>
    internal const int HalfMd4Unsigned = 4;

    /// <summary>Unsigned TEA directory hash version. <para>无符号 TEA 目录哈希版本。</para></summary>
    internal const int TeaUnsigned = 5;

    private static readonly uint[] DefaultSeed = [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476];

    /// <summary>Computes the directory hash with the low bit cleared. <para>计算清除最低位后的目录哈希。</para></summary>
    /// <param name="version">One of the hash version constants. <para>某个哈希版本常量。</para></param>
    /// <param name="name">UTF-8 name bytes. <para>UTF-8 名称字节。</para></param>
    /// <param name="seed">At least four 32-bit seed words; all-zero selects the default seed. <para>至少四个 32 位种子字；全零时使用默认种子。</para></param>
    /// <returns>The directory hash with its least significant bit cleared. <para>最低位清零后的目录哈希。</para></returns>
    /// <exception cref="FileSystemUnsupportedFeatureException">The hash version is unknown or a signed Half-MD4 hash was requested for non-ASCII bytes. <para>哈希版本未知，或对非 ASCII 字节请求了有符号 Half-MD4 哈希。</para></exception>
    internal static uint Compute(int version, ReadOnlySpan<byte> name, ReadOnlySpan<uint> seed)
    {
        if (seed.Length < 4)
        {
            throw new ArgumentException("Hash seed must contain at least four words.", nameof(seed));
        }

        var buffer = new uint[4];
        var seedIsZero = true;
        for (var index = 0; index < 4; index++)
        {
            buffer[index] = seed[index];
            seedIsZero &= seed[index] == 0;
        }

        if (seedIsZero)
        {
            DefaultSeed.CopyTo(buffer, 0);
        }

        uint hash;
        switch (version)
        {
            case Legacy:
            case LegacyUnsigned:
                hash = LegacyHash(name, version == LegacyUnsigned);
                break;
            case HalfMd4:
            case HalfMd4Unsigned:
                {
                    var unsigned = version == HalfMd4Unsigned;
                    if (!unsigned)
                    {
                        foreach (var value in name)
                        {
                            if (value >= 0x80)
                            {
                                throw new FileSystemUnsupportedFeatureException("Signed Half-MD4 directory hashing of non-ASCII names is not supported.");
                            }
                        }
                    }

                    hash = HalfMd4Hash.Compute(Encoding.UTF8.GetString(name), buffer);
                    break;
                }
            case Tea:
            case TeaUnsigned:
                hash = TeaHash(name, seedIsZero ? DefaultSeed : buffer, version == TeaUnsigned);
                break;
            default:
                throw new FileSystemUnsupportedFeatureException($"Unsupported EXT4 directory hash version {version}.");
        }

        return hash & 0xFFFF_FFFE;
    }

    private static uint LegacyHash(ReadOnlySpan<byte> name, bool unsigned)
    {
        var hash0 = 0x12A3FE2Du;
        var hash1 = 0x37ABE8F9u;
        foreach (var value in name)
        {
            var character = unsigned ? value : unchecked((uint)(sbyte)value);
            var hash = unchecked(hash1 + (hash0 ^ (character * 7152373u)));
            if ((hash & 0x80000000u) != 0)
            {
                unchecked
                {
                    hash -= 0x7FFFFFFFu;
                }
            }

            hash1 = hash0;
            hash0 = hash;
        }

        return unchecked(hash0 << 1);
    }

    private static uint TeaHash(ReadOnlySpan<byte> name, ReadOnlySpan<uint> seed, bool unsigned)
    {
        var buffer = seed[..4].ToArray();
        Span<uint> input = stackalloc uint[4];
        var offset = 0;
        var remaining = name.Length;
        while (remaining > 0)
        {
            Str2HashBuf(name, offset, remaining, input, unsigned);
            TeaTransform(buffer, input);
            remaining -= 16;
            offset += 16;
        }

        return buffer[0];
    }

    private static void TeaTransform(Span<uint> buffer, ReadOnlySpan<uint> input)
    {
        const uint Delta = 0x9E3779B9;
        uint sum = 0;
        var b0 = buffer[0];
        var b1 = buffer[1];
        var a = input[0];
        var b = input[1];
        var c = input[2];
        var d = input[3];
        var rounds = 16;
        do
        {
            unchecked
            {
                sum += Delta;
                b0 += ((b1 << 4) + a) ^ (b1 + sum) ^ ((b1 >> 5) + b);
                b1 += ((b0 << 4) + c) ^ (b0 + sum) ^ ((b0 >> 5) + d);
            }
        }
        while (--rounds != 0);
        unchecked
        {
            buffer[0] += b0;
            buffer[1] += b1;
        }
    }

    private static void Str2HashBuf(ReadOnlySpan<byte> message, int offset, int remaining, Span<uint> output, bool unsigned)
    {
        var length = remaining;
        var pad = (uint)length | ((uint)length << 8);
        pad |= pad << 16;
        var value = pad;
        var count = 4;
        if (length > count * 4)
        {
            length = count * 4;
        }

        var written = 0;
        for (var index = 0; index < length; index++)
        {
            var raw = message[offset + index];
            var character = unsigned ? raw : unchecked((uint)(sbyte)raw);
            value = unchecked(character + (value << 8));
            if ((index % 4) == 3)
            {
                output[written++] = value;
                value = pad;
                count--;
            }
        }

        count--;
        if (count >= 0)
        {
            output[written++] = value;
        }

        while (--count >= 0)
        {
            output[written++] = pad;
        }
    }
}