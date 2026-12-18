using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Tests.TestInfrastructure;

namespace UotanStudio.Tests.Firmware;

internal static class Ext4ReadTestSupport
{
    internal const int SuperblockOffset = 1024;
    internal const uint FeatureIncompat64Bit = 0x80;
    internal const uint FeatureIncompatCsumSeed = 0x2000;
    internal const uint FeatureRoCompatMetadataCsum = 0x400;
    internal const uint FeatureRoCompatBigalloc = 0x200;
    internal const uint FeatureRoCompatVerity = 0x8000;
    internal const uint FeatureRoCompatSharedBlocks = 0x4000;
    internal const uint FeatureRoCompatHasSnapshot = 0x80;
    internal const uint FeatureIncompatCompression = 0x1;
    internal const uint FeatureIncompatRecover = 0x4;
    internal const uint FeatureIncompatJournalDev = 0x8;
    internal const uint FeatureIncompatMmp = 0x100;
    internal const uint FeatureIncompatDirData = 0x1000;
    internal const uint FeatureIncompatEncrypt = 0x10000;
    internal const uint FeatureIncompatCasefold = 0x20000;
    internal const uint FeatureCompatFastCommit = 0x400;
    internal const uint FeatureCompatOrphanFile = 0x1000;
    internal const uint FeatureRoCompatOrphanPresent = 0x10000;

    internal sealed record Geometry(int BlockSize, ulong BlocksCount, uint InodesCount, uint BlocksPerGroup,
        uint InodesPerGroup, uint FirstDataBlock, int InodeSize, int DescSize, int GroupCount, int GdtOffset)
    {
        public int InodeTableBlock(uint ino)
        {
            var group = (int)((ino - 1) / InodesPerGroup);
            return checked((int)ReadU32(Image, GdtOffset + group * DescSize + 8));
        }

        internal byte[] Image { get; init; } = [];
    }

    internal static Geometry ReadGeometry(byte[] image)
    {
        var blockSize = 1024 << (int)ReadU32(image, SuperblockOffset + 24);
        var blocksCount = ReadU32(image, SuperblockOffset + 4);
        var firstDataBlock = ReadU32(image, SuperblockOffset + 20);
        var blocksPerGroup = ReadU32(image, SuperblockOffset + 32);
        var inodesPerGroup = ReadU32(image, SuperblockOffset + 40);
        var inodesCount = ReadU32(image, SuperblockOffset);
        var inodeSizeValue = ReadU16(image, SuperblockOffset + 88);
        var inodeSize = inodeSizeValue == 0 ? 256 : inodeSizeValue;
        var descSize = (ReadU32(image, SuperblockOffset + 96) & FeatureIncompat64Bit) != 0
            ? ReadU16(image, SuperblockOffset + 254)
            : 32;
        if (descSize == 0)
        {
            descSize = 32;
        }

        var groupCount = (int)((blocksCount + blocksPerGroup - 1) / blocksPerGroup);
        return new Geometry(blockSize, blocksCount, inodesCount, blocksPerGroup, inodesPerGroup, firstDataBlock,
            inodeSize, descSize, groupCount, checked((int)((firstDataBlock + 1) * (uint)blockSize)))
        { Image = image };
    }

    internal static byte[] BuildImage(TempDirectory temp, params (string Path, byte[] Content)[] files)
    {
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        foreach (var (path, content) in files)
        {
            var full = Path.Combine(source, path);
            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllBytes(full, content);
        }

        return InMemoryImage.Ext4(source);
    }

    internal static byte[] ReadInode(byte[] image, Geometry geometry, uint ino)
    {
        var offset = InodeOffset(image, geometry, ino);
        return image.AsSpan(offset, geometry.InodeSize).ToArray();
    }

    internal static int InodeOffset(byte[] image, Geometry geometry, uint ino)
    {
        var group = (int)((ino - 1) / geometry.InodesPerGroup);
        var local = (int)((ino - 1) % geometry.InodesPerGroup);
        var table = ReadU32(image, geometry.GdtOffset + group * geometry.DescSize + 8);
        return checked((int)(table * (uint)geometry.BlockSize) + local * geometry.InodeSize);
    }

