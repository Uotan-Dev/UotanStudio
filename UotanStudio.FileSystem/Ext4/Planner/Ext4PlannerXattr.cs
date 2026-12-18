using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>One extended attribute in memory.
/// <para>内存中的一条扩展属性。</para></summary>
internal sealed class Ext4PlannerXattrEntry
{
    internal required string Name { get; init; }
    internal required string ShortName { get; init; }
    internal required int NameIndex { get; init; }
    internal required byte[] Value { get; init; }
    internal uint EaInode { get; init; }
    internal uint EaInodeHash { get; init; }
}

/// <summary>
/// Inode extended-attribute handle: inline inode attributes, external attribute blocks, dedicated
/// value inodes, name-index ordering, duplicate updates and metadata checksums.
/// <para>inode 扩展属性句柄：inode 内联属性、外部属性块、专用值 inode、名称索引排序、重复更新与元数据校验和。</para>
/// </summary>
internal sealed class Ext4PlannerXattrHandle
{
    internal const uint Magic = 0xEA020000;
    internal const int HeaderSize = 32;
    internal const int EntryHeaderSize = 16;
    internal const int ChecksumOffset = 16;
    private const int MaxValueSize = 64 * 1024;
    private const uint EaInodeFlag = 0x00200000;

    private static readonly (int Index, string Prefix)[] Prefixes =
    [
        (10, "gnu."),
        (3, "system.posix_acl_default"),
        (2, "system.posix_acl_access"),
        (8, "system.richacl"),
        (6, "security."),
        (4, "trusted."),
        (7, "system."),
        (1, "user."),
    ];

    private readonly Ext4PlannerFileSystem _fs;
    private readonly uint _ino;
    private readonly Ext4PlannerInode _inode;
    private readonly List<Ext4PlannerXattrEntry> _attrs = [];
    private int _ibodyCount;

    private Ext4PlannerXattrHandle(Ext4PlannerFileSystem fs, uint ino, Ext4PlannerInode inode)
    {
        _fs = fs;
        _ino = ino;
        _inode = inode;
    }

    internal static int AttrLen(int nameLength) => (nameLength + 3 + EntryHeaderSize) & ~3;

    internal static int AttrSize(int valueLength) => (valueLength + 3) & ~3;

    /// <summary>Opens the extended-attribute handle for one inode.
    /// <para>为一个 inode 打开扩展属性句柄。</para></summary>
    internal static Ext4PlannerXattrHandle Open(Ext4PlannerFileSystem fs, uint ino)
    {
        if (!fs.HasFeature(Ext4PlannerFeature.ExtAttr) && !fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("The ext4 filesystem does not support extended attributes.");
        }

        var handle = new Ext4PlannerXattrHandle(fs, ino, fs.ReadInodeFull(ino));
        handle.ReadExisting();
        return handle;
    }

