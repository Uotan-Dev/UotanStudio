using System.Buffers.Binary;
using UotanStudio.FileSystem.Ext4.Models;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Checksum computations and verification for ext4 metadata structures.
/// <para>ext4 元数据结构的校验和计算与校验。</para>
/// </summary>
internal static class Ext4Checksums
{
    /// <summary>
    /// Computes the filesystem checksum seed from the superblock UUID or the stored checksum seed.
    /// <para>由超级块 UUID 或已存储的校验和种子计算文件系统校验和种子。</para>
    /// </summary>
    /// <param name="superblock">Parsed superblock carrying the UUID, feature bits and stored seed.
    /// <para>携带 UUID、特性位与已存储种子的已解析超级块。</para></param>
    /// <returns>The seed used by inode, group descriptor, bitmap, directory, extent and xattr checksums; zero when no checksum feature is active.
    /// <para>inode、组描述符、位图、目录、extent 与 xattr 校验和使用的种子；未启用校验和特性时为零。</para></returns>
    public static uint ComputeSeed(Ext4Superblock superblock)
    {
        ArgumentNullException.ThrowIfNull(superblock);
        if (superblock.HasCsumSeed)
        {
            return superblock.ChecksumSeed;
        }

        return superblock.HasMetadataCsum || superblock.HasEaInode
            ? Crc32c.Compute(superblock.Uuid, Crc32c.InitialSeed)
            : 0;
    }

    /// <summary>
    /// Verifies the superblock checksum when metadata checksums are enabled.
    /// <para>启用元数据校验和时校验超级块校验和。</para>
    /// </summary>
    /// <param name="prefix">Image bytes from offset zero, covering at least the 1024-byte superblock at offset 1024.
    /// <para>从偏移零开始的镜像字节，至少覆盖偏移 1024 处的 1024 字节超级块。</para></param>
    /// <param name="superblock">Superblock parsed from <paramref name="prefix"/>.
    /// <para>从 <paramref name="prefix"/> 解析出的超级块。</para></param>
    /// <exception cref="FileSystemCorruptedException">The checksum type is not CRC32C or the stored checksum differs from the computed checksum.
    /// <para>校验和类型不是 CRC32C，或存储的校验和与计算值不一致。</para></exception>
    public static void ValidateSuperblockChecksum(ReadOnlySpan<byte> prefix, Ext4Superblock superblock)
    {
        ArgumentNullException.ThrowIfNull(superblock);
        if (!superblock.HasMetadataCsum)
        {
            return;
        }

        if (prefix.Length < Ext4Superblock.SuperblockOffset + 1024)
        {
            throw new FileSystemCorruptedException("EXT4 superblock is truncated before its checksum field.");
        }

        if (superblock.ChecksumType != 1)
        {
            throw new FileSystemCorruptedException(
                $"Unsupported EXT4 superblock checksum type {superblock.ChecksumType} (expected CRC32C).");
        }

        var bytes = prefix.Slice(Ext4Superblock.SuperblockOffset, 1024);
        var calculated = Crc32c.Compute(bytes[..1020], Crc32c.InitialSeed);
        if (calculated != superblock.Checksum)
        {
            throw new FileSystemCorruptedException("EXT4 superblock checksum mismatch.");
        }
    }

    /// <summary>
    /// Verifies one group descriptor checksum when metadata checksums are enabled.
    /// <para>启用元数据校验和时校验单个块组描述符的校验和。</para>
    /// </summary>
    /// <param name="group">Zero-based block group index.
    /// <para>从零开始的块组编号。</para></param>
    /// <param name="descriptor">Raw descriptor bytes of length <paramref name="descSize"/>.
    /// <para>长度为 <paramref name="descSize"/> 的原始描述符字节。</para></param>
    /// <param name="descSize">Descriptor size in bytes, at least 32.
    /// <para>描述符大小（字节），至少为 32。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <exception cref="FileSystemCorruptedException">The descriptor is truncated or its stored checksum differs from the computed checksum.
    /// <para>描述符被截断，或其存储的校验和与计算值不一致。</para></exception>
    public static void ValidateGroupDescriptorChecksum(int group, ReadOnlySpan<byte> descriptor, int descSize, uint seed)
    {
        if (descSize < 32 || descriptor.Length < descSize)
        {
            throw new FileSystemCorruptedException("EXT4 group descriptor is truncated.");
        }

        var stored = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[30..32]);
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(groupBytes, group);
        var crc = Crc32c.Compute(groupBytes, seed);
        crc = Crc32c.Compute(descriptor[..30], crc);
        Span<byte> zeros = stackalloc byte[2];
        crc = Crc32c.Compute(zeros, crc);
        if (descSize > 32)
        {
            crc = Crc32c.Compute(descriptor[32..descSize], crc);
        }