    internal static void WriteInode(byte[] image, Geometry geometry, uint ino, byte[] raw)
        => raw.CopyTo(image, InodeOffset(image, geometry, ino));

    internal static long InodeFileSize(byte[] inode)
        => ReadU32(inode, 4) | ((long)ReadU32(inode, 108) << 32);

    internal static long? MapInodeBlock(byte[] image, Geometry geometry, uint ino, uint logical)
    {
        var inode = ReadInode(image, geometry, ino);
        var flags = ReadU32(inode, 32);
        if ((flags & 0x1000_0000) != 0)
        {
            return null;
        }

        if ((flags & 0x0008_0000) != 0)
        {
            return ResolveExtent(image, geometry, inode.AsSpan(40, 60), logical);
        }

        return null;
    }

    private static long? ResolveExtent(byte[] image, Geometry geometry, ReadOnlySpan<byte> node, uint logical)
    {
        if (node.Length < 12 || ReadU16(node, 0) != 0xF30A)
        {
            return null;
        }

        var entries = ReadU16(node, 2);
        var depth = ReadU16(node, 6);
        if (depth == 0)
        {
            for (var i = 0; i < entries; i++)
            {
                var offset = 12 + i * 12;
                var eeBlock = ReadU32(node, offset);
                var rawLength = ReadU16(node, offset + 4);
                var length = rawLength > 32768 ? rawLength & 0x7FFF : rawLength;
                if (logical >= eeBlock && logical - eeBlock < length)
                {
                    if (rawLength > 32768)
                    {
                        return null;
                    }

                    var start = ((ulong)ReadU16(node, offset + 6) << 32) | ReadU32(node, offset + 8);
                    return (long)(start + (logical - eeBlock));
                }
            }

            return null;
        }

        var child = -1L;
        for (var i = 0; i < entries; i++)
        {
            var offset = 12 + i * 12;
            var eiBlock = ReadU32(node, offset);
            if (eiBlock <= logical)
            {
                var seed = ((ulong)ReadU16(node, offset + 8) << 32) | ReadU32(node, offset + 4);
                child = (long)seed;
            }
        }

        if (child < 0)
        {
            return null;
        }

        var childOffset = checked((int)(child * geometry.BlockSize));
        return ResolveExtent(image, geometry, image.AsSpan(childOffset, geometry.BlockSize), logical);
    }

    internal static List<(int Offset, uint Inode, int RecLength, byte NameLength, byte FileType, string Name)> ReadDirectoryRecords(
        byte[] image, Geometry geometry, uint directoryInode)
    {
        var result = new List<(int, uint, int, byte, byte, string)>();
        var size = InodeFileSize(ReadInode(image, geometry, directoryInode));
        var blocks = (int)((size + geometry.BlockSize - 1) / geometry.BlockSize);
        for (var logical = 0; logical < blocks; logical++)
        {
            var physical = MapInodeBlock(image, geometry, directoryInode, (uint)logical);
            if (physical is null)
            {
                continue;
            }

            var blockOffset = checked((int)(physical.Value * geometry.BlockSize));
            var block = image.AsSpan(blockOffset, geometry.BlockSize);
            var position = 0;
            while (position + 8 <= block.Length)
            {
                var recLength = ReadU16(block, position + 4);
                if (recLength < 8 || position + recLength > block.Length)
                {
                    break;
                }

                var ino = ReadU32(block, position);
                var nameLength = block[position + 6];
                if (nameLength > recLength - 8)
                {
                    break;
                }

                var name = Encoding.UTF8.GetString(block.Slice(position + 8, nameLength));
                if (ino != 0 && nameLength != 0)
                {
                    result.Add((blockOffset + position, ino, recLength, nameLength, block[position + 7], name));
                }

                position += recLength;
            }
        }

        return result;
    }

