using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceInode
{
    private readonly byte[] data;

    internal Ext4MaintenanceInode(byte[] data)
    {
        this.data = data;
    }

    internal byte[] Buffer => data;

    internal ReadOnlySpan<byte> RawSpan => data;

    internal static Ext4MaintenanceInode Parse(ReadOnlySpan<byte> source) => new(source.ToArray());

    internal Ext4MaintenanceInode Clone() => new((byte[])data.Clone());

    internal ushort Mode
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x00));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x00), value);
    }

    internal uint Uid
    {
        get => (uint)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x02))
            | ((uint)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x78)) << 16);
        set
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x02), (ushort)value);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x78), (ushort)(value >> 16));
        }
    }

    internal uint Gid
    {
        get => (uint)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x18))
            | ((uint)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x7A)) << 16);
        set
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x18), (ushort)value);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x7A), (ushort)(value >> 16));
        }
    }

    internal long Size
    {
        get => ((long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x6C)) << 32)
            | BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x04));
        set
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x04), (uint)value);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x6C), (uint)(value >> 32));
        }
    }

    internal uint AccessTime
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x08));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x08), value);
    }

    internal uint ChangeTime
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x0C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x0C), value);
    }

    internal uint ModificationTime
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x10));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x10), value);
    }

    internal uint DeletionTime
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x14));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x14), value);
    }

    internal ushort LinksCount
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x1A));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x1A), value);
    }

    internal long Blocks512
    {
        get => ((long)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x74)) << 32)
            | BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x1C));
        set
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x1C), (uint)value);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x74), (ushort)(value >> 32));
        }
    }

    internal uint Flags
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x20));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x20), value);
    }

    internal ReadOnlySpan<byte> BlockArea => data.AsSpan(0x28, 60);

    internal Span<byte> BlockAreaSpan => data.AsSpan(0x28, 60);

    internal uint Generation
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x64));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x64), value);
    }

    internal long FileAcl
    {
        get => ((long)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x76)) << 32)
            | BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x68));
        set
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x68), (uint)value);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x76), (ushort)(value >> 32));
        }
    }

    internal ushort ExtraIsize
    {
        get => data.Length >= 0x82 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x80)) : (ushort)0;
        set
        {
            if (data.Length >= 0x82)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x80), value);
            }
        }
    }

    internal ushort ChecksumLo
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x7C));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x7C), value);
    }

    internal ushort ChecksumHi
    {
        get => data.Length >= 0x84 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x82)) : (ushort)0;
        set
        {
            if (data.Length >= 0x84)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x82), value);
            }
        }
    }

    internal uint ProjectId
    {
        get => data.Length >= 0xA0 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x9C)) : 0;
        set
        {
            if (data.Length >= 0xA0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x9C), value);
            }
        }
    }

    internal bool HasHighChecksum => data.Length > 128 && ExtraIsize >= 4;

    internal bool HasExtents => (Flags & Ext4MaintenanceConstants.InodeFlagExtents) != 0;

    internal bool HasInlineData => (Flags & Ext4MaintenanceConstants.InodeFlagInlineData) != 0;

    internal bool IsIndexedDirectory => (Flags & Ext4MaintenanceConstants.InodeFlagIndex) != 0;

    internal bool IsDirectory => (Mode & Ext4MaintenanceConstants.ModeFormatMask) == Ext4MaintenanceConstants.ModeDirectory;

    internal bool IsRegularFile => (Mode & Ext4MaintenanceConstants.ModeFormatMask) == Ext4MaintenanceConstants.ModeRegularFile;

    internal bool IsSymlink => (Mode & Ext4MaintenanceConstants.ModeFormatMask) == Ext4MaintenanceConstants.ModeSymbolicLink;

    internal bool IsFastSymlink => IsSymlink && !HasExtents && !HasInlineData && Size < 60;

    internal bool IsValidType => Ext4MaintenanceConstants.IsValidModeType(Mode);

    internal bool IsEmpty => data.AsSpan(0, Math.Min(128, data.Length)).IndexOfAnyExcept((byte)0) < 0;

    internal bool VerifyChecksum(uint seed, uint inodeNumber)
    {
        var calculated = Ext4MaintenanceChecksums.Inode(seed, inodeNumber, Generation, data);
        var stored = ChecksumLo;
        if (HasHighChecksum)
        {
            stored |= (ushort)(ChecksumHi << 16);
            return stored == calculated;
        }

        return stored == (calculated & 0xFFFF);
    }

    internal void UpdateChecksum(uint seed, uint inodeNumber)
    {
        var calculated = Ext4MaintenanceChecksums.Inode(seed, inodeNumber, Generation, data);
        ChecksumLo = (ushort)calculated;
        if (HasHighChecksum)
        {
            ChecksumHi = (ushort)(calculated >> 16);
        }
    }

    internal void ClearForReuse()
    {
        data.AsSpan().Clear();
    }
}