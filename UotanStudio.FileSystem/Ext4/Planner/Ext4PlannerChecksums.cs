using System.Buffers.Binary;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Checksum helpers shared by the planner metadata writers.
/// <para>规划器元数据写入共用的校验和辅助。</para></summary>
internal static class Ext4PlannerChecksums
{
    /// <summary>Computes the CRC16 group descriptor checksum over UUID, group and descriptor bytes.
    /// <para>基于 UUID、块组号与描述符字节计算 CRC16 块组描述符校验和。</para></summary>
    public static ushort GroupDescriptorChecksum(int group, ReadOnlySpan<byte> descriptor, int descSize, ReadOnlySpan<byte> uuid)
    {
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(groupBytes, group);
        var crc = UotanStudio.Hash.Crc16Arc.Crc16Arc.Compute(uuid[..16], 0xFFFF);
        crc = UotanStudio.Hash.Crc16Arc.Crc16Arc.Compute(groupBytes, crc);
        crc = UotanStudio.Hash.Crc16Arc.Crc16Arc.Compute(descriptor[..0x1E], crc);
        if (0x20 < descSize)
        {
            crc = UotanStudio.Hash.Crc16Arc.Crc16Arc.Compute(descriptor[0x20..descSize], crc);
        }

        return crc;
    }

    /// <summary>Computes the CRC32C group descriptor checksum stored in the low 16 bits of the checksum field.
    /// <para>计算存储在校验和字段低 16 位的 CRC32C 块组描述符校验和。</para></summary>
    public static ushort GroupDescriptorMetadataChecksum(int group, ReadOnlySpan<byte> descriptor, int descSize, uint csumSeed)
    {
        Span<byte> copy = stackalloc byte[Ext4PlannerConstants.DescSize64];
        copy.Clear();
        descriptor[..descSize].CopyTo(copy);
        copy[0x1E] = 0;
        copy[0x1F] = 0;
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(groupBytes, (uint)group);
        var crc = Crc32c.Compute(groupBytes, csumSeed);
        crc = Crc32c.Compute(copy[..descSize], crc);
        return (ushort)(crc & 0xFFFF);
    }

    /// <summary>Computes and writes the metadata checksum of one inode image in place.
    /// <para>就地计算并写入一个 inode 镜像的元数据校验和。</para></summary>
    public static void SetInodeChecksum(Span<byte> inodeBytes, int inodeSize, uint inodeNumber, uint csumSeed)
    {
        if (inodeSize < 128 || inodeBytes.Length < inodeSize)
        {
            return;
        }

        var extraIsize = inodeSize >= 160 ? BinaryPrimitives.ReadUInt16LittleEndian(inodeBytes[0x80..]) : (ushort)0;
        var hasHigh = inodeSize > 128 && extraIsize >= 4;
        BinaryPrimitives.WriteUInt16LittleEndian(inodeBytes[0x7C..], 0);
        if (hasHigh)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(inodeBytes[0x82..], 0);
        }

        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc32c.Compute(word, csumSeed);
        crc = Crc32c.Compute(inodeBytes.Slice(0x64, 4), crc);
        crc = Crc32c.Compute(inodeBytes[..inodeSize], crc);
        BinaryPrimitives.WriteUInt16LittleEndian(inodeBytes[0x7C..], (ushort)(crc & 0xFFFF));
        if (hasHigh)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(inodeBytes[0x82..], (ushort)(crc >> 16));
        }
    }

    /// <summary>Computes the CRC32C superblock checksum over the first 1020 bytes with the initial seed.
    /// <para>以初始种子对前 1020 字节计算 CRC32C 超级块校验和。</para></summary>
    public static uint SuperblockChecksum(ReadOnlySpan<byte> superblockBytes) => Crc32c.Compute(superblockBytes[..0x3FC], 0xFFFFFFFFu);

    /// <summary>Computes the CRC32C checksum of one bitmap.
    /// <para>计算一个位图的 CRC32C 校验和。</para></summary>
    public static uint BitmapChecksum(ReadOnlySpan<byte> bitmap, int size, uint csumSeed) => Crc32c.Compute(bitmap[..size], csumSeed);
}