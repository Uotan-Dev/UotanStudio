using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Mutable in-memory model of an ext4 block group descriptor, including the 64-bit extension fields.
/// <para>ext4 块组描述符的可变内存模型，包含 64 位扩展字段。</para></summary>
internal sealed class Ext4PlannerGroupDescriptor
{
    public uint BlockBitmapLow { get; set; }
    public uint BlockBitmapHigh { get; set; }
    public long BlockBitmap
    {
        get => ((long)BlockBitmapHigh << 32) | BlockBitmapLow;
        set
        {
            BlockBitmapLow = (uint)value;
            BlockBitmapHigh = (uint)(value >> 32);
        }
    }
    public uint InodeBitmapLow { get; set; }
    public uint InodeBitmapHigh { get; set; }
    public long InodeBitmap
    {
        get => ((long)InodeBitmapHigh << 32) | InodeBitmapLow;
        set
        {
            InodeBitmapLow = (uint)value;
            InodeBitmapHigh = (uint)(value >> 32);
        }
    }
    public uint InodeTableLow { get; set; }
    public uint InodeTableHigh { get; set; }
    public long InodeTable
    {
        get => ((long)InodeTableHigh << 32) | InodeTableLow;
        set
        {
            InodeTableLow = (uint)value;
            InodeTableHigh = (uint)(value >> 32);
        }
    }
    public ushort FreeBlocksCountLow { get; set; }
    public ushort FreeBlocksCountHigh { get; set; }
    public long FreeBlocksCount
    {
        get => ((long)FreeBlocksCountHigh << 16) | FreeBlocksCountLow;
        set
        {
            FreeBlocksCountLow = (ushort)value;
            FreeBlocksCountHigh = (ushort)(value >> 16);
        }
    }
    public ushort FreeInodesCountLow { get; set; }
    public ushort FreeInodesCountHigh { get; set; }
    public long FreeInodesCount
    {
        get => ((long)FreeInodesCountHigh << 16) | FreeInodesCountLow;
        set
        {
            FreeInodesCountLow = (ushort)value;
            FreeInodesCountHigh = (ushort)(value >> 16);
        }
    }
    public ushort UsedDirsCountLow { get; set; }
    public ushort UsedDirsCountHigh { get; set; }
    public long UsedDirsCount
    {
        get => ((long)UsedDirsCountHigh << 16) | UsedDirsCountLow;
        set
        {
            UsedDirsCountLow = (ushort)value;
            UsedDirsCountHigh = (ushort)(value >> 16);
        }
    }
    public ushort Flags { get; set; }
    public uint ExcludeBitmapLow { get; set; }
    public uint ExcludeBitmapHigh { get; set; }
    public ushort BlockBitmapCsumLow { get; set; }
    public ushort BlockBitmapCsumHigh { get; set; }
    public ushort InodeBitmapCsumLow { get; set; }
    public ushort InodeBitmapCsumHigh { get; set; }
    public ushort ItableUnusedLow { get; set; }
    public ushort ItableUnusedHigh { get; set; }
    public ushort Checksum { get; set; }
    public uint Reserved { get; set; }

    public long ItableUnused
    {
        get => ((long)ItableUnusedHigh << 16) | ItableUnusedLow;
        set
        {
            ItableUnusedLow = (ushort)value;
            ItableUnusedHigh = (ushort)(value >> 16);
        }
    }

    public void WriteTo(Span<byte> dest, int descSize)
    {
        dest[..descSize].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x00..], BlockBitmapLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x04..], InodeBitmapLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x08..], InodeTableLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x0C..], FreeBlocksCountLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x0E..], FreeInodesCountLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x10..], UsedDirsCountLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x12..], Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x14..], ExcludeBitmapLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x18..], BlockBitmapCsumLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x1A..], InodeBitmapCsumLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x1C..], ItableUnusedLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x1E..], Checksum);
        if (descSize > Ext4PlannerConstants.DescSize64 - 4)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x20..], BlockBitmapHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x24..], InodeBitmapHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x28..], InodeTableHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x2C..], FreeBlocksCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x2E..], FreeInodesCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x30..], UsedDirsCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x32..], ItableUnusedHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x34..], ExcludeBitmapHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x38..], BlockBitmapCsumHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x3A..], InodeBitmapCsumHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x3C..], Reserved);
        }
        else if (descSize > Ext4PlannerConstants.DescSize32)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x20..], BlockBitmapHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x24..], InodeBitmapHigh);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x28..], InodeTableHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x2C..], FreeBlocksCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x2E..], FreeInodesCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x30..], UsedDirsCountHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x32..], ItableUnusedHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x38..], BlockBitmapCsumHigh);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x3A..], InodeBitmapCsumHigh);
        }
    }
}