    internal static uint FindRootEntryInode(byte[] image, Geometry geometry, string name)
    {
        var entry = ReadDirectoryRecords(image, geometry, 2).Single(item => item.Name == name);
        return entry.Inode;
    }

    internal static void SetDirectoryEntryFileType(byte[] image, Geometry geometry, uint directoryInode,
        string name, byte fileType)
    {
        var entry = ReadDirectoryRecords(image, geometry, directoryInode).Single(item => item.Name == name);
        image[entry.Offset + 7] = fileType;
    }

    internal static void CollectTree(byte[] image, Geometry geometry, uint directoryInode,
        HashSet<uint> inodes, HashSet<uint> directories)
    {
        inodes.Add(directoryInode);
        directories.Add(directoryInode);
        foreach (var entry in ReadDirectoryRecords(image, geometry, directoryInode))
        {
            if (entry.Name is "." or "..")
            {
                continue;
            }

            if (!inodes.Add(entry.Inode))
            {
                continue;
            }

            var child = ReadInode(image, geometry, entry.Inode);
            var mode = ReadU16(child, 0);
            if ((mode & 0xF000) == 0x4000)
            {
                CollectTree(image, geometry, entry.Inode, inodes, directories);
            }
        }
    }

    internal static uint Seed(byte[] image)
    {
        var incompat = ReadU32(image, SuperblockOffset + 96);
        if ((incompat & FeatureIncompatCsumSeed) != 0)
        {
            return ReadU32(image, SuperblockOffset + 0x270);
        }

        return Crc32c.Compute(image.AsSpan(SuperblockOffset + 104, 16), Crc32c.InitialSeed);
    }

    internal static byte[] EnableMetadataCsum(byte[] image, uint? storedSeed = null)
    {
        var copy = (byte[])image.Clone();
        var geometry = ReadGeometry(copy);
        uint seed;
        if (storedSeed.HasValue)
        {
            WriteU32(copy, SuperblockOffset + 96, ReadU32(copy, SuperblockOffset + 96) | FeatureIncompatCsumSeed);
            WriteU32(copy, SuperblockOffset + 0x270, storedSeed.Value);
            seed = storedSeed.Value;
        }
        else
        {
            seed = Seed(copy);
        }
        var used = new HashSet<uint> { 2 };
        var directories = new HashSet<uint>();
        CollectTree(copy, geometry, 2, used, directories);
        var journalIno = ReadU32(copy, SuperblockOffset + 224);
        if (journalIno != 0)
        {
            used.Add(journalIno);
        }

        foreach (var ino in used)
        {
            var inode = ReadInode(copy, geometry, ino);
            var flags = ReadU32(inode, 32);
            if ((flags & 0x0008_0000) != 0 && ReadU16(inode, 40) == 0xF30A && ReadU16(inode, 46) > 0)
            {
                WriteExtentTreeChecksums(copy, geometry, ino, ReadU32(inode, 100), seed,
                    inode.AsSpan(40, 60));
            }
        }

        foreach (var ino in directories)
        {
            var inode = ReadInode(copy, geometry, ino);
            var generation = ReadU32(inode, 100);
            var size = InodeFileSize(inode);
            var blocks = (int)((size + geometry.BlockSize - 1) / geometry.BlockSize);
            for (var logical = 0; logical < blocks; logical++)
            {
                var physical = MapInodeBlock(copy, geometry, ino, (uint)logical);
                if (physical is null)
                {
                    continue;
                }

                AddDirentTail(copy, geometry, checked((int)(physical.Value * geometry.BlockSize)), ino, generation, seed);
            }
        }

        foreach (var ino in used)
        {
            WriteInodeChecksum(copy, geometry, ino, seed);
        }

        foreach (var group in Enumerable.Range(0, geometry.GroupCount))
        {
            var descriptorOffset = geometry.GdtOffset + group * geometry.DescSize;
            var flags = ReadU16(copy, descriptorOffset + 18);
            var blockBitmap = ReadU32(copy, descriptorOffset);
            var inodeBitmap = ReadU32(copy, descriptorOffset + 4);
            if ((flags & 0x0002) == 0)
            {
                var blockLength = checked((int)(geometry.BlocksPerGroup / 8));
                var crc = Crc32c.Compute(copy.AsSpan(checked((int)(blockBitmap * (uint)geometry.BlockSize)), blockLength), seed);
                WriteU16(copy, descriptorOffset + 24, (ushort)(crc & 0xFFFF));
            }

            if ((flags & 0x0001) == 0)
            {
                var inodeLength = checked((int)((geometry.InodesPerGroup + 7) / 8));
                var crc = Crc32c.Compute(copy.AsSpan(checked((int)(inodeBitmap * (uint)geometry.BlockSize)), inodeLength), seed);
                WriteU16(copy, descriptorOffset + 26, (ushort)(crc & 0xFFFF));
            }
        }

        Span<byte> groupBytes = stackalloc byte[4];
        foreach (var group in Enumerable.Range(0, geometry.GroupCount))
        {
            var descriptorOffset = geometry.GdtOffset + group * geometry.DescSize;
            var descriptor = copy.AsSpan(descriptorOffset, geometry.DescSize).ToArray();
            WriteU16(descriptor, 30, 0);
            BinaryPrimitives.WriteInt32LittleEndian(groupBytes, group);
            var crc = Crc32c.Compute(groupBytes, seed);
            crc = Crc32c.Compute(descriptor, crc);
            WriteU16(copy, descriptorOffset + 30, (ushort)(crc & 0xFFFF));
        }

        WriteU32(copy, SuperblockOffset + 100, ReadU32(copy, SuperblockOffset + 100) | FeatureRoCompatMetadataCsum);
        copy[SuperblockOffset + 0x175] = 1;
        WriteU32(copy, SuperblockOffset + 1020, 0);
        var superCrc = Crc32c.Compute(copy.AsSpan(SuperblockOffset, 1020), Crc32c.InitialSeed);
        WriteU32(copy, SuperblockOffset + 1020, superCrc);
        return copy;
    }

