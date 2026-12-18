using System.Buffers.Binary;
using UotanStudio.Hash.Crc16Arc;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal static class Ext4MaintenanceChecksums
{
    internal static uint CsumSeed(byte[] uuid, bool useCsumSeedFeature, uint checksumSeed)
    {
        if (useCsumSeedFeature)
        {
            return checksumSeed;
        }

        return Crc32c.Compute(uuid.AsSpan(0, 16), Crc32c.InitialSeed);
    }

    internal static ushort GroupDescriptorLegacy(int group, ReadOnlySpan<byte> descriptor, int descriptorSize, ReadOnlySpan<byte> uuid)
    {
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(groupBytes, group);
        var crc = Crc16Arc.Compute(uuid[..16], 0xFFFF);
        crc = Crc16Arc.Compute(groupBytes, crc);
        crc = Crc16Arc.Compute(descriptor[..0x1E], crc);
        if (0x20 < descriptorSize)
        {
            crc = Crc16Arc.Compute(descriptor[0x20..descriptorSize], crc);
        }

        return crc;
    }

    internal static ushort GroupDescriptorMetadata(uint seed, int group, ReadOnlySpan<byte> descriptor, int descriptorSize)
    {
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(groupBytes, group);
        var copy = descriptor[..descriptorSize].ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(0x1E), 0);
        var crc = Crc32c.Compute(groupBytes, seed);
        crc = Crc32c.Compute(copy, crc);
        return (ushort)(crc & 0xFFFF);
    }

    internal static uint SuperblockMetadata(ReadOnlySpan<byte> raw)
        => Crc32c.Compute(raw[..1020], Crc32c.InitialSeed);

    internal static uint Inode(uint seed, uint inodeNumber, uint generation, ReadOnlySpan<byte> raw)
    {
        var copy = raw.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(0x7C), 0);
        var hasHigh = raw.Length > 128 && BinaryPrimitives.ReadUInt16LittleEndian(raw[0x80..]) >= 4;
        if (hasHigh)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(0x82), 0);
        }

        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc32c.Compute(word, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        crc = Crc32c.Compute(copy, crc);
        return hasHigh ? crc : (crc & 0xFFFF);
    }

    internal static uint ExtentBlock(uint seed, uint inodeNumber, uint generation, ReadOnlySpan<byte> block, int length)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc32c.Compute(word, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        return Crc32c.Compute(block[..length], crc);
    }

    internal static uint DirectoryBlock(uint seed, uint inodeNumber, uint generation, ReadOnlySpan<byte> block, int contentLength)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc32c.Compute(word, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc32c.Compute(word, crc);
        return Crc32c.Compute(block[..contentLength], crc);
    }

    internal static uint XattrBlock(uint seed, long blockNumber, ReadOnlySpan<byte> block)
    {
        Span<byte> numberBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(numberBytes, blockNumber);
        var copy = block.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(Ext4MaintenanceConstants.XattrBlockChecksumOffset), 0);
        var crc = Crc32c.Compute(numberBytes, seed);
        return Crc32c.Compute(copy, crc);
    }

    internal static uint Bitmap(uint seed, ReadOnlySpan<byte> bitmap)
        => Crc32c.Compute(bitmap, seed);
}