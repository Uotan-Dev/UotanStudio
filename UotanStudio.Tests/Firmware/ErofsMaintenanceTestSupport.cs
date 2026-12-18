using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Tests.TestInfrastructure;

namespace UotanStudio.Tests.Firmware;

internal static class ErofsMaintenanceTestSupport
{
    internal const ulong BuildTime = 1_700_000_000UL;

    internal static readonly DateTime BuildStamp = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;

    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

    internal static ErofsOptions DefaultOptions() => new() { BuildTime = BuildTime };

    internal static void PrepareSource(string sourceDirectory)
    {
        Directory.CreateDirectory(Path.Combine(sourceDirectory, "dir", "sub"));
        File.WriteAllText(Path.Combine(sourceDirectory, "a.txt"), "alpha", Utf8WithoutBom);
        File.WriteAllBytes(Path.Combine(sourceDirectory, "dir", "b.bin"),
            Enumerable.Range(0, 5000).Select(index => (byte)(index * 31)).ToArray());
        File.WriteAllText(Path.Combine(sourceDirectory, "dir", "sub", "c.txt"),
            string.Concat(Enumerable.Repeat("compress me ", 2000)), Utf8WithoutBom);
        StampTree(sourceDirectory);
    }

    internal static void StampTree(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, BuildStamp);
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(directory, BuildStamp);
        }

        Directory.SetLastWriteTimeUtc(root, BuildStamp);
    }

    internal static byte[] BuildImage(TempDirectory temp, Action<ErofsOptions>? configure = null)
    {
        var sourceDirectory = Path.Combine(temp.Path, "src-" + Guid.NewGuid().ToString("N"));
        PrepareSource(sourceDirectory);
        var options = DefaultOptions();
        configure?.Invoke(options);
        return InMemoryImage.Erofs(sourceDirectory, options);
    }

    internal static string WriteImage(TempDirectory temp, byte[] image, string name = "image.erofs")
    {
        var path = Path.Combine(temp.Path, name);
        File.WriteAllBytes(path, image);
        return path;
    }

    internal static ErofsSuperblock Superblock(byte[] image) => ErofsSuperblock.FromImage(image);

    internal static int InodeOffset(byte[] image, ulong nid)
        => checked((int)ErofsSuperblock.FromImage(image).GetInodeOffset(nid));

    internal static int RootInodeOffset(byte[] image)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        return checked((int)superblock.GetInodeOffset(superblock.RootNid64));
    }

    internal static ErofsInode ReadInode(byte[] image, ulong nid)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        var offset = checked((int)superblock.GetInodeOffset(nid));
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset, 2));
        var size = (advise & ErofsInode.FlagExtended) != 0 ? ErofsInode.ExtendedSize : ErofsInode.CompactSize;
        return ErofsInode.FromBytes(image.AsSpan(offset, size), nid, superblock.BlockSizeBits);
    }

    internal static string RootDirectoryBlockDescription(byte[] image, string entryName, out int fileTypeOffset)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        var inodeOffset = checked((int)superblock.GetInodeOffset(superblock.RootNid64));
        var inode = ReadInode(image, superblock.RootNid64);
        var payloadOffset = inodeOffset + inode.InlineDataOffset;
        var entries = ErofsDirectoryEntry.ParseBlock(image.AsSpan(payloadOffset, (int)inode.Size), superblock.BlockSize);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Name == entryName)
            {
                fileTypeOffset = payloadOffset + i * ErofsDirectoryEntry.DirentSize + 10;
                return entries[i].Name;
            }
        }

        throw new InvalidOperationException($"Entry {entryName} was not found.");
    }

    internal static void RewriteChecksum(byte[] image, int blockSize)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        if (!superblock.HasCompatChecksum)
        {
            return;
        }

        var windowLength = Math.Min(blockSize > ErofsSuperblock.SuperblockOffset
            ? blockSize - ErofsSuperblock.SuperblockOffset : blockSize, image.Length - ErofsSuperblock.SuperblockOffset);
        var window = image.AsSpan(ErofsSuperblock.SuperblockOffset, windowLength);
        var checksum = Crc32c.Compute(window[8..], 0x5045B54Au);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(ErofsSuperblock.SuperblockOffset + 4), checksum);
    }
}