    private static void AddDirentTail(byte[] image, Geometry geometry, int blockOffset, uint ino,
        uint generation, uint seed)
    {
        var block = image.AsSpan(blockOffset, geometry.BlockSize);
        var position = 0;
        var finalPosition = -1;
        var finalRecLength = 0;
        var finalMinimum = 8;
        while (position + 8 <= block.Length)
        {
            var recLength = ReadU16(block, position + 4);
            if (recLength < 8 || position + recLength > block.Length)
            {
                throw new InvalidOperationException("Directory block is not walkable while enabling metadata checksum.");
            }

            var nameLength = block[position + 6];
            var natural = (8 + nameLength + 3) & ~3;
            if (natural < 8)
            {
                natural = 8;
            }

            finalPosition = position;
            finalRecLength = recLength;
            finalMinimum = natural;

            position += recLength;
            if (position == block.Length)
            {
                break;
            }
        }

        if (finalPosition < 0 || finalPosition + finalRecLength != geometry.BlockSize)
        {
            throw new InvalidOperationException("Directory block last record does not cover the block end.");
        }

        if (finalRecLength - 12 < finalMinimum)
        {
            throw new InvalidOperationException("Directory block lacks space for a checksum tail.");
        }

        WriteU16(block, finalPosition + 4, (ushort)(finalRecLength - 12));
        var tail = geometry.BlockSize - 12;
        block.Slice(tail, 12).Clear();
        WriteU16(block, tail + 4, 12);
        block[tail + 7] = 0xDE;
        Span<byte> inoBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, ino);
        var crc = Crc32c.Compute(inoBytes, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, generation);
        crc = Crc32c.Compute(inoBytes, crc);
        crc = Crc32c.Compute(block[..tail], crc);
        WriteU32(block, tail + 8, crc);
    }

    private static void WriteExtentTreeChecksums(byte[] image, Geometry geometry, uint ino, uint generation,
        uint seed, ReadOnlySpan<byte> node)
    {
        var entries = ReadU16(node, 2);
        var maxEntries = ReadU16(node, 4);
        var depth = ReadU16(node, 6);
        if (depth == 0)
        {
            return;
        }

        Span<byte> inoBytes = stackalloc byte[4];
        for (var i = 0; i < entries; i++)
        {
            var offset = 12 + i * 12;
            var child = ((ulong)ReadU16(node, offset + 8) << 32) | ReadU32(node, offset + 4);
            var childOffset = checked((int)(child * (ulong)geometry.BlockSize));
            var childBlock = image.AsSpan(childOffset, geometry.BlockSize);
            var childMax = ReadU16(childBlock, 4);
            var tailOffset = 12 + childMax * 12;
            if (tailOffset + 4 > childBlock.Length)
            {
                throw new InvalidOperationException("Extent block lacks room for a checksum tail.");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, ino);
            var crc = Crc32c.Compute(inoBytes, seed);
            BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, generation);
            crc = Crc32c.Compute(inoBytes, crc);
            crc = Crc32c.Compute(childBlock[..tailOffset], crc);
            WriteU32(childBlock, tailOffset, crc);
            var childDepth = ReadU16(childBlock, 6);
            if (childDepth > 0)
            {
                WriteExtentTreeChecksums(image, geometry, ino, generation, seed, childBlock);
            }
        }
    }

    internal static void WriteInodeChecksum(byte[] image, Geometry geometry, uint ino, uint seed)
    {
        var offset = InodeOffset(image, geometry, ino);
        var raw = image.AsSpan(offset, geometry.InodeSize);
        var generation = ReadU32(raw, 100);
        var extra = geometry.InodeSize > 128 ? ReadU16(raw, 128) : (ushort)0;
        var hasHigh = geometry.InodeSize > 128 && extra >= 4;
        Span<byte> inoBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, ino);
        var crc = Crc32c.Compute(inoBytes, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(inoBytes, generation);
        crc = Crc32c.Compute(inoBytes, crc);
        Span<byte> zeros = stackalloc byte[2];
        crc = Crc32c.Compute(raw[..124], crc);
        crc = Crc32c.Compute(zeros, crc);
        if (geometry.InodeSize > 128)
        {
            crc = Crc32c.Compute(raw[126..130], crc);
            if (hasHigh)
            {
                crc = Crc32c.Compute(zeros, crc);
                crc = Crc32c.Compute(raw[132..], crc);
            }
            else
            {
                crc = Crc32c.Compute(raw[130..], crc);
                crc &= 0xFFFF;
            }
        }
        else
        {
            crc = Crc32c.Compute(raw[126..128], crc);
            crc &= 0xFFFF;
        }

        WriteU16(raw, 124, (ushort)(crc & 0xFFFF));
        if (hasHigh)
        {
            WriteU16(raw, 130, (ushort)(crc >> 16));
        }
    }

    internal static int FindFreeBlock(byte[] image, Geometry geometry)
    {
        var descriptorOffset = geometry.GdtOffset;
        var blockBitmap = ReadU32(image, descriptorOffset);
        var bitmapOffset = checked((int)(blockBitmap * (uint)geometry.BlockSize));
        for (var bit = 0; bit < geometry.BlocksPerGroup; bit++)
        {
            var byteIndex = bitmapOffset + bit / 8;
            if ((image[byteIndex] & (1 << (bit % 8))) != 0)
            {
                continue;
            }

            var physical = (int)geometry.FirstDataBlock + bit;
            if (physical > 0 && physical < (int)geometry.BlocksCount)
            {
                return physical;
            }
        }

        throw new InvalidOperationException("No free block found in group zero.");
    }

    internal static void AddExternalXattr(byte[] image, Geometry geometry, uint ino, string suffix, byte[] value,
        bool metadataCsum)
    {
        var block = FindFreeBlock(image, geometry);
        var blockOffset = checked(block * geometry.BlockSize);
        image.AsSpan(blockOffset, geometry.BlockSize).Clear();
        var bytes = image.AsSpan(blockOffset, geometry.BlockSize);
        WriteU32(bytes, 0, 0xEA020000);
        WriteU32(bytes, 4, 1);
        WriteU32(bytes, 8, 1);
        var nameBytes = Encoding.UTF8.GetBytes(suffix);
        var entryLength = (16 + nameBytes.Length + 3) & ~3;
        var valueOffset = 32 + entryLength + 4;
        bytes[32] = (byte)nameBytes.Length;
        bytes[33] = 1;
        WriteU16(bytes, 34, (ushort)valueOffset);
        WriteU32(bytes, 36, 0);
        WriteU32(bytes, 40, (uint)value.Length);
        WriteU32(bytes, 44, 0);
        nameBytes.CopyTo(bytes.Slice(48, nameBytes.Length));
        bytes.Slice(32 + entryLength, 4).Clear();
        value.CopyTo(bytes.Slice(valueOffset));
        if (metadataCsum)
        {
            var seed = Seed(image);
            Span<byte> blockNumber = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(blockNumber, block);
            var crc = Crc32c.Compute(blockNumber, seed);
            crc = Crc32c.Compute(bytes[..16], crc);
            Span<byte> zeros = stackalloc byte[4];
            crc = Crc32c.Compute(zeros, crc);
            crc = Crc32c.Compute(bytes[20..], crc);
            WriteU32(bytes, 16, crc);
        }

        var inodeOffset = InodeOffset(image, geometry, ino);
        WriteU32(image, inodeOffset + 104, (uint)block);
        WriteU16(image, inodeOffset + 118, (ushort)((ulong)block >> 32));
        if (metadataCsum)
        {
            WriteInodeChecksum(image, geometry, ino, Seed(image));
        }
    }

    internal static bool AddHardlink(byte[] image, Geometry geometry, uint directoryInode, string existingName,
        string newName)
    {
        var entry = ReadDirectoryRecords(image, geometry, directoryInode).Single(item => item.Name == existingName);
        var blockOffset = entry.Offset - (entry.Offset % geometry.BlockSize);
        var block = image.AsSpan(blockOffset, geometry.BlockSize);
        var nameBytes = Encoding.UTF8.GetBytes(newName);
        var needed = (8 + nameBytes.Length + 3) & ~3;
        var position = 0;
        while (position + 8 <= block.Length)
        {
            var recLength = ReadU16(block, position + 4);
            if (recLength < 8 || position + recLength > block.Length)
            {
                return false;
            }

            var nameLength = block[position + 6];
            var natural = (8 + nameLength + 3) & ~3;
            if (natural < 8)
            {
                natural = 8;
            }

            if (recLength - natural >= needed)
            {
                var insert = position + natural;
                var ino = ReadU32(block, position);
                var fileType = block[position + 7];
                WriteU16(block, position + 4, (ushort)natural);
                block.Slice(insert, recLength - natural).Clear();
                WriteU32(block, insert, ino);
                WriteU16(block, insert + 4, (ushort)(recLength - natural));
                block[insert + 6] = (byte)nameBytes.Length;
                block[insert + 7] = fileType;
                nameBytes.CopyTo(block.Slice(insert + 8));
                return true;
            }

            position += recLength;
            if (position == block.Length)
            {
                break;
            }
        }

        return false;
    }

    internal static void MutateToSymlink(byte[] image, Geometry geometry, uint ino, string target)
    {
        var raw = ReadInode(image, geometry, ino);
        var targetBytes = Encoding.UTF8.GetBytes(target);
        WriteU16(raw, 0, (ushort)(0xA000 | 0x1FF));
        WriteU32(raw, 32, ReadU32(raw, 32) & ~0x0008_0000u);
        WriteU32(raw, 4, (uint)targetBytes.Length);
        WriteU32(raw, 108, 0);
        WriteU32(raw, 28, 0);
        raw.AsSpan(40, 60).Clear();
        targetBytes.CopyTo(raw.AsSpan(40));
        WriteInode(image, geometry, ino, raw);
    }

    internal static void MutateToSpecial(byte[] image, Geometry geometry, uint ino, ushort mode, uint deviceId)
    {
        var raw = ReadInode(image, geometry, ino);
        WriteU16(raw, 0, mode);
        WriteU32(raw, 4, 0);
        WriteU32(raw, 108, 0);
        WriteU32(raw, 28, 0);
        WriteU32(raw, 32, ReadU32(raw, 32) & ~0x1008_0000u);
        raw.AsSpan(40, 60).Clear();
        if (deviceId != 0)
        {
            WriteU32(raw, 40, deviceId);
        }

        WriteInode(image, geometry, ino, raw);
    }

    internal static void MutateToInlineFile(byte[] image, Geometry geometry, uint ino, byte[] content)
    {
        var raw = ReadInode(image, geometry, ino);
        var extra = ReadU16(raw, 128);
        var xattrStart = 128 + extra;
        var entriesStart = xattrStart + 4;
        var entryLength = (16 + 4 + 3) & ~3;
        var entriesEnd = entriesStart + entryLength + 4;
        var valueLength = Math.Max(0, content.Length - 60);
        var valueOffset = valueLength == 0 ? 0 : entriesEnd - entriesStart;
        if (xattrStart + 4 + entryLength + 4 + valueLength > geometry.InodeSize)
        {
            throw new InvalidOperationException("Inline content exceeds the inode capacity.");
        }

        WriteU16(raw, 0, (ushort)(0x8000 | (ReadU16(raw, 0) & 0x0FFF)));
        WriteU32(raw, 32, (ReadU32(raw, 32) & ~0x0008_0000u) | 0x1000_0000u);
        WriteU32(raw, 4, (uint)content.Length);
        WriteU32(raw, 108, 0);
        WriteU32(raw, 28, 0);
        raw.AsSpan(40, 60).Clear();
        content.AsSpan(0, Math.Min(60, content.Length)).CopyTo(raw.AsSpan(40));
        raw.AsSpan(xattrStart).Clear();
        WriteU32(raw, xattrStart, 0xEA020000);
        var entry = entriesStart;
        raw[entry] = 4;
        raw[entry + 1] = 7;
        WriteU16(raw, entry + 2, (ushort)valueOffset);
        WriteU32(raw, entry + 4, 0);
        WriteU32(raw, entry + 8, (uint)valueLength);
        WriteU32(raw, entry + 12, 0);
        Encoding.ASCII.GetBytes("data").CopyTo(raw.AsSpan(entry + 16, 4));
        raw.AsSpan(entriesEnd - 4, 4).Clear();
        if (valueLength > 0)
        {
            content.AsSpan(60).CopyTo(raw.AsSpan(entriesEnd));
        }

        WriteInode(image, geometry, ino, raw);
    }

    internal static int LocateJournalStart(byte[] image, Geometry geometry)
    {
        var magic = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(magic, UotanStudio.FileSystem.Ext4.Journal.JournalSuperblock.Magic);
        for (var block = 1; block * geometry.BlockSize + geometry.BlockSize <= image.Length; block++)
        {
            if (image.AsSpan(block * geometry.BlockSize, 4).SequenceEqual(magic))
            {
                return block;
            }
        }

        throw new InvalidOperationException("No journal superblock found.");
    }

    internal static void WriteU16(byte[] buffer, int offset, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), value);

    internal static void WriteU16(Span<byte> buffer, int offset, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(offset, 2), value);

    internal static void WriteU32(byte[] buffer, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), value);

    internal static void WriteU32(Span<byte> buffer, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(offset, 4), value);

    internal static ushort ReadU16(byte[] buffer, int offset)
        => BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset, 2));

    internal static ushort ReadU16(ReadOnlySpan<byte> buffer, int offset)
        => BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset, 2));

    internal static uint ReadU32(byte[] buffer, int offset)
        => BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4));

    internal static uint ReadU32(ReadOnlySpan<byte> buffer, int offset)
        => BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4));
}