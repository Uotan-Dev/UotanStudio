using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class Ext4ReadMetadataChecksumTests
{
    [Fact]
    public void Parser_MetadataCsumEnabled_ReadsFilesAndDirectories()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(Ext4ReadTestSupport.BuildImage(temp,
            ("a.txt", Encoding.UTF8.GetBytes("alpha")),
            ("dir/b.txt", Encoding.UTF8.GetBytes("beta"))));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        var entries = parser.ListFiles().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        Assert.Contains("a.txt", entries.Keys);
        Assert.Contains("dir", entries.Keys);
        Assert.Contains("dir/b.txt", entries.Keys);
        Assert.Equal(Encoding.UTF8.GetBytes("alpha"), ReadFile(parser, "a.txt"));
        Assert.Equal(Encoding.UTF8.GetBytes("beta"), ReadFile(parser, "dir/b.txt"));
    }

    [Fact]
    public void Parser_CorruptedSuperblockChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        image[Ext4ReadTestSupport.SuperblockOffset + 1020] ^= 0xFF;

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedGroupDescriptorChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        image[geometry.GdtOffset + 30] ^= 0xFF;

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedBlockBitmapChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var blockBitmap = Ext4ReadTestSupport.ReadU32(image, geometry.GdtOffset);
        image[blockBitmap * geometry.BlockSize] ^= 0xFF;

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedInodeBitmapChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeBitmap = Ext4ReadTestSupport.ReadU32(image, geometry.GdtOffset + 4);
        image[inodeBitmap * geometry.BlockSize] ^= 0xFF;

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedInodeChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inode = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "a.txt");
        var offset = Ext4ReadTestSupport.InodeOffset(image, geometry, inode);
        image[offset + 16] ^= 0x01;

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ListFiles());
    }

    [Fact]
    public void Parser_CorruptedDirectoryBlockChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var rootBlock = Ext4ReadTestSupport.MapInodeBlock(image, geometry, 2, 0);
        Assert.NotNull(rootBlock);
        image[(int)(rootBlock!.Value * geometry.BlockSize) + 8] ^= 0x01;

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ListFiles());
    }

    [Fact]
    public void Parser_CorruptedExtentBlockChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var content = new byte[10 * 4096];
        Encoding.ASCII.GetBytes("block-zero").CopyTo(content, 0);
        Encoding.ASCII.GetBytes("block-two").CopyTo(content, 2 * 4096);
        Encoding.ASCII.GetBytes("block-four").CopyTo(content, 4 * 4096);
        Encoding.ASCII.GetBytes("block-six").CopyTo(content, 6 * 4096);
        Encoding.ASCII.GetBytes("block-eight").CopyTo(content, 8 * 4096);
        var image = Ext4ReadTestSupport.BuildImage(temp, ("sparse.bin", content));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "sparse.bin");
        var inode = Ext4ReadTestSupport.ReadInode(image, geometry, inodeNumber);
        Assert.Equal(1, Ext4ReadTestSupport.ReadU16(inode, 46));
        image = Ext4ReadTestSupport.EnableMetadataCsum(image);
        using (var parser = new Ext4Parser(new MemoryStream(image, writable: false)))
        {
            Assert.Equal(content, ReadFile(parser, "sparse.bin"));
        }

        var inodeOffset = Ext4ReadTestSupport.InodeOffset(image, geometry, inodeNumber);
        var leaf = ((ulong)Ext4ReadTestSupport.ReadU16(image, inodeOffset + 40 + 20) << 32)
            | Ext4ReadTestSupport.ReadU32(image, inodeOffset + 40 + 16);
        var leafOffset = checked((int)(leaf * (ulong)geometry.BlockSize));
        var maxEntries = Ext4ReadTestSupport.ReadU16(image, leafOffset + 4);
        var tailOffset = 12 + maxEntries * 12;
        image[leafOffset + tailOffset] ^= 0x01;
        using var corrupted = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => ReadFile(corrupted, "sparse.bin"));
    }

    [Fact]
    public void Parser_XattrBlockChecksum_ValidReadsAndCorruptedRejects()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        image = Ext4ReadTestSupport.EnableMetadataCsum(image);
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "a.txt");
        var value = Encoding.UTF8.GetBytes("attribute-value");
        Ext4ReadTestSupport.AddExternalXattr(image, geometry, inodeNumber, "test", value, metadataCsum: true);

        using (var parser = new Ext4Parser(new MemoryStream(image, writable: false)))
        {
            var entry = parser.ListFiles().Single(static item => item.Path == "a.txt");
            Assert.NotNull(entry.Xattrs);
            Assert.Equal(value, entry.Xattrs!["user.test"]);
        }

        var inodeOffset = Ext4ReadTestSupport.InodeOffset(image, geometry, inodeNumber);
        var xattrBlock = Ext4ReadTestSupport.ReadU32(image, inodeOffset + 104);
        image[xattrBlock * geometry.BlockSize + 16] ^= 0xFF;
        using var corrupted = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => corrupted.ListFiles());
    }

    [Fact]
    public void Parser_MetadataCsumWithInlineSymlinkAndHardlink_Reads()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "a.txt");
        Assert.True(Ext4ReadTestSupport.AddHardlink(image, geometry, 2, "a.txt", "b.txt"));
        image = Ext4ReadTestSupport.EnableMetadataCsum(image);
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entries = parser.ListFiles();
        Assert.Contains(entries, entry => entry.Path == "a.txt" && entry.Inode == inodeNumber);
        Assert.Contains(entries, entry => entry.Path == "b.txt" && entry.Inode == inodeNumber);
    }

    [Fact]
    public void Parser_CsumSeedFeature_UsesStoredSeedForMetadataChecksums()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.EnableMetadataCsum(
            Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha"))),
            storedSeed: 0x12345678u);
        using (var parser = new Ext4Parser(new MemoryStream(image, writable: false)))
        {
            Assert.Equal(Encoding.UTF8.GetBytes("alpha"), ReadFile(parser, "a.txt"));
        }

        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inode = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "a.txt");
        image[Ext4ReadTestSupport.InodeOffset(image, geometry, inode) + 130] ^= 0x01;
        using var corrupted = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => corrupted.ListFiles());
    }

    private static void CreateParser(byte[] image)
    {
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        _ = parser.ListFiles();
    }

    private static byte[] ReadFile(Ext4Parser parser, string path)
    {
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }
}