using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceGroupDescriptor
{
    private readonly byte[] data;
    private readonly int descriptorSize;

    internal Ext4MaintenanceGroupDescriptor(byte[] data, int descriptorSize)
    {
        this.data = data;
        this.descriptorSize = descriptorSize;
    }

    internal byte[] Buffer => data;

    internal ReadOnlySpan<byte> RawSpan => data.AsSpan(0, descriptorSize);

    internal long BlockBitmap
    {
        get => ReadCombined(0x00, 0x20);
        set => WriteCombined(0x00, 0x20, value);
    }

    internal long InodeBitmap
    {
        get => ReadCombined(0x04, 0x24);
        set => WriteCombined(0x04, 0x24, value);
    }

    internal long InodeTable
    {
        get => ReadCombined(0x08, 0x28);
        set => WriteCombined(0x08, 0x28, value);
    }

    internal long FreeBlocksCount
    {
        get => ReadCount(0x0C, 0x2C);
        set => WriteCount(0x0C, 0x2C, value);
    }

    internal long FreeInodesCount
    {
        get => ReadCount(0x0E, 0x2E);
        set => WriteCount(0x0E, 0x2E, value);
    }

    internal long UsedDirsCount
    {
        get => ReadCount(0x10, 0x30);
        set => WriteCount(0x10, 0x30, value);
    }

    internal ushort Flags
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x12));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x12), value);
    }

    internal long ExcludeBitmap
    {
        get => ReadCombined(0x14, 0x34);
        set => WriteCombined(0x14, 0x34, value);
    }

    internal uint BlockBitmapChecksum
    {
        get => ReadChecksum(0x18, 0x38);
        set => WriteChecksum(0x18, 0x38, value);
    }

    internal uint InodeBitmapChecksum
    {
        get => ReadChecksum(0x1A, 0x3A);
        set => WriteChecksum(0x1A, 0x3A, value);
    }

    internal long ItableUnused
    {
        get => ReadCount(0x1C, 0x32);
        set => WriteCount(0x1C, 0x32, value);
    }

    internal ushort Checksum
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x1E));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x1E), value);
    }

    internal uint Reserved
    {
        get => descriptorSize >= 64 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x3C)) : 0;
        set
        {
            if (descriptorSize >= 64)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x3C), value);
            }
        }
    }

    internal void UpdateChecksum(Ext4MaintenanceSuperblock superblock, int group, uint checksumSeed)
    {
        if (superblock.HasMetadataCsum)
        {
            Checksum = Ext4MaintenanceChecksums.GroupDescriptorMetadata(checksumSeed, group, RawSpan, descriptorSize);
        }
        else if (superblock.HasGdtCsum)
        {
            Checksum = Ext4MaintenanceChecksums.GroupDescriptorLegacy(group, RawSpan, descriptorSize, superblock.UuidSpan);
        }
    }

    internal bool VerifyChecksum(Ext4MaintenanceSuperblock superblock, int group, uint checksumSeed)
    {
        if (superblock.HasMetadataCsum)
        {
            return Checksum == Ext4MaintenanceChecksums.GroupDescriptorMetadata(checksumSeed, group, RawSpan, descriptorSize);
        }

        if (superblock.HasGdtCsum)
        {
            return Checksum == Ext4MaintenanceChecksums.GroupDescriptorLegacy(group, RawSpan, descriptorSize, superblock.UuidSpan);
        }

        return true;
    }

    private long ReadCombined(int lowOffset, int highOffset)
    {
        var low = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(lowOffset));
        if (descriptorSize < 64)
        {
            return low;
        }

        var high = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(highOffset));
        return ((long)high << 32) | low;
    }

    private void WriteCombined(int lowOffset, int highOffset, long value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(lowOffset), (uint)value);
        if (descriptorSize >= 64)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(highOffset), (uint)(value >> 32));
        }
    }

    private long ReadCount(int lowOffset, int highOffset)
    {
        var low = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(lowOffset));
        if (descriptorSize < 64)
        {
            return low;
        }

        var high = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(highOffset));
        return ((long)high << 16) | low;
    }

    private void WriteCount(int lowOffset, int highOffset, long value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(lowOffset), (ushort)value);
        if (descriptorSize >= 64)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(highOffset), (ushort)(value >> 16));
        }
    }

    private uint ReadChecksum(int lowOffset, int highOffset)
    {
        var low = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(lowOffset));
        if (descriptorSize < 64)
        {
            return low;
        }

        var high = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(highOffset));
        return ((uint)high << 16) | low;
    }

    private void WriteChecksum(int lowOffset, int highOffset, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(lowOffset), (ushort)value);
        if (descriptorSize >= 64)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(highOffset), (ushort)(value >> 16));
        }
    }
}