        if ((ushort)(crc & 0xFFFF) != stored)
        {
            throw new FileSystemCorruptedException($"EXT4 block group {group} descriptor checksum mismatch.");
        }
    }

    /// <summary>
    /// Reports whether a block or inode bitmap checksum matches its stored value.
    /// <para>判断块位图或 inode 位图的校验和是否与其存储值一致。</para>
    /// </summary>
    /// <param name="bitmap">Bitmap block bytes.
    /// <para>位图块字节。</para></param>
    /// <param name="byteLength">Number of leading bitmap bytes covered by the checksum.
    /// <para>校验和覆盖的位图起始字节数。</para></param>
    /// <param name="stored">Stored checksum assembled from the low and, when present, high descriptor fields.
    /// <para>由描述符低位字段及存在时的高位字段组合出的存储校验和。</para></param>
    /// <param name="hasHigh">Whether the descriptor carries the high 16 checksum bits.
    /// <para>描述符是否携带校验和高 16 位。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <returns><see langword="true"/> when the checksum matches.
    /// <para>校验和匹配时为 <see langword="true"/>。</para></returns>
    public static bool BitmapChecksumMatches(ReadOnlySpan<byte> bitmap, int byteLength, uint stored, bool hasHigh, uint seed)
    {
        if (byteLength < 0 || byteLength > bitmap.Length)
        {
            return false;
        }

        var calculated = Crc32c.Compute(bitmap[..byteLength], seed);
        if (hasHigh)
        {
            return calculated == stored;
        }

        return (ushort)(calculated & 0xFFFF) == (ushort)(stored & 0xFFFF);
    }

    /// <summary>
    /// Verifies an inode checksum when metadata checksums are enabled.
    /// <para>启用元数据校验和时校验 inode 校验和。</para>
    /// </summary>
    /// <param name="raw">Raw inode record bytes.
    /// <para>原始 inode 记录字节。</para></param>
    /// <param name="inodeSize">Inode size in bytes, at least 128 and at most <paramref name="raw"/> length.
    /// <para>inode 大小（字节），至少 128 且不超过 <paramref name="raw"/> 长度。</para></param>
    /// <param name="inodeNumber">Inode number used in the checksum input.
    /// <para>参与校验和输入的 inode 编号。</para></param>
    /// <param name="generation">Inode generation used in the checksum input.
    /// <para>参与校验和输入的 inode 世代号。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <exception cref="FileSystemCorruptedException">The inode size or extra inode size is invalid, or the stored checksum differs from the computed checksum.
    /// <para>inode 大小或扩展 inode 大小非法，或存储的校验和与计算值不一致。</para></exception>
    public static void ValidateInodeChecksum(ReadOnlySpan<byte> raw, int inodeSize, uint inodeNumber, uint generation, uint seed)
    {
        if (inodeSize < 128 || (inodeSize & 3) != 0 || raw.Length < inodeSize)
        {
            throw new FileSystemCorruptedException("EXT4 inode record is truncated or has an invalid size.");
        }

        var extra = inodeSize > 128 ? BinaryPrimitives.ReadUInt16LittleEndian(raw[128..]) : (ushort)0;
        if (extra > inodeSize - 128)
        {
            throw new FileSystemCorruptedException("EXT4 inode extra size exceeds the inode record.");
        }

        var hasHigh = inodeSize > 128 && extra >= 4;
        if (hasHigh && inodeSize < 132)
        {
            throw new FileSystemCorruptedException("EXT4 inode record is too short for its high checksum field.");
        }

        Span<byte> numberBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, inodeNumber);
        var crc = Crc32c.Compute(numberBytes, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, generation);
        crc = Crc32c.Compute(numberBytes, crc);
        Span<byte> zeros = stackalloc byte[2];
        crc = Crc32c.Compute(raw[..124], crc);
        crc = Crc32c.Compute(zeros, crc);
        if (inodeSize > 128)
        {
            crc = Crc32c.Compute(raw[126..130], crc);
            if (hasHigh)
            {
                crc = Crc32c.Compute(zeros, crc);
                crc = Crc32c.Compute(raw[132..inodeSize], crc);
            }
            else
            {
                crc = Crc32c.Compute(raw[130..inodeSize], crc);
                crc &= 0xFFFF;
            }
        }
        else
        {
            crc = Crc32c.Compute(raw[126..128], crc);
            crc &= 0xFFFF;
        }

        uint provided = BinaryPrimitives.ReadUInt16LittleEndian(raw[124..126]);
        if (hasHigh)
        {
            provided |= (uint)BinaryPrimitives.ReadUInt16LittleEndian(raw[130..132]) << 16;
        }

        if (provided != crc)
        {
            throw new FileSystemCorruptedException($"EXT4 inode {inodeNumber} checksum mismatch.");
        }
    }

    /// <summary>
    /// Verifies a directory block checksum, covering both linear directory blocks with a dirent tail and indexed blocks with a dx tail.
    /// <para>校验目录块校验和，覆盖带目录项尾部的线性目录块与带 dx 尾部的索引块。</para>
    /// </summary>
    /// <param name="block">Directory block bytes.
    /// <para>目录块字节。</para></param>
    /// <param name="inodeNumber">Directory inode number.
    /// <para>目录 inode 编号。</para></param>
    /// <param name="generation">Directory inode generation.
    /// <para>目录 inode 世代号。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <exception cref="FileSystemCorruptedException">The block carries neither a valid dirent tail nor a valid dx count/limit structure, or its checksum differs from the computed checksum.
    /// <para>该块既没有有效目录项尾部也没有有效 dx count/limit 结构，或其校验和与计算值不一致。</para></exception>
    public static void ValidateDirectoryBlockChecksum(ReadOnlySpan<byte> block, uint inodeNumber, uint generation, uint seed)
    {
        if (block.Length < 1024)
        {
            throw new FileSystemCorruptedException("EXT4 directory block is too small for a checksum.");
        }

        Span<byte> numberBytes = stackalloc byte[4];
        if (TryGetDirentTailOffset(block, out var tailOffset))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, inodeNumber);
            var crc = Crc32c.Compute(numberBytes, seed);
            BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, generation);
            crc = Crc32c.Compute(numberBytes, crc);
            crc = Crc32c.Compute(block[..tailOffset], crc);
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(block[(tailOffset + 8)..]);
            if (stored != crc)
            {
                throw new FileSystemCorruptedException($"EXT4 directory block checksum mismatch in inode {inodeNumber}.");
            }

            return;
        }

        if (!TryGetDxTail(block, out var countOffset, out var count, out var dxTailOffset))
        {
            throw new FileSystemCorruptedException($"EXT4 directory block in inode {inodeNumber} has no valid checksum tail.");
        }

        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, inodeNumber);
        var dxCrc = Crc32c.Compute(numberBytes, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, generation);
        dxCrc = Crc32c.Compute(numberBytes, dxCrc);
        dxCrc = Crc32c.Compute(block[..(countOffset + count * 8)], dxCrc);
        dxCrc = Crc32c.Compute(block[dxTailOffset..(dxTailOffset + 4)], dxCrc);
        Span<byte> zeros = stackalloc byte[4];
        dxCrc = Crc32c.Compute(zeros, dxCrc);
        var dxStored = BinaryPrimitives.ReadUInt32LittleEndian(block[(dxTailOffset + 4)..]);
        if (dxStored != dxCrc)
        {
            throw new FileSystemCorruptedException($"EXT4 indexed directory block checksum mismatch in inode {inodeNumber}.");
        }
    }

    /// <summary>
    /// Verifies an extent tree block checksum when metadata checksums are enabled.
    /// <para>启用元数据校验和时校验 extent 树块校验和。</para>
    /// </summary>
    /// <param name="block">Extent tree block bytes.
    /// <para>extent 树块字节。</para></param>
    /// <param name="inodeNumber">Owning inode number.
    /// <para>所属 inode 编号。</para></param>
    /// <param name="generation">Owning inode generation.
    /// <para>所属 inode 世代号。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <exception cref="FileSystemCorruptedException">The extent header is invalid or truncated, or the stored checksum differs from the computed checksum.
    /// <para>extent 头部非法或被截断，或存储的校验和与计算值不一致。</para></exception>
    public static void ValidateExtentBlockChecksum(ReadOnlySpan<byte> block, uint inodeNumber, uint generation, uint seed)
    {
        if (block.Length < Ext4Extent.HeaderSize)
        {
            throw new FileSystemCorruptedException("EXT4 extent block is truncated.");
        }

        var maxEntries = BinaryPrimitives.ReadUInt16LittleEndian(block[4..6]);
        var tailOffset = Ext4Extent.HeaderSize + (long)maxEntries * Ext4Extent.EntrySize;
        if (maxEntries == 0 || tailOffset > block.Length - 4)
        {
            throw new FileSystemCorruptedException("EXT4 extent header declares an out-of-bounds checksum tail.");
        }

        Span<byte> numberBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, inodeNumber);
        var crc = Crc32c.Compute(numberBytes, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(numberBytes, generation);
        crc = Crc32c.Compute(numberBytes, crc);
        crc = Crc32c.Compute(block[..(int)tailOffset], crc);
        var stored = BinaryPrimitives.ReadUInt32LittleEndian(block[(int)tailOffset..]);
        if (stored != crc)
        {
            throw new FileSystemCorruptedException($"EXT4 extent block checksum mismatch in inode {inodeNumber}.");
        }
    }

    /// <summary>
    /// Verifies an external extended-attribute block checksum when metadata checksums are enabled.
    /// <para>启用元数据校验和时校验外部扩展属性块校验和。</para>
    /// </summary>
    /// <param name="block">External xattr block bytes.
    /// <para>外部 xattr 块字节。</para></param>
    /// <param name="blockNumber">Physical block number mixed into the checksum.
    /// <para>参与校验和的物理块号。</para></param>
    /// <param name="seed">Filesystem checksum seed.
    /// <para>文件系统校验和种子。</para></param>
    /// <exception cref="FileSystemCorruptedException">The block or checksum field is truncated, or the stored checksum differs from the computed checksum.
    /// <para>块或校验和字段被截断，或存储的校验和与计算值不一致。</para></exception>
    public static void ValidateXattrBlockChecksum(ReadOnlySpan<byte> block, ulong blockNumber, uint seed)
    {
        if (block.Length < Ext4Xattr.ExternalHeaderSize)
        {
            throw new FileSystemCorruptedException("EXT4 external xattr block is truncated.");
        }

        Span<byte> blockBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(blockBytes, (long)blockNumber);
        var crc = Crc32c.Compute(blockBytes, seed);
        crc = Crc32c.Compute(block[..Ext4Xattr.ChecksumOffset], crc);
        Span<byte> zeros = stackalloc byte[4];
        crc = Crc32c.Compute(zeros, crc);
        crc = Crc32c.Compute(block[(Ext4Xattr.ChecksumOffset + 4)..], crc);
        var stored = BinaryPrimitives.ReadUInt32LittleEndian(block[Ext4Xattr.ChecksumOffset..]);
        if (stored != crc)
        {
            throw new FileSystemCorruptedException("EXT4 external xattr block checksum mismatch.");
        }
    }

    private static bool TryGetDirentTailOffset(ReadOnlySpan<byte> block, out int tailOffset)
    {
        tailOffset = 0;
        var top = block.Length - 12;
        var position = 0;
        while (position < top)
        {
            if (position + 8 > top)
            {
                return false;
            }

            var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(block[(position + 4)..]);
            if (recordLength < 8 || (recordLength & 3) != 0)
            {
                return false;
            }

            position += recordLength;
        }

        if (position != top)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(block[top..]) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(block[(top + 4)..]) != 12
            || block[top + 7] != 0xDE)
        {
            return false;
        }

        tailOffset = top;
        return true;
    }

    private static bool TryGetDxTail(ReadOnlySpan<byte> block, out int countOffset, out int count, out int tailOffset)
    {
        countOffset = 0;
        count = 0;
        tailOffset = 0;
        if (block.Length < 36)
        {
            return false;
        }

        var firstRecLength = BinaryPrimitives.ReadUInt16LittleEndian(block[4..6]);
        var firstNameLength = block[6];
        if (firstRecLength == block.Length && firstNameLength == 0)
        {
            countOffset = 8;
        }
        else if (firstRecLength == 12
            && BinaryPrimitives.ReadUInt16LittleEndian(block[16..18]) == block.Length - 12
            && BinaryPrimitives.ReadUInt32LittleEndian(block[24..28]) == 0
            && block[29] == 8)
        {
            countOffset = 32;
        }
        else
        {
            return false;
        }

        var limit = BinaryPrimitives.ReadUInt16LittleEndian(block[countOffset..]);
        count = BinaryPrimitives.ReadUInt16LittleEndian(block[(countOffset + 2)..]);
        var maxSane = (block.Length - countOffset) / 8;
        if (limit == 0 || limit > maxSane || count > maxSane || count > limit)
        {
            return false;
        }

        tailOffset = countOffset + limit * 8;
        return tailOffset + 8 <= block.Length;
    }
}