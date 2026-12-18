using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;

namespace UotanStudio.Tests.Firmware;

internal static class F2fsReadFixture
{
    internal const long BuildTime = 1_700_000_000;

    internal const int BlockSize = 4096;

    internal static string BuildImage(TempDirectory temp, string name, IReadOnlyList<F2fsSloadEntry> entries,
        F2fsPlannerFeature features = F2fsPlannerFeature.ExtraAttr, F2fsSloadOptions? options = null)
    {
        var imagePath = Path.Combine(temp.Path, name + ".img");
        var configuration = new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = 96UL * 1024 * 1024,
            FixedTime = BuildTime,
            Uuid = Guid.Empty,
            VolumeLabel = "probe",
            FakeSeed = true,
            Trimmed = true,
            Features = features,
            Encoding = (features & F2fsPlannerFeature.Casefold) != 0 ? (ushort)1 : (ushort)0,
            EncodingFlags = (features & F2fsPlannerFeature.Casefold) != 0 ? (ushort)1 : (ushort)0,
        };
        F2fsMkfsPlanner.Format(imagePath, configuration);
        var manifest = new F2fsSloadManifest { RootChildren = entries, FixedTime = BuildTime };
        F2fsSloadPlanner.Run(imagePath, manifest, options);
        return imagePath;
    }

    internal static byte[] BuildBytes(TempDirectory temp, string name, IReadOnlyList<F2fsSloadEntry> entries,
        F2fsPlannerFeature features = F2fsPlannerFeature.ExtraAttr, F2fsSloadOptions? options = null)
        => File.ReadAllBytes(BuildImage(temp, name, entries, features, options));

    internal static List<F2fsSloadEntry> PlainEntries() =>
    [
        F2fsSloadEntry.File("hello.txt", "hello f2fs\n"u8, mtime: (uint)BuildTime),
        F2fsSloadEntry.File("large.bin", BuildLargeContent(), mtime: (uint)BuildTime),
        F2fsSloadEntry.Directory("sub", [F2fsSloadEntry.File("inner.txt", "inner content\n"u8, mtime: (uint)BuildTime)], mtime: (uint)BuildTime),
        F2fsSloadEntry.Symlink("link", "hello.txt", mtime: (uint)BuildTime),
    ];

    internal static byte[] BuildLargeContent()
    {
        var unit = Encoding.ASCII.GetBytes("F2FS-READ-0123456789ABCDEF\n");
        var content = new byte[64 * 1024];
        for (var offset = 0; offset < content.Length; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, content.Length - offset);
            unit.AsSpan(0, count).CopyTo(content.AsSpan(offset));
        }

        return content;
    }

    internal static byte[] BuildLargerContent(int blocks)
    {
        var unit = Encoding.ASCII.GetBytes("F2FS-READ-0123456789ABCDEF\n");
        var content = new byte[blocks * BlockSize];
        for (var offset = 0; offset < content.Length; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, content.Length - offset);
            unit.AsSpan(0, count).CopyTo(content.AsSpan(offset));
        }

        return content;
    }

    internal static uint Read32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    internal static void Write32(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);

    internal static void Write64(byte[] data, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(offset), value);

    internal static int CheckpointOffset(byte[] image)
    {
        var superblock = F2fsSuperblock.FromBytes(image.AsSpan(F2fsSuperblock.SuperblockOffset, F2fsSuperblock.SuperblockSize));
        var firstOffset = checked((int)superblock.CpBlkaddr * BlockSize);
        var secondOffset = checked(firstOffset + superblock.BlocksPerSeg * BlockSize);
        var first = TryCheckpointVersion(image, firstOffset);
        var second = TryCheckpointVersion(image, secondOffset);
        return second is not null && (first is null || second > first) ? secondOffset : firstOffset;
    }

    internal static F2fsCheckpoint ActiveCheckpoint(byte[] image)
        => F2fsCheckpoint.FromBytes(image.AsSpan(CheckpointOffset(image), BlockSize));

    internal static F2fsSuperblock Superblock(byte[] image)
        => F2fsSuperblock.FromBytes(image.AsSpan(F2fsSuperblock.SuperblockOffset, F2fsSuperblock.SuperblockSize));

    internal static void RefreshCheckpoint(byte[] image, int checkpointOffset)
    {
        var total = checked((int)Read32(image, checkpointOffset + 136));
        var checksumOffset = checked((int)Read32(image, checkpointOffset + 164));
        var crc = F2fsPlannerChecksum.CheckpointChecksum(image.AsSpan(checkpointOffset, BlockSize));
        Write32(image, checkpointOffset + checksumOffset, crc);
        image.AsSpan(checkpointOffset, BlockSize).CopyTo(image.AsSpan(checkpointOffset + (total - 1) * BlockSize));
    }

    internal static void PatchCheckpointFlags(byte[] image, uint clearMask, uint setMask)
    {
        var offset = CheckpointOffset(image);
        var flags = Read32(image, offset + 132);
        Write32(image, offset + 132, (flags & ~clearMask) | setMask);
        RefreshCheckpoint(image, offset);
    }

    internal static void PatchCheckpointField(byte[] image, int fieldOffsetInCheckpoint, uint value)
    {
        var offset = CheckpointOffset(image);
        Write32(image, offset + fieldOffsetInCheckpoint, value);
        RefreshCheckpoint(image, offset);
    }

    internal static void PatchFeature(byte[] image, uint featureMask)
    {
        var offset = F2fsSuperblock.SuperblockOffset + 2180;
        Write32(image, offset, Read32(image, offset) | featureMask);
    }

    internal static uint NodeBlockOf(byte[] image, string path)
    {
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var entry = parser.ListFiles().Single(item => item.Path == path);
        return parser.ReadNodeBlockAddress(entry.Inode);
    }

    internal static F2fsInode ReadInodeAt(byte[] image, uint blockAddress)
        => F2fsInode.FromBytes(image.AsSpan(checked((int)blockAddress * BlockSize), BlockSize), (Superblock(image).Feature & F2fsSuperblock.FeatureFlexibleInlineXattr) != 0);

    internal static void PatchInodeMode(byte[] image, uint blockAddress, ushort mode)
        => BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(checked((int)blockAddress * BlockSize)), mode);

    internal static void PatchInodeFlags(byte[] image, uint blockAddress, uint flags)
        => Write32(image, checked((int)blockAddress * BlockSize + 80), flags);

    internal static void PatchInodeAlgorithm(byte[] image, uint blockAddress, byte algorithm)
        => image[checked((int)blockAddress * BlockSize + 392)] = algorithm;

    internal static uint WarmNodeNextFreeBlock(byte[] image)
    {
        var superblock = Superblock(image);
        var checkpoint = ActiveCheckpoint(image);
        var segno = checkpoint.CurNodeSegno[1];
        var blkoff = checkpoint.CurNodeBlkoff[1];
        return checked(superblock.MainBlkaddr + segno * (uint)superblock.BlocksPerSeg + blkoff);
    }

    internal static void WriteRollForwardNode(byte[] image, uint blockAddress, ulong cpVersion, uint flag, uint nextBlock)
    {
        var offset = checked((int)blockAddress * BlockSize);
        image.AsSpan(offset, BlockSize).Clear();
        Write32(image, offset + 4072, 3);
        Write32(image, offset + 4076, 3);
        Write32(image, offset + 4080, flag);
        Write64(image, offset + 4084, cpVersion);
        Write32(image, offset + 4092, nextBlock);
    }

    internal static void InsertOrphanBlock(byte[] image, uint orphanIno)
    {
        var offset = CheckpointOffset(image);
        var superblock = Superblock(image);
        var checkpoint = F2fsCheckpoint.FromBytes(image.AsSpan(offset, BlockSize));
        var total = checked((int)checkpoint.CpPackTotalBlockCount);
        var insertBlock = checked(1 + (int)superblock.CpPayload);
        for (var index = total - 1; index >= insertBlock; index--)
        {
            image.AsSpan(offset + index * BlockSize, BlockSize).CopyTo(image.AsSpan(offset + (index + 1) * BlockSize, BlockSize));
        }

        var orphanOffset = offset + insertBlock * BlockSize;
        image.AsSpan(orphanOffset, BlockSize).Clear();
        Write32(image, orphanOffset, orphanIno);
        Write32(image, orphanOffset + 4088, 1);
        Write32(image, offset + 136, (uint)(total + 1));
        Write32(image, offset + 140, checkpoint.CpPackStartSum + 1);
        Write32(image, offset + 132, checkpoint.CkptFlags | F2fsCheckpoint.FlagOrphanPresent);
        RefreshCheckpoint(image, offset);
    }

    internal static void PatchMultiDevice(byte[] image)
    {
        var deviceOffset = F2fsSuperblock.SuperblockOffset + 2201 + F2fsSuperblock.DeviceEntrySize;
        image[deviceOffset] = (byte)'x';
        Write32(image, deviceOffset + F2fsSuperblock.DevicePathLength, 1);
    }

    internal static bool EntryExists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ulong? TryCheckpointVersion(byte[] image, int offset)
    {
        if (offset < 0 || offset + BlockSize > image.Length)
        {
            return null;
        }

        try
        {
            var block = image.AsSpan(offset, BlockSize);
            var checksumOffset = checked((int)Read32(image, offset + 164));
            if (checksumOffset is < 192 or > 4092)
            {
                return null;
            }

            var crc = F2fsPlannerChecksum.CheckpointChecksum(block);
            if (crc != Read32(image, offset + checksumOffset))
            {
                return null;
            }

            var total = checked((int)Read32(image, offset + 136));
            if (total <= 2 || offset + total * BlockSize > image.Length)
            {
                return null;
            }

            var version = BinaryPrimitives.ReadUInt64LittleEndian(block);
            var trailer = BinaryPrimitives.ReadUInt64LittleEndian(image.AsSpan(offset + (total - 1) * BlockSize));
            return trailer == version ? version : null;
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}