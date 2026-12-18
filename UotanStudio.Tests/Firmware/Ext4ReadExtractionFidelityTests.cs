using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class Ext4ReadExtractionFidelityTests
{
    [Fact]
    public void Extract_RelativeSymlink_CreatesHostLinkOrRecordsFallback()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("target.txt", Encoding.UTF8.GetBytes("target")),
            ("link", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "link");
        Ext4ReadTestSupport.MutateToSymlink(image, geometry, inodeNumber, "target.txt");
        Ext4ReadTestSupport.SetDirectoryEntryFileType(image, geometry, 2, "link", 7);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        var linkPath = Path.Combine(output, "link");
        var hostTarget = new FileInfo(linkPath).LinkTarget;
        if (hostTarget is not null)
        {
            Assert.Equal("target.txt", hostTarget);
            Assert.Equal(0, parser.SymlinkFallbacks);
        }
        else
        {
            Assert.Equal("target.txt", File.ReadAllText(linkPath));
            Assert.Equal(1, parser.SymlinkFallbacks);
        }
    }

    [Fact]
    public void Extract_AbsoluteSymlink_FallsBackToTextFileAndRecordsFallback()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("abs-link", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "abs-link");
        Ext4ReadTestSupport.MutateToSymlink(image, geometry, inodeNumber, "/absolute/target");
        Ext4ReadTestSupport.SetDirectoryEntryFileType(image, geometry, 2, "abs-link", 7);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        var linkPath = Path.Combine(output, "abs-link");
        Assert.Null(new FileInfo(linkPath).LinkTarget);
        Assert.Equal("/absolute/target", File.ReadAllText(linkPath));
        Assert.Equal(1, parser.SymlinkFallbacks);
    }

    [Fact]
    public void Extract_HardlinkedRegularFiles_BecomeHostHardLinks()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("a.bin", Encoding.UTF8.GetBytes("shared payload")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        Assert.True(Ext4ReadTestSupport.AddHardlink(image, geometry, 2, "a.bin", "b.bin"));
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        Assert.Equal(0, parser.HardlinkFallbacks);
        var first = Path.Combine(output, "a.bin");
        var second = Path.Combine(output, "b.bin");
        Assert.Equal("shared payload", File.ReadAllText(first));
        File.WriteAllBytes(first, [9, 9]);
        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(second));
    }

    [Fact]
    public void Extract_SpecialNodes_RecreatesOrKeepsReconstructibleMetadata()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("fifo-node", Encoding.UTF8.GetBytes("x")),
            ("char-node", Encoding.UTF8.GetBytes("x")),
            ("socket-node", Encoding.UTF8.GetBytes("x")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var fifoInode = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "fifo-node");
        var charInode = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "char-node");
        var socketInode = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "socket-node");
        Ext4ReadTestSupport.MutateToSpecial(image, geometry, fifoInode, (ushort)(0x1000 | 0x1A4), 0);
        Ext4ReadTestSupport.MutateToSpecial(image, geometry, charInode, (ushort)(0x2000 | 0x180), 0x0103);
        Ext4ReadTestSupport.MutateToSpecial(image, geometry, socketInode, (ushort)(0xC000 | 0x1A0), 0);
        Ext4ReadTestSupport.SetDirectoryEntryFileType(image, geometry, 2, "fifo-node", 5);
        Ext4ReadTestSupport.SetDirectoryEntryFileType(image, geometry, 2, "char-node", 3);
        Ext4ReadTestSupport.SetDirectoryEntryFileType(image, geometry, 2, "socket-node", 6);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        var entries = parser.ListFiles().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal(0x1000, entries["fifo-node"].Mode & 0xF000);
        Assert.Equal(0x2000, entries["char-node"].Mode & 0xF000);
        Assert.Equal(0x0103u, entries["char-node"].DeviceId);
        Assert.Equal(0xC000, entries["socket-node"].Mode & 0xF000);
        Assert.True(Path.Exists(Path.Combine(output, "fifo-node")));
        Assert.True(Path.Exists(Path.Combine(output, "char-node")));
        Assert.True(Path.Exists(Path.Combine(output, "socket-node")));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(3, parser.SpecialFileFallbacks);
        }
        else
        {
            Assert.InRange(parser.SpecialFileFallbacks, 0, 2);
        }
    }

    [Fact]
    public void Extract_PreservesModificationTimeAndModeWithinHostCapabilities()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("meta.bin", Encoding.UTF8.GetBytes("metadata payload")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "meta.bin");
        var inode = Ext4ReadTestSupport.ReadInode(image, geometry, inodeNumber);
        Ext4ReadTestSupport.WriteU16(inode, 0, (ushort)((Ext4ReadTestSupport.ReadU16(inode, 0) & 0xF000) | 0x1A0));
        Ext4ReadTestSupport.WriteU32(inode, 16, 1_600_000_000);
        Ext4ReadTestSupport.WriteU32(inode, 136, 0);
        Ext4ReadTestSupport.WriteU32(inode, 8, 1_600_000_100);
        Ext4ReadTestSupport.WriteU32(inode, 140, 0);
        Ext4ReadTestSupport.WriteInode(image, geometry, inodeNumber, inode);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        var path = Path.Combine(output, "meta.bin");
        Assert.Equal("metadata payload", File.ReadAllText(path));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_600_000_000).UtcDateTime,
            File.GetLastWriteTimeUtc(path));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(Convert.ToInt32("640", 8), (int)File.GetUnixFileMode(path) & 0x1FF);
        }
    }

    [Fact]
    public void Extract_InlineDataFile_ReadsAndWritesFullContent()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("inline.bin", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "inline.bin");
        var content = Encoding.UTF8.GetBytes("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-inline-tail");
        Ext4ReadTestSupport.MutateToInlineFile(image, geometry, inodeNumber, content);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        var entry = parser.ListFiles().Single(static item => item.Path == "inline.bin");
        Assert.Equal(content.Length, entry.Size);
        using (var stream = new MemoryStream())
        {
            parser.ReadFile("inline.bin", stream);
            Assert.Equal(content, stream.ToArray());
        }

        parser.ExtractToDirectory(output);
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(output, "inline.bin")));
    }

    [Fact]
    public void Parser_InlineDataWithoutSystemData_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("inline.bin", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "inline.bin");
        Ext4ReadTestSupport.MutateToInlineFile(image, geometry, inodeNumber,
            Encoding.UTF8.GetBytes("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-tail"));
        var inode = Ext4ReadTestSupport.ReadInode(image, geometry, inodeNumber);
        var xattrStart = 128 + Ext4ReadTestSupport.ReadU16(inode, 128);
        Ext4ReadTestSupport.WriteU32(inode, xattrStart, 0);
        Ext4ReadTestSupport.WriteInode(image, geometry, inodeNumber, inode);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ListFiles());
    }

    [Fact]
    public void Parser_InlineDataExceedingCapacity_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("inline.bin", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "inline.bin");
        Ext4ReadTestSupport.MutateToInlineFile(image, geometry, inodeNumber,
            Encoding.UTF8.GetBytes("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-tail"));
        var inode = Ext4ReadTestSupport.ReadInode(image, geometry, inodeNumber);
        Ext4ReadTestSupport.WriteU32(inode, 4, 4096);
        Ext4ReadTestSupport.WriteInode(image, geometry, inodeNumber, inode);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ListFiles());
    }

    [Fact]
    public void Parser_InlineDataWithExtentsFlag_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("inline.bin", Encoding.UTF8.GetBytes("placeholder")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "inline.bin");
        Ext4ReadTestSupport.MutateToInlineFile(image, geometry, inodeNumber,
            Encoding.UTF8.GetBytes("inline content"));
        var inode = Ext4ReadTestSupport.ReadInode(image, geometry, inodeNumber);
        Ext4ReadTestSupport.WriteU32(inode, 32, Ext4ReadTestSupport.ReadU32(inode, 32) | 0x0008_0000u);
        Ext4ReadTestSupport.WriteInode(image, geometry, inodeNumber, inode);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ListFiles());
    }

    [Fact]
    public void Extract_CancelledToken_ThrowsAndWritesNoFile()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("large.bin", new byte[128 * 1024]));
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            parser.ExtractToDirectory(output, null, cancellation.Token));
        Assert.False(File.Exists(Path.Combine(output, "large.bin")));
    }

    [Fact]
    public void Extract_OverwriteFalse_SkipsExistingHostFile()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("keep.bin", Encoding.UTF8.GetBytes("from-image")));
        var output = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "keep.bin"), "existing");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output, overwrite: false);

        Assert.Equal("existing", File.ReadAllText(Path.Combine(output, "keep.bin")));
    }

    [Fact]
    public void Extract_ExtendedAttributes_AppliedWhereHostSupports()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("xattr.bin", Encoding.UTF8.GetBytes("xattr payload")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var inodeNumber = Ext4ReadTestSupport.FindRootEntryInode(image, geometry, "xattr.bin");
        var value = Encoding.UTF8.GetBytes("host-value");
        Ext4ReadTestSupport.AddExternalXattr(image, geometry, inodeNumber, "test", value, metadataCsum: false);
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        parser.ExtractToDirectory(output);

        var path = Path.Combine(output, "xattr.bin");
        Assert.Equal("xattr payload", File.ReadAllText(path));
        if (OperatingSystem.IsLinux())
        {
            var status = UotanStudio.FileSystem.Erofs.Planner.ErofsHostXattrReader.Read(path, out var entries);
            Assert.Equal(0, status);
            var entry = Assert.Single(entries, item => item.Name == "user.test");
            Assert.Equal(value, entry.Value);
        }
    }
}