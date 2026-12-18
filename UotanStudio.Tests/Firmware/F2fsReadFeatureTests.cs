using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadFeatureTests
{
    [Theory]
    [InlineData(F2fsSuperblock.FeatureBlkZoned)]
    [InlineData(F2fsSuperblock.FeatureDeviceAlias)]
    [InlineData(0x0001_0000u)]
    public void Parser_UnsupportedSuperblockFeature_IsRejected(uint feature)
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "feature", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchFeature(image, feature);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_EncryptAndVerityFeatureBits_AreAcceptedForMetadataAndPlainContent()
    {
        using var temp = new TempDirectory();
        var features = F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Encrypt | F2fsPlannerFeature.Verity;
        var image = F2fsReadFixture.BuildBytes(temp, "encrypt-verity-features", F2fsReadFixture.PlainEntries(), features);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
        using var output = new MemoryStream();
        parser.ReadFile("hello.txt", output, TestContext.Current.CancellationToken);
        Assert.Equal("hello f2fs\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Parser_AndroidDefaultBuildOutput_IsReadable()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "hello.txt"), "android default\n");
        var imagePath = Path.Combine(temp.Path, "android.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            BuildTime = F2fsReadFixture.BuildTime,
            Uuid = Guid.Empty,
            KernelVersion = "uotan-test",
            ImageSizeBytes = 96L * 1024 * 1024,
        });
        using var parser = new F2fsParser(imagePath);
        Assert.NotEqual(0u, parser.Superblock.Feature & F2fsSuperblock.FeatureEncrypt);
        Assert.NotEqual(0u, parser.Superblock.Feature & F2fsSuperblock.FeatureVerity);
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
        using var output = new MemoryStream();
        parser.ReadFile("hello.txt", output, TestContext.Current.CancellationToken);
        Assert.Equal("android default\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Parser_MultiDeviceSuperblock_IsRejected()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "multi-device", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.PatchMultiDevice(image);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_CasefoldDirectory_EnumeratesAndReadsEntries()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.Directory("CaseDir",
                [F2fsSloadEntry.File("Mixed.TXT", "casefolded content\n"u8, mtime: (uint)F2fsReadFixture.BuildTime)],
                mtime: (uint)F2fsReadFixture.BuildTime, casefold: true),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "casefold-dir", entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Casefold);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var listed = parser.ListFiles();
        Assert.Contains(listed, static entry => entry.Path == "CaseDir");
        Assert.Contains(listed, static entry => entry.Path == "CaseDir/Mixed.TXT");
        using var output = new MemoryStream();
        parser.ReadFile("CaseDir/Mixed.TXT", output, TestContext.Current.CancellationToken);
        Assert.Equal("casefolded content\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Parser_CasefoldedInodeFlag_IsAccepted()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "casefold-inode", F2fsReadFixture.PlainEntries());
        var block = F2fsReadFixture.NodeBlockOf(image, "hello.txt");
        var flags = F2fsReadFixture.ReadInodeAt(image, block).Flags;
        F2fsReadFixture.PatchInodeFlags(image, block, flags | 0x4000_0000u);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
    }

    [Fact]
    public void Parser_CasefoldFlaggedDirectory_EnumeratesAndReadsEntries()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.Directory("CaseDir",
                [F2fsSloadEntry.File("Mixed.TXT", "casefolded content\n"u8, mtime: (uint)F2fsReadFixture.BuildTime)],
                mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "casefold-dir-flag", entries);
        var block = F2fsReadFixture.NodeBlockOf(image, "CaseDir");
        var flags = F2fsReadFixture.ReadInodeAt(image, block).Flags;
        F2fsReadFixture.PatchInodeFlags(image, block, flags | 0x4000_0000u);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var listed = parser.ListFiles();
        Assert.Contains(listed, static entry => entry.Path == "CaseDir");
        Assert.Contains(listed, static entry => entry.Path == "CaseDir/Mixed.TXT");
        using var output = new MemoryStream();
        parser.ReadFile("CaseDir/Mixed.TXT", output, TestContext.Current.CancellationToken);
        Assert.Equal("casefolded content\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Parser_EncryptedInode_ListsMetadataButRejectsContent()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("secret.txt", "ciphertext"u8, mtime: (uint)F2fsReadFixture.BuildTime,
                xattrs: new Dictionary<string, byte[]> { ["encryption.fscrypt"] = [1, 2, 3] }),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "encrypted-inode", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var entry = parser.ListFiles().Single(static item => item.Path == "secret.txt");
        Assert.Contains("encryption.fscrypt", entry.Xattrs!.Keys);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => parser.ReadFile("secret.txt", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Parser_VerityInode_ListsMetadataButRejectsContent()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("verified.txt", "payload"u8, mtime: (uint)F2fsReadFixture.BuildTime,
                xattrs: new Dictionary<string, byte[]> { ["f2fs.index11.merkle"] = [4, 5, 6] }),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "verity-inode", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var entry = parser.ListFiles().Single(static item => item.Path == "verified.txt");
        Assert.Contains("f2fs.index11.merkle", entry.Xattrs!.Keys);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => parser.ReadFile("verified.txt", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Parser_SupportedFeatureCombination_IsAccepted()
    {
        using var temp = new TempDirectory();
        var features = F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.InodeCrtime | F2fsPlannerFeature.FlexibleInlineXattr;
        var image = F2fsReadFixture.BuildBytes(temp, "supported-features", F2fsReadFixture.PlainEntries(), features);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "hello.txt");
    }

    [Fact]
    public void Parser_ReadsDeviceAndFifoMetadataFromInodeMode()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("dev", [], mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("pipe", [], mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "special-meta", entries);
        var devBlock = F2fsReadFixture.NodeBlockOf(image, "dev");
        F2fsReadFixture.PatchInodeMode(image, devBlock, 0x21A4);
        var devInode = F2fsReadFixture.ReadInodeAt(image, devBlock);
        F2fsReadFixture.Write32(image, checked((int)devBlock * F2fsReadFixture.BlockSize + F2fsNode.AddrArrayOffset + devInode.ExtraIsizeWords * 4), 0x103);
        var pipeBlock = F2fsReadFixture.NodeBlockOf(image, "pipe");
        F2fsReadFixture.PatchInodeMode(image, pipeBlock, 0x11A4);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var byPath = parser.ListFiles().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal(F2fsParser.F2fsEntryKind.File, byPath["dev"].Kind);
        Assert.Equal((ushort)0x21A4, byPath["dev"].Mode);
        Assert.Equal(0x103u, byPath["dev"].DeviceId);
        Assert.Equal((ushort)0x11A4, byPath["pipe"].Mode);
        Assert.Equal(0u, byPath["pipe"].DeviceId);
    }
}