using System.Buffers.Binary;
using UotanStudio.FileSystem.Ext4;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class Ext4HtreeAndCsumTests
{
    private const int BlockSize = 4096;
    private const uint Ext4IndexFlag = 0x0000_1000;
    private const uint FeatureCompatDirIndex = 0x0020;
    private const uint FeatureRoCompatMetadataCsum = 0x0400;

    [Fact]
    public void Builder_SmallDir_ListAllEntries()
    {
        var root = CreateTempDirectory();
        try
        {
            for (var i = 0; i < 5; i++)
            {
                File.WriteAllText(Path.Combine(root, $"file{i}.txt"), $"content-{i}");
            }

            var image = InMemoryImage.Ext4(root);
            using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

            var paths = parser.ListFiles()
                .Where(static e => e.Kind != Ext4Parser.Ext4EntryKind.Directory)
                .Select(static e => e.Path)
                .OrderBy(static p => p, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { "file0.txt", "file1.txt", "file2.txt", "file3.txt", "file4.txt" }, paths);
        }
        finally
        {
            DeleteRecursive(root);
        }
    }

    [Fact]
    public void Builder_LargeDir_ListsAllEntriesWithoutCreatingHtreeIndex()
    {
        var root = CreateTempDirectory();
        try
        {
            for (var i = 0; i < 250; i++)
            {
                var content = new string((char)('a' + (i % 26)), 400);
                File.WriteAllText(Path.Combine(root, $"payload-file-{i:D4}-payload-content.bin"), content);
            }

            var image = InMemoryImage.Ext4(root);
            using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

            var listed = parser.ListFiles()
                .Where(static e => e.Kind != Ext4Parser.Ext4EntryKind.Directory)
                .Select(static e => e.Path)
                .ToArray();
            Assert.Equal(250, listed.Length);
            Assert.Equal(250, listed.Distinct(StringComparer.Ordinal).Count());

            var expected = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < 250; i++)
            {
                expected.Add($"payload-file-{i:D4}-payload-content.bin");
            }

            Assert.Equal(expected, new HashSet<string>(listed, StringComparer.Ordinal));
            Assert.Equal(FeatureCompatDirIndex, BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(1024 + 0x5C, 4)) & FeatureCompatDirIndex);
            var rootInode = InodeOffset(image, 2);
            var rootFlags = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(rootInode + 32, 4));
            Assert.Equal(0U, rootFlags & Ext4IndexFlag);
        }
        finally
        {
            DeleteRecursive(root);
        }
    }

    [Fact]
    public void Builder_DefaultProfile_LeavesInodeChecksumZero()
    {
        var root = CreateTempDirectory();
        try
        {
            for (var i = 0; i < 3; i++)
            {
                File.WriteAllText(Path.Combine(root, $"a{i}.txt"), new string('q', 400));
            }

            var image = InMemoryImage.Ext4(root);
            using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
            var entries = parser.ListFiles()
                .Where(static e => e.Kind != Ext4Parser.Ext4EntryKind.Directory)
                .Select(static e => e.Path)
                .OrderBy(static p => p, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { "a0.txt", "a1.txt", "a2.txt" }, entries);

            var inodeNumber = parser.ListFiles().First(static e => e.Path == "a0.txt").Inode;
            var raw = InodeRaw(image, inodeNumber);
            Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(124, 2)));
            Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(130, 2)));
            Assert.Equal(0U, BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(1024 + 0x64, 4)) & FeatureRoCompatMetadataCsum);
            Assert.Equal(0x10U, BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(1024 + 0x64, 4)) & 0x10U);
        }
        finally
        {
            DeleteRecursive(root);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "uotan-ext4-htree-" + Path.GetRandomFileName());
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteRecursive(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static uint InodesPerGroup(byte[] image) => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(1024 + 0x28, 4));

    private static int InodeSize(byte[] image) => BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(1024 + 0x58, 2));

    private static int InodeOffset(byte[] image, uint inode)
    {
        var inodesPerGroup = InodesPerGroup(image);
        var inodeTableBlock = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(BlockSize + 8, 4));
        return (int)(inodeTableBlock * BlockSize + ((inode - 1) % inodesPerGroup) * InodeSize(image));
    }

    private static byte[] InodeRaw(byte[] image, uint inode)
    {
        var offset = InodeOffset(image, inode);
        return image[offset..(offset + InodeSize(image))];
    }
}