using System.Text;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadExtractionTests
{
    [Fact]
    public void ExtractToDirectory_RestoresContentSymlinksHardlinksSpecialNodesAndMetadata()
    {
        using var temp = new TempDirectory();
        var hardlinkContent = Encoding.ASCII.GetBytes("hardlink payload\n");
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("hello.txt", "hello f2fs\n"u8, mode: 0x1A4, mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.Directory("sub", [F2fsSloadEntry.File("inner.txt", "inner content\n"u8, mtime: (uint)F2fsReadFixture.BuildTime)], mode: 0x1ED, mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.Symlink("link", "hello.txt", mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.Symlink("abs", "/abs/target", mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("hard-a", hardlinkContent, mtime: (uint)F2fsReadFixture.BuildTime, hardlinkKey: "group"),
            F2fsSloadEntry.File("hard-b", hardlinkContent, mtime: (uint)F2fsReadFixture.BuildTime, hardlinkKey: "group"),
            F2fsSloadEntry.File("dev", [], mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("pipe", [], mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "extract", entries);
        var devBlock = F2fsReadFixture.NodeBlockOf(image, "dev");
        F2fsReadFixture.PatchInodeMode(image, devBlock, 0x21A4);
        var devInode = F2fsReadFixture.ReadInodeAt(image, devBlock);
        F2fsReadFixture.Write32(image, checked((int)devBlock * F2fsReadFixture.BlockSize + F2fsNode.AddrArrayOffset + devInode.ExtraIsizeWords * 4), 0x103);
        var pipeBlock = F2fsReadFixture.NodeBlockOf(image, "pipe");
        F2fsReadFixture.PatchInodeMode(image, pipeBlock, 0x11A4);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var output = Path.Combine(temp.Path, "out");
        parser.ExtractToDirectory(output);
        Assert.Equal("hello f2fs\n", File.ReadAllText(Path.Combine(output, "hello.txt")));
        Assert.Equal("inner content\n", File.ReadAllText(Path.Combine(output, "sub", "inner.txt")));
        var expectedTime = DateTimeOffset.FromUnixTimeSeconds(F2fsReadFixture.BuildTime).UtcDateTime;
        Assert.Equal(expectedTime, Directory.GetLastWriteTimeUtc(Path.Combine(output, "sub")));
        Assert.Equal(expectedTime, File.GetLastWriteTimeUtc(Path.Combine(output, "hello.txt")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((UnixFileMode)0x1A4, File.GetUnixFileMode(Path.Combine(output, "hello.txt")));
            Assert.Equal((UnixFileMode)0x1ED, File.GetUnixFileMode(Path.Combine(output, "sub")));
        }

        var link = Path.Combine(output, "link");
        var linkTarget = new FileInfo(link).LinkTarget;
        if (linkTarget is not null)
        {
            Assert.Equal("hello.txt", linkTarget);
            Assert.Equal("hello f2fs\n", File.ReadAllText(link));
        }
        else
        {
            Assert.Equal("hello.txt", File.ReadAllText(link));
        }

        Assert.Equal("/abs/target", File.ReadAllText(Path.Combine(output, "abs")));
        Assert.Equal(linkTarget is null ? 2 : 1, parser.SymlinkFallbacks);
        var hardA = Path.Combine(output, "hard-a");
        var hardB = Path.Combine(output, "hard-b");
        Assert.Equal(hardlinkContent, File.ReadAllBytes(hardA));
        Assert.Equal(hardlinkContent, File.ReadAllBytes(hardB));
        if (parser.HardlinkFallbacks == 0)
        {
            File.WriteAllText(hardA, "linked");
            Assert.Equal("linked", File.ReadAllText(hardB));
        }
        else
        {
            File.WriteAllText(hardA, "changed");
            Assert.Equal(hardlinkContent, File.ReadAllBytes(hardB));
        }

        Assert.True(F2fsReadFixture.EntryExists(Path.Combine(output, "dev")));
        Assert.True(F2fsReadFixture.EntryExists(Path.Combine(output, "pipe")));
    }

    [Fact]
    public void ExtractToDirectory_OverwriteFalse_PreservesExistingTarget()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("keep.txt", "image\n"u8, mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("new.txt", "new\n"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "overwrite", entries);
        var output = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "keep.txt"), "host");
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        parser.ExtractToDirectory(output, overwrite: false);
        Assert.Equal("host", File.ReadAllText(Path.Combine(output, "keep.txt")));
        Assert.Equal("new\n", File.ReadAllText(Path.Combine(output, "new.txt")));
    }

    [Fact]
    public void ExtractToDirectory_OverwriteTrue_ReplacesExistingTarget()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("replace.txt", "image\n"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "replace", entries);
        var output = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "replace.txt"), "host");
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        parser.ExtractToDirectory(output, overwrite: true);
        Assert.Equal("image\n", File.ReadAllText(Path.Combine(output, "replace.txt")));
    }
}