    private static uint U32(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4));

    private static void WriteU32(byte[] buffer, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), value);

    private static uint GetEntryValueInum(byte[] buffer, int offset) => U32(buffer, offset + 4);

    private static uint GetEntryValueSize(byte[] buffer, int offset) => U32(buffer, offset + 8);

    private static uint GetEntryHash(byte[] buffer, int offset) => U32(buffer, offset + 12);

    private static uint ComputeEntryHash(ReadOnlySpan<byte> shortName, ReadOnlySpan<byte> paddedValue, int valueSize)
    {
        var hash = 0u;
        foreach (var value in shortName)
        {
            hash = (hash << 5) ^ (hash >> 27) ^ value;
        }

        if (valueSize != 0)
        {
            var words = (valueSize + 3) >> 2;
            for (var index = 0; index < words; index++)
            {
                var offset = index * 4;
                var word = offset + 4 <= paddedValue.Length ? BinaryPrimitives.ReadUInt32LittleEndian(paddedValue.Slice(offset, 4)) : 0u;
                hash = (hash << 16) ^ (hash >> 16) ^ word;
            }
        }

        return hash;
    }

    private static uint MixValueHash(uint hash, uint valueHash) => (hash << 16) ^ (hash >> 16) ^ valueHash;

    private static byte[] PadValue(byte[] value)
    {
        var size = AttrSize(value.Length);
        var padded = new byte[size];
        value.CopyTo(padded, 0);
        return padded;
    }

    private static string? PrefixForIndex(int index)
    {
        foreach (var item in Prefixes)
        {
            if (item.Index == index)
            {
                return item.Prefix;
            }
        }

        return null;
    }

    private static void SplitName(string name, out string shortName, out int index)
    {
        foreach (var item in Prefixes)
        {
            if (name.StartsWith(item.Prefix, StringComparison.Ordinal))
            {
                shortName = name[item.Prefix.Length..];
                index = item.Index;
                return;
            }
        }

        shortName = name;
        index = 0;
    }

    private void ReadExisting()
    {
        if (_inode.ExtraIsize < 2 || _fs.InodeSize <= Ext4PlannerConstants.GoodOldInodeSize + _inode.ExtraIsize + 4)
        {
            ReadExternalBlock();
            return;
        }

        if ((_inode.ExtraIsize & 3) != 0)
        {
            throw new FileSystemCorruptedException("EXT4 inode extra_isize is not aligned to four bytes.");
        }

        if (_inode.ExtraIsize >= 32)
        {
            var tailOffset = Ext4PlannerConstants.GoodOldInodeSize + _inode.ExtraIsize - 160;
            if (tailOffset + 4 <= _inode.Tail.Length && U32(_inode.Tail, tailOffset) == Magic)
            {
                var storageSize = _fs.InodeSize - Ext4PlannerConstants.GoodOldInodeSize - _inode.ExtraIsize - 4;
                ParseEntries(_inode.Tail, tailOffset + 4, storageSize, tailOffset + 4, storageSize);
                _ibodyCount = _attrs.Count;
            }
        }

        ReadExternalBlock();
    }

    private void ReadExternalBlock()
    {
        var block = GetFileAcl();
        if (block == 0)
        {
            return;
        }

        if (block < _fs.FirstDataBlock || block >= _fs.BlocksCount)
        {
            throw new FileSystemCorruptedException($"EXT4 xattr block {block} is outside the filesystem.");
        }

        var buffer = _fs.ReadBlock(block);
        if (_fs.MetadataCsum && !VerifyBlockChecksum(buffer, block))
        {
            throw new FileSystemCorruptedException($"EXT4 xattr block {block} checksum is invalid.");
        }

        if (U32(buffer, 0) != Magic)
        {
            throw new FileSystemCorruptedException($"EXT4 xattr block {block} magic is invalid.");
        }

        ParseEntries(buffer, HeaderSize, _fs.BlockSize - HeaderSize, 0, _fs.BlockSize);
    }

    private void ParseEntries(byte[] buffer, int entriesOffset, int storageSize, int valueBase, int valuesSize)
    {
        var remaining = storageSize;
        var cursor = entriesOffset;
        while (remaining >= EntryHeaderSize && U32(buffer, cursor) != 0)
        {
            remaining -= EntryHeaderSize;
            var nameLength = buffer[cursor];
            if (AttrSize(nameLength) > remaining)
            {
                throw new FileSystemCorruptedException("EXT4 xattr entry name length exceeds its storage.");
            }

            remaining -= AttrSize(nameLength);
            cursor += AttrLen(nameLength);
        }

        var endOffset = cursor;
        remaining = storageSize;
        cursor = entriesOffset;
        while (remaining >= EntryHeaderSize && U32(buffer, cursor) != 0)
        {
            var nameLength = buffer[cursor];
            var nameIndex = buffer[cursor + 1];
            remaining -= EntryHeaderSize;
            remaining -= AttrSize(nameLength);
            var valueInum = GetEntryValueInum(buffer, cursor);
            var valueSize = GetEntryValueSize(buffer, cursor);
            var valueOffs = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(cursor + 2, 2));
            if (valueSize > MaxValueSize)
            {
                throw new FileSystemCorruptedException("EXT4 xattr value exceeds the supported 64 KiB limit.");
            }

            byte[] value;
            uint eaHash = 0;
            if (valueInum != 0)
            {
                if (!_fs.HasFeature(Ext4PlannerFeature.EaInode))
                {
                    throw new FileSystemCorruptedException("EXT4 xattr references an EA inode without the ea_inode feature.");
                }

                if (valueOffs != 0)
                {
                    throw new FileSystemCorruptedException("EXT4 EA inode xattr entry has a non-zero value offset.");
                }

                value = ReadEaInodeValue(valueInum, valueSize, out eaHash);
            }
            else
            {
                if (valueSize > remaining)
                {
                    throw new FileSystemCorruptedException("EXT4 xattr value exceeds the remaining storage.");
                }

                if ((long)valueOffs + valueSize > valuesSize)
                {
                    throw new FileSystemCorruptedException("EXT4 xattr value offset exceeds its container.");
                }

                var valueOffset = valueBase + valueOffs;
                if (valueSize > 0 && valueOffset < endOffset + 4)
                {
                    throw new FileSystemCorruptedException("EXT4 xattr value overlaps the entry table.");
                }

                remaining -= (int)valueSize;
                value = new byte[valueSize];
                if (valueSize > 0)
                {
                    buffer.AsSpan(valueOffset, (int)valueSize).CopyTo(value);
                }
            }

            var storedHash = GetEntryHash(buffer, cursor);
            if (storedHash != 0)
            {
                var shortBytes = buffer.AsSpan(cursor + EntryHeaderSize, nameLength);
                uint hash;
                if (valueInum != 0)
                {
                    hash = MixValueHash(ComputeEntryHash(shortBytes, [], 0), eaHash);
                }
                else
                {
                    var padded = new byte[AttrSize((int)valueSize)];
                    value.CopyTo(padded, 0);
                    hash = ComputeEntryHash(shortBytes, padded, (int)valueSize);
                }

                if (hash != storedHash)
                {
                    throw new FileSystemCorruptedException("EXT4 xattr entry hash is invalid.");
                }
            }

            var shortName = Encoding.UTF8.GetString(buffer.AsSpan(cursor + EntryHeaderSize, nameLength));
            var prefix = PrefixForIndex(nameIndex) ?? string.Empty;
            _attrs.Add(new Ext4PlannerXattrEntry
            {
                Name = prefix + shortName,
                ShortName = shortName,
                NameIndex = nameIndex,
                Value = value,
                EaInode = valueInum,
                EaInodeHash = eaHash,
            });
            cursor += AttrLen(nameLength);
        }
    }

    private byte[] ReadEaInodeValue(uint eaInodeNumber, uint expectedSize, out uint hash)
    {
        if (eaInodeNumber == 0 || eaInodeNumber > _fs.InodesCount)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 EA inode number.");
        }

        var eaInode = _fs.ReadInode(eaInodeNumber);
        if (eaInode.Size != expectedSize || (eaInode.Flags & EaInodeFlag) == 0)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 EA inode size or flags.");
        }

        hash = eaInode.Atime;
        var value = new byte[expectedSize];
        var blockSize = _fs.BlockSize;
        long offset = 0;
        for (long logical = 0; offset < expectedSize; logical++)
        {
            var chunk = (int)Math.Min(blockSize, expectedSize - offset);
            if (Ext4PlannerExtentTree.TryMapBlock(_fs, eaInodeNumber, eaInode, logical, out var physical, out var uninitialized)
                && physical != 0 && !uninitialized)
            {
                var block = _fs.ReadBlock(physical);
                block.AsSpan(0, chunk).CopyTo(value.AsSpan((int)offset, chunk));
            }

            offset += chunk;
        }

        return value;
    }

    private long GetFileAcl()
    {
        var block = (long)_inode.FileAcl;
        if (_fs.HasFeature(Ext4PlannerFeature.Bit64))
        {
            block |= (long)_inode.FileAclHigh << 32;
        }

        return block;
    }

    private void SetFileAcl(long block)
    {
        _inode.FileAcl = (uint)block;
        if (_fs.HasFeature(Ext4PlannerFeature.Bit64))
        {
            _inode.FileAclHigh = (ushort)(block >> 32);
        }
    }

    private bool VerifyBlockChecksum(byte[] buffer, long block)
    {
        Span<byte> blockBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(blockBytes, block);
        var crc = Crc32c.Compute(blockBytes, _fs.CsumSeed);
        var stored = U32(buffer, ChecksumOffset);
        WriteU32(buffer, ChecksumOffset, 0);
        crc = Crc32c.Compute(buffer, crc);
        WriteU32(buffer, ChecksumOffset, stored);
        return stored == crc;
    }

    private void SetBlockChecksum(byte[] buffer, long block)
    {
        if (!_fs.MetadataCsum)
        {
            return;
        }

        Span<byte> blockBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(blockBytes, block);
        var crc = Crc32c.Compute(blockBytes, _fs.CsumSeed);
        WriteU32(buffer, ChecksumOffset, 0);
        crc = Crc32c.Compute(buffer, crc);
        WriteU32(buffer, ChecksumOffset, crc);
    }

    private static int SpaceUsed(List<Ext4PlannerXattrEntry> attrs, int start, int count)
    {
        var total = 0;
        for (var index = start; index < start + count; index++)
        {
            var attr = attrs[index];
            total += AttrLen(Encoding.UTF8.GetByteCount(attr.ShortName));
            if (attr.EaInode == 0)
            {
                total += AttrSize(attr.Value.Length);
            }
        }

        return total;
    }

    private static int FindInsertPosition(List<Ext4PlannerXattrEntry> attrs, int start, int count, string shortName, int nameIndex)
    {
        var shortLength = Encoding.UTF8.GetByteCount(shortName);
        var index = 0;
        for (; index < count; index++)
        {
            var existing = attrs[start + index];
            if (nameIndex < existing.NameIndex)
            {
                break;
            }

            if (nameIndex > existing.NameIndex)
            {
                continue;
            }

            var existingLength = Encoding.UTF8.GetByteCount(existing.ShortName);
            if (shortLength < existingLength)
            {
                break;
            }

            if (shortLength > existingLength)
            {
                continue;
            }

            if (string.CompareOrdinal(shortName, existing.ShortName) <= 0)
            {
                break;
            }
        }

        return index;
    }

    /// <summary>Sets one attribute and rewrites the owning inode.
    /// <para>设置一条属性并重写所属 inode。</para></summary>
    internal void Set(string name, ReadOnlySpan<byte> value)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bytes = value.ToArray();
        if (bytes.Length > MaxValueSize)
        {
            throw new FileSystemUnsupportedFeatureException($"EXT4 xattr values longer than {MaxValueSize} bytes are not supported.");
        }

        var oldIndex = -1;
        for (var index = 0; index < _attrs.Count; index++)
        {
            if (string.Equals(_attrs[index].Name, name, StringComparison.Ordinal))
            {
                if (_attrs[index].Value.Length == bytes.Length && _attrs[index].Value.AsSpan().SequenceEqual(bytes))
                {
                    return;
                }

                oldIndex = index;
                break;
            }
        }

        SplitName(name, out var shortName, out var nameIndex);
        var shortLength = Encoding.UTF8.GetByteCount(shortName);
        var hasEaInode = _fs.HasFeature(Ext4PlannerFeature.EaInode);
        var largeThreshold = _fs.BlockSize - AttrLen(3) - HeaderSize - 4;
        var inInode = hasEaInode && bytes.Length > largeThreshold;
        var extraIsize = _inode.ExtraIsize;
        var ibodyFree = 0;
        if (_fs.InodeSize > Ext4PlannerConstants.GoodOldInodeSize)
        {
            if (extraIsize == 0)
            {
                extraIsize = _fs.WantExtraIsize;
                if (extraIsize == 0)
                {
                    extraIsize = 4;
                }
            }

            ibodyFree = _fs.InodeSize - Ext4PlannerConstants.GoodOldInodeSize - extraIsize - 8;
            ibodyFree -= SpaceUsed(_attrs, 0, _ibodyCount);
        }

        var blockFree = _fs.BlockSize - HeaderSize - 4 - SpaceUsed(_attrs, _ibodyCount, _attrs.Count - _ibodyCount);
        if (oldIndex >= 0)
        {
            var old = _attrs[oldIndex];
            var oldEntry = AttrLen(Encoding.UTF8.GetByteCount(old.ShortName));
            var oldValue = old.EaInode == 0 ? AttrSize(old.Value.Length) : 0;
            if (oldIndex < _ibodyCount)
            {
                ibodyFree += oldEntry + oldValue;
            }
            else
            {
                blockFree += oldEntry + oldValue;
            }
        }

        var needed = AttrLen(shortLength) + (inInode ? 0 : AttrSize(bytes.Length));
        bool addToIbody;
        if (needed <= ibodyFree)
        {
            addToIbody = true;
        }
        else if (needed <= blockFree)
        {
            addToIbody = false;
        }
        else if (hasEaInode && !inInode)
        {
            inInode = true;
            needed = AttrLen(shortLength);
            if (needed <= ibodyFree)
            {
                addToIbody = true;
            }
            else if (needed <= blockFree)
            {
                addToIbody = false;
            }
            else
            {
                throw new InvalidOperationException("EXT4 xattr block has no space for the attribute.");
            }
        }
        else
        {
            throw new InvalidOperationException("EXT4 xattr block has no space for the attribute.");
        }

        uint eaInode = 0;
        uint eaHash = 0;
        if (inInode)
        {
            eaInode = StoreEaInode(oldIndex >= 0 ? _attrs[oldIndex].EaInode : 0, bytes, out eaHash);
        }
        else if (oldIndex >= 0 && _attrs[oldIndex].EaInode != 0)
        {
            ReleaseEaInode(_attrs[oldIndex].EaInode);
        }

        var entry = new Ext4PlannerXattrEntry
        {
            Name = name,
            ShortName = shortName,
            NameIndex = nameIndex,
            Value = bytes,
            EaInode = eaInode,
            EaInodeHash = eaHash,
        };
        var wasInIbody = oldIndex >= 0 && oldIndex < _ibodyCount;
        if (oldIndex >= 0)
        {
            _attrs.RemoveAt(oldIndex);
            if (wasInIbody)
            {
                _ibodyCount--;
            }
        }

        if (addToIbody)
        {
            if (wasInIbody)
            {
                _attrs.Insert(oldIndex, entry);
            }
            else
            {
                _attrs.Insert(_ibodyCount, entry);
            }

            _ibodyCount++;
        }
        else if (oldIndex >= 0 && !wasInIbody)
        {
            _attrs.Insert(oldIndex, entry);
        }
        else
        {
            var position = _ibodyCount + FindInsertPosition(_attrs, _ibodyCount, _attrs.Count - _ibodyCount, shortName, nameIndex);
            _attrs.Insert(position, entry);
        }

        Write();
    }

    /// <summary>Sets a name-indexed attribute without touching the inode when unchanged.
    /// <para>设置按名称索引的属性，未变化时不触碰 inode。</para></summary>
    internal void SetString(string name, string value) => Set(name, Encoding.UTF8.GetBytes(value));

    private uint StoreEaInode(uint existingInode, byte[] value, out uint hash)
    {
        hash = Crc32c.Compute(value, _fs.CsumSeed);
        if (existingInode != 0)
        {
            var existing = _fs.ReadInode(existingInode);
            if ((existing.Flags & EaInodeFlag) != 0 && existing.Size == value.Length)
            {
                existing.Atime = hash;
                _fs.WriteInode(existingInode, existing);
                var handle = Ext4PlannerFileHandle.Open(_fs, existingInode);
                handle.Seek(0);
                handle.Write(value);
                handle.Close();
                return existingInode;
            }

            var created = CreateEaInode(value, hash);
            ReleaseEaInode(existingInode);
            return created;
        }

        return CreateEaInode(value, hash);
    }

    private uint CreateEaInode(byte[] value, uint hash)
    {
        var ino = _fs.NewInode(0, 0x180);
        var inode = new Ext4PlannerInode
        {
            Mode = (ushort)(Ext4PlannerConstants.LinuxSIfReg | 0x180),
            LinksCount = 1,
            Flags = EaInodeFlag | Ext4PlannerConstants.ExtentsFlag,
        };
        _fs.WriteNewInode(ino, inode);
        inode.Atime = hash;
        inode.Ctime = 0;
        inode.Osd1 = 1;
        _fs.WriteInode(ino, inode);
        var handle = Ext4PlannerFileHandle.Open(_fs, ino);
        handle.Seek(0);
        handle.Write(value);
        handle.Close();
        _fs.InodeAllocStats(ino, 1, false);
        return ino;
    }

    private void ReleaseEaInode(uint eaInodeNumber)
    {
        var inode = _fs.ReadInode(eaInodeNumber);
        if (inode.Mode == 0)
        {
            return;
        }

        var refCount = ((ulong)inode.Ctime << 32) | inode.Osd1;
        if (refCount > 1)
        {
            refCount--;
            inode.Ctime = (uint)(refCount >> 32);
            inode.Osd1 = (uint)refCount;
            _fs.WriteInode(eaInodeNumber, inode);
            return;
        }

        var blockSize = _fs.BlockSize;
        var blocks = (inode.Size + blockSize - 1) / blockSize;
        for (long logical = 0; logical < blocks; logical++)
        {
            if (Ext4PlannerExtentTree.TryMapBlock(_fs, eaInodeNumber, inode, logical, out var physical, out var uninitialized)
                && physical != 0 && !uninitialized)
            {
                _fs.BlockAllocStats(physical, -1);
            }
        }

        _fs.InodeAllocStats(eaInodeNumber, -1, false);
        _fs.WriteInodeFull(eaInodeNumber, new Ext4PlannerInode());
    }

    private void EnsureExtraIsize()
    {
        if (_inode.ExtraIsize == 0 && _fs.InodeSize > Ext4PlannerConstants.GoodOldInodeSize)
        {
            var extra = _fs.WantExtraIsize;
            if (extra == 0)
            {
                extra = 4;
            }

            if (extra < 32)
            {
                throw new FileSystemUnsupportedFeatureException("Inline xattr writes with extra_isize below 32 are not supported.");
            }

            _inode.ChecksumHi = 0;
            _inode.CtimeExtra = 0;
            _inode.MtimeExtra = 0;
            _inode.AtimeExtra = 0;
            _inode.Crtime = 0;
            _inode.CrtimeExtra = 0;
            _inode.VersionHi = 0;
            _inode.Projid = 0;
            _inode.ExtraIsize = (ushort)extra;
        }
    }

    private void WriteEntries(Span<byte> destination, int valueOffsetCorrection, bool writeHash, int start, int count)
    {
        destination.Clear();
        var entryOffset = 0;
        var valueEnd = destination.Length;
        for (var index = start; index < start + count; index++)
        {
            var attr = _attrs[index];
            var nameBytes = Encoding.UTF8.GetBytes(attr.ShortName);
            var valueSize = attr.EaInode == 0 ? AttrSize(attr.Value.Length) : 0;
            var entryLen = AttrLen(nameBytes.Length);
            if (entryOffset + entryLen + 4 > destination.Length || valueEnd - valueSize < entryOffset + entryLen)
            {
                throw new FileSystemCorruptedException("EXT4 xattr entries do not fit their storage.");
            }

            destination[entryOffset] = (byte)nameBytes.Length;
            destination[entryOffset + 1] = (byte)attr.NameIndex;
            if (attr.EaInode == 0)
            {
                valueEnd -= valueSize;
                BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(entryOffset + 2, 2), (ushort)(valueEnd + valueOffsetCorrection));
                BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(entryOffset + 4, 4), 0);
            }
            else
            {
                BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(entryOffset + 2, 2), 0);
                BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(entryOffset + 4, 4), attr.EaInode);
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(entryOffset + 8, 4), (uint)attr.Value.Length);
            nameBytes.CopyTo(destination.Slice(entryOffset + EntryHeaderSize, nameBytes.Length));
            if (attr.EaInode == 0 && valueSize > 0)
            {
                attr.Value.CopyTo(destination.Slice(valueEnd, attr.Value.Length));
            }

            var hash = 0u;
            if (writeHash)
            {
                if (attr.EaInode != 0)
                {
                    hash = MixValueHash(ComputeEntryHash(nameBytes, [], 0), attr.EaInodeHash);
                }
                else
                {
                    var padded = PadValue(attr.Value);
                    hash = ComputeEntryHash(nameBytes, padded, attr.Value.Length);
                }
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(entryOffset + 12, 4), hash);
            entryOffset += entryLen;
            destination.Slice(entryOffset, 4).Clear();
        }
    }

    private void PrepareExternalBlock()
    {
        var existing = GetFileAcl();
        if (existing != 0)
        {
            if (existing < _fs.FirstDataBlock || existing >= _fs.BlocksCount)
            {
                throw new FileSystemCorruptedException($"EXT4 xattr block {existing} is outside the filesystem.");
            }

            var buffer = _fs.ReadBlock(existing);
            if (_fs.MetadataCsum && !VerifyBlockChecksum(buffer, existing))
            {
                throw new FileSystemCorruptedException($"EXT4 xattr block {existing} checksum is invalid.");
            }

            if (U32(buffer, 0) != Magic)
            {
                throw new FileSystemCorruptedException($"EXT4 xattr block {existing} magic is invalid.");
            }

            var refCount = U32(buffer, 4);
            if (refCount == 1)
            {
                return;
            }

            WriteU32(buffer, 4, refCount - 1);
            SetBlockChecksum(buffer, existing);
            _fs.WriteBlock(existing, buffer);
        }
        else
        {
            _fs.IblkAddBlocks(_inode, 1);
        }

        var goal = Ext4PlannerExtentTree.FindInodeGoal(_fs, _ino, _inode, 0);
        var block = Ext4PlannerExtentTree.AllocateBlock(_fs, goal);
        SetFileAcl(block);
    }

    private void Write()
    {
        EnsureExtraIsize();
        if ((_inode.ExtraIsize & 3) != 0)
        {
            throw new FileSystemCorruptedException("EXT4 inode extra_isize is not aligned to four bytes.");
        }

        if (_inode.ExtraIsize >= 2 && _fs.InodeSize > Ext4PlannerConstants.GoodOldInodeSize + _inode.ExtraIsize + 4)
        {
            if (_inode.ExtraIsize < 32)
            {
                throw new FileSystemUnsupportedFeatureException("Inline xattr writes with extra_isize below 32 are not supported.");
            }

            var tailOffset = Ext4PlannerConstants.GoodOldInodeSize + _inode.ExtraIsize - 160;
            var storageSize = _fs.InodeSize - Ext4PlannerConstants.GoodOldInodeSize - _inode.ExtraIsize - 4;
            if (tailOffset < 0 || tailOffset + 4 + storageSize > _inode.Tail.Length)
            {
                throw new FileSystemCorruptedException("EXT4 inline xattr area exceeds the inode tail.");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(_inode.Tail.AsSpan(tailOffset, 4), Magic);
            WriteEntries(_inode.Tail.AsSpan(tailOffset + 4, storageSize), 0, false, 0, _ibodyCount);
        }

        var block = GetFileAcl();
        if (_ibodyCount == _attrs.Count && block == 0)
        {
            _fs.WriteInodeFull(_ino, _inode);
            return;
        }

        var blockBuffer = new byte[_fs.BlockSize];
        WriteEntries(blockBuffer.AsSpan(HeaderSize), HeaderSize, true, _ibodyCount, _attrs.Count - _ibodyCount);
        WriteU32(blockBuffer, 0, Magic);
        WriteU32(blockBuffer, 4, 1);
        WriteU32(blockBuffer, 8, 1);
        PrepareExternalBlock();
        block = GetFileAcl();
        SetBlockChecksum(blockBuffer, block);
        _fs.WriteBlock(block, blockBuffer);
        _fs.WriteInodeFull(_ino, _inode);
    }
}