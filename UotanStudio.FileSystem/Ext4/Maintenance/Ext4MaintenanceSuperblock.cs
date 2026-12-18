using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceSuperblock
{
    private readonly byte[] data;

    internal Ext4MaintenanceSuperblock(byte[] data)
    {
        if (data.Length != Ext4MaintenanceConstants.SuperblockSize)
        {
            throw new ArgumentException("A superblock buffer must be 1024 bytes.", nameof(data));
        }

        this.data = data;
    }

    internal static Ext4MaintenanceSuperblock Parse(ReadOnlySpan<byte> imagePrefix)
    {
        if (imagePrefix.Length < Ext4MaintenanceConstants.SuperblockOffset + Ext4MaintenanceConstants.SuperblockSize)
        {
            throw new FileSystemCorruptedException("Image is too small to contain an ext4 superblock.");
        }

        var block = imagePrefix.Slice(Ext4MaintenanceConstants.SuperblockOffset, Ext4MaintenanceConstants.SuperblockSize).ToArray();
        var superblock = new Ext4MaintenanceSuperblock(block);
        if (superblock.Magic != Ext4MaintenanceConstants.SuperblockMagic)
        {
            throw new FileSystemCorruptedException($"Invalid ext4 superblock magic 0x{superblock.Magic:X4}.");
        }

        return superblock;
    }

    internal byte[] Buffer => data;

    internal ReadOnlySpan<byte> RawSpan => data;

    internal Ext4MaintenanceSuperblock Clone() => new((byte[])data.Clone());

    internal uint InodesCount
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x00));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x00), value);
    }

    internal ulong BlocksCount
    {
        get => ((ulong)BlocksCountHigh << 32) | BlocksCountLow;
        set
        {
            BlocksCountLow = (uint)value;
            BlocksCountHigh = (uint)(value >> 32);
        }
    }

    internal uint BlocksCountLow
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x04));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x04), value);
    }

    internal uint BlocksCountHigh
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x150));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x150), value);
    }

    internal ulong ReservedBlocksCount
    {
        get => ((ulong)ReservedBlocksCountHigh << 32) | ReservedBlocksCountLow;
        set
        {
            ReservedBlocksCountLow = (uint)value;
            ReservedBlocksCountHigh = (uint)(value >> 32);
        }
    }

    internal uint ReservedBlocksCountLow
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x08));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x08), value);
    }

    internal uint ReservedBlocksCountHigh
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x154));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x154), value);
    }

    internal ulong FreeBlocksCount
    {
        get => ((ulong)FreeBlocksCountHigh << 32) | FreeBlocksCountLow;
        set
        {
            FreeBlocksCountLow = (uint)value;
            FreeBlocksCountHigh = (uint)(value >> 32);
        }
    }

    internal uint FreeBlocksCountLow
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x0C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x0C), value);
    }

    internal uint FreeBlocksCountHigh
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x158));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x158), value);
    }

    internal uint FreeInodesCount
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x10));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x10), value);
    }

    internal uint FirstDataBlock
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x14));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x14), value);
    }

    internal uint LogBlockSize
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x18));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x18), value);
    }

    internal uint LogClusterSize
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x1C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x1C), value);
    }

    internal uint BlocksPerGroup
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x20));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x20), value);
    }

    internal uint ClustersPerGroup
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x24));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x24), value);
    }

    internal uint InodesPerGroup
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x28));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x28), value);
    }

    internal ushort Magic
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x38));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x38), value);
    }

    internal uint State
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x3A));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x3A), (ushort)value);
    }

    internal uint Errors
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x3C));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x3C), (ushort)value);
    }

    internal uint RevLevel
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x4C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x4C), value);
    }

    internal uint FirstIno
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x54));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x54), value);
    }

    internal int InodeSize => RevLevel == 0
        ? 128
        : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x58)) is var value && value != 0 ? value : 256;

    internal ushort InodeSizeField
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x58));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x58), value);
    }

    internal ushort BlockGroupNumber
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x5A));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x5A), value);
    }

    internal uint FeatureCompat
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x5C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x5C), value);
    }

    internal uint FeatureIncompat
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x60));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x60), value);
    }

    internal uint FeatureRoCompat
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x64));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x64), value);
    }

    internal ReadOnlySpan<byte> UuidSpan => data.AsSpan(0x68, 16);

    internal byte[] Uuid => data.AsSpan(0x68, 16).ToArray();

    internal string VolumeName => DecodeString(0x78, 16);

    internal string LastMountedPath => DecodeString(0x88, 64);

    internal ushort ReservedGdtBlocks
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0xCE));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0xCE), value);
    }

    internal uint JournalInum
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0xE0));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0xE0), value);
    }

    internal uint JournalDev
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0xE4));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0xE4), value);
    }

    internal uint LastOrphan
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0xE8));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0xE8), value);
    }

    internal byte DefHashVersion
    {
        get => data[0xFC];
        set => data[0xFC] = value;
    }

    internal int EffectiveDescriptorSize => RevLevel == 0
        ? 32
        : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0xFE)) is var value && value != 0 ? value : 32;

    internal ushort DescriptorSizeField
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0xFE));
        set => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0xFE), value);
    }

    internal uint FirstMetaBg
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x104));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x104), value);
    }

    internal uint BackupGroup1
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x24C));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x24C), value);
    }

    internal uint BackupGroup2
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x250));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x250), value);
    }

    internal uint ChecksumSeed
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x270));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x270), value);
    }

    internal uint OrphanFileInum
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x280));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x280), value);
    }

    internal uint Checksum
    {
        get => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x3FC));
        set => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x3FC), value);
    }

    internal long BlockSize => 1024L << (int)LogBlockSize;

    internal bool HasSparseSuper => (FeatureRoCompat & Ext4MaintenanceConstants.RoCompatSparseSuper) != 0;

    internal bool HasSparseSuper2 => (FeatureCompat & Ext4MaintenanceConstants.CompatSparseSuper2) != 0;

    internal bool HasGdtCsum => (FeatureRoCompat & Ext4MaintenanceConstants.RoCompatGdtCsum) != 0;

    internal bool HasMetadataCsum => (FeatureRoCompat & Ext4MaintenanceConstants.RoCompatMetadataCsum) != 0;

    internal bool Has64Bit => (FeatureIncompat & Ext4MaintenanceConstants.Incompat64Bit) != 0;

    internal bool HasJournal => (FeatureCompat & Ext4MaintenanceConstants.CompatHasJournal) != 0;

    internal bool HasResizeInode => (FeatureCompat & Ext4MaintenanceConstants.CompatResizeInode) != 0;

    internal bool HasOrphanFile => (FeatureCompat & Ext4MaintenanceConstants.CompatOrphanFile) != 0;

    internal bool HasBigalloc => (FeatureRoCompat & Ext4MaintenanceConstants.RoCompatBigalloc) != 0;

    internal bool HasMetaBg => (FeatureIncompat & Ext4MaintenanceConstants.IncompatMetaBg) != 0;

    internal bool HasFlexBg => (FeatureIncompat & Ext4MaintenanceConstants.IncompatFlexBg) != 0;

    internal bool UsesChecksumSeed => (FeatureIncompat & Ext4MaintenanceConstants.IncompatCsumSeed) != 0;

    internal uint ComputeMetadataChecksum() => Ext4MaintenanceChecksums.SuperblockMetadata(data);

    internal void UpdateMetadataChecksum()
    {
        if (HasMetadataCsum)
        {
            Checksum = ComputeMetadataChecksum();
        }
    }

    internal Ext4MaintenanceSuperblock CloneForBackup(int groupNumber)
    {
        var copy = Clone();
        copy.BlockGroupNumber = (ushort)groupNumber;
        copy.UpdateMetadataChecksum();
        return copy;
    }

    internal bool GroupHasSuper(int group)
    {
        if (group == 0)
        {
            return true;
        }

        if (HasSparseSuper2)
        {
            return group == BackupGroup1 || group == BackupGroup2;
        }

        if (!HasSparseSuper)
        {
            return true;
        }

        if (group is 1 or 3 or 5 or 7)
        {
            return true;
        }

        foreach (var root in new[] { 3, 5, 7 })
        {
            var value = root;
            while (value < group && value <= int.MaxValue / root)
            {
                value *= root;
            }

            if (value == group)
            {
                return true;
            }
        }

        return false;
    }

    private string DecodeString(int offset, int length)
    {
        var span = data.AsSpan(offset, length);
        var end = span.IndexOf((byte)0);
        if (end >= 0)
        {
            span = span[..end];
        }

        return Encoding.UTF8.GetString(span);
    }
}