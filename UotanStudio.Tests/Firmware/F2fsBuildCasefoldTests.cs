using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Hash.F2fsDentryHash;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsBuildCasefoldTests
{
    private const long BuildTimeSeconds = 1_700_000_000;
    private const long MiB = 1024L * 1024;
    private const string KernelVersion = "uotan-f2fs-casefold-kernel";

    [Fact]
    public void Normalize_FoldsCaseDecomposesAndRemovesIgnorables()
    {
        Assert.True(F2fsCasefold.TryNormalize("ABC.txt", out var normalized));
        Assert.Equal("abc.txt", normalized);
        Assert.True(F2fsCasefold.TryNormalize("Stra\u00DFe", out normalized));
        Assert.Equal("strasse", normalized);
        Assert.True(F2fsCasefold.TryNormalize("\u00C9", out normalized));
        Assert.Equal("e\u0301", normalized);
        Assert.True(F2fsCasefold.TryNormalize("\uAC00", out normalized));
        Assert.Equal("\u1100\u1161", normalized);
        Assert.True(F2fsCasefold.TryNormalize("a\u200Bb", out normalized));
        Assert.Equal("ab", normalized);
        Assert.Equal(F2fsCasefold.ComputeHash("A.TXT"), F2fsCasefold.ComputeHash("a.txt"));
        Assert.NotEqual(F2fsCasefold.ComputeHash("a.txt"), F2fsCasefold.ComputeHash("b.txt"));
    }

    [Fact]
    public void Build_CasefoldDirectory_MarksFlagAndReadsFoldedEntries()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "cf"));
        Directory.CreateDirectory(Path.Combine(source, "plain"));
        File.WriteAllText(Path.Combine(source, "cf", "Alpha.txt"), "folded");
        File.WriteAllText(Path.Combine(source, "cf", "beta.txt"), "beta");
        File.WriteAllText(Path.Combine(source, "plain", "Alpha.txt"), "plain");
        var imagePath = Path.Combine(temp.Path, "casefold.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeature.Casefold,
            Encoding = "utf8:strict",
            CasefoldDirectories = ["cf"],
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        var sb = F2fsSuperblock.FromBytes(ReadSuperblockBytes(imagePath));
        Assert.NotEqual(0u, sb.Feature & 0x1000u);
        Assert.Equal((ushort)1, sb.Encoding);
        Assert.Equal((ushort)1, sb.EncodingFlags);
        var natBlock = ReadBlock(imagePath, sb.NatBlkaddr);
        var rootInode = ReadBlock(imagePath, BlockAddress(natBlock, 3));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(rootInode.AsSpan(80)) & 0x4000_0000u);
        var rootDirectory = F2fsDirectoryEntry.ParseBlock(ReadBlock(imagePath, BinaryPrimitives.ReadUInt32LittleEndian(rootInode.AsSpan(360))));
        var cfIno = rootDirectory.Single(static entry => entry.Name == "cf").Ino;
        var plainIno = rootDirectory.Single(static entry => entry.Name == "plain").Ino;
        var cfInode = ReadBlock(imagePath, BlockAddress(natBlock, cfIno));
        var plainInode = ReadBlock(imagePath, BlockAddress(natBlock, plainIno));
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(cfInode.AsSpan(80)) & 0x4000_0000u);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(plainInode.AsSpan(80)) & 0x4000_0000u);
        var cfDirectory = F2fsDirectoryEntry.ParseBlock(ReadBlock(imagePath, BinaryPrimitives.ReadUInt32LittleEndian(cfInode.AsSpan(360))));
        var folded = cfDirectory.Single(static entry => entry.Name == "Alpha.txt");
        Assert.Equal(F2fsCasefold.ComputeHash("Alpha.txt"), folded.HashCode);
        Assert.Equal(F2fsCasefold.ComputeHash("alpha.txt"), folded.HashCode);
        Assert.Equal(F2fsCasefold.ComputeHash("beta.txt"), cfDirectory.Single(static entry => entry.Name == "beta.txt").HashCode);
        var foldedInode = ReadBlock(imagePath, BlockAddress(natBlock, folded.Ino));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(foldedInode.AsSpan(80)) & 0x4000_0000u);
        Assert.Equal("folded"u8.ToArray(), foldedInode.AsSpan(364, 6).ToArray());
        var plainDirectory = F2fsDirectoryEntry.ParseBlock(ReadBlock(imagePath, BinaryPrimitives.ReadUInt32LittleEndian(plainInode.AsSpan(360))));
        var plainEntry = plainDirectory.Single(static entry => entry.Name == "Alpha.txt");
        Assert.Equal(F2fsDentryHash.Compute("Alpha.txt"), plainEntry.HashCode);
        var plainFileInode = ReadBlock(imagePath, BlockAddress(natBlock, plainEntry.Ino));
        Assert.Equal("plain"u8.ToArray(), plainFileInode.AsSpan(364, 5).ToArray());
    }

    [Fact]
    public void Build_CasefoldDirectoryWithFoldedNameCollision_RejectedWithoutPublishing()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, "cf"));
        File.WriteAllText(Path.Combine(source, "cf", "Stra\u00DFe.txt"), "one");
        File.WriteAllText(Path.Combine(source, "cf", "strasse.txt"), "two");
        var imagePath = Path.Combine(temp.Path, "collision.img");
        Assert.Throws<InvalidOperationException>(() => F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeature.Casefold,
            Encoding = "utf8",
            CasefoldDirectories = ["cf"],
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        }));
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void SloadCasefoldDirectory_RequiresFeatureAndUtf8Encoding()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "planner-casefold.img");
        F2fsMkfsPlanner.Format(imagePath, new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = 96 * MiB,
            FixedTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            FakeSeed = true,
            Trimmed = true,
            Version = KernelVersion,
        });
        var manifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                F2fsSloadEntry.Directory("cf", [], mtime: (uint)BuildTimeSeconds, casefold: true),
            ],
            FixedTime = BuildTimeSeconds,
        };
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsSloadPlanner.Run(imagePath, manifest));

        var secondPath = Path.Combine(temp.Path, "planner-casefold-encoding.img");
        F2fsMkfsPlanner.Format(secondPath, new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = 96 * MiB,
            FixedTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            FakeSeed = true,
            Trimmed = true,
            Version = KernelVersion,
            Features = F2fsPlannerFeature.Casefold,
        });
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsSloadPlanner.Run(secondPath, manifest));
    }

    [Fact]
    public void SloadCasefoldDirectory_RejectsNonDirectoryEntry()
    {
        using var temp = new TempDirectory();
        var imagePath = Path.Combine(temp.Path, "planner-casefold-file.img");
        F2fsMkfsPlanner.Format(imagePath, new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = 96 * MiB,
            FixedTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            FakeSeed = true,
            Trimmed = true,
            Version = KernelVersion,
            Features = F2fsPlannerFeature.Casefold,
            Encoding = 1,
        });
        var invalidManifest = new F2fsSloadManifest
        {
            RootChildren =
            [
                new F2fsSloadEntry
                {
                    Name = "cf",
                    Kind = F2fsSloadEntryKind.RegularFile,
                    Content = [1],
                    Casefold = true,
                    Mtime = (uint)BuildTimeSeconds,
                },
            ],
            FixedTime = BuildTimeSeconds,
        };
        Assert.Throws<InvalidOperationException>(() => F2fsSloadPlanner.Run(imagePath, invalidManifest));
    }

    private static uint BlockAddress(byte[] natBlock, uint nid)
        => BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(checked((int)(nid % 455) * 9 + 5)));

    private static byte[] ReadBlock(string path, uint blockAddress)
    {
        var buffer = new byte[4096];
        using var stream = File.OpenRead(path);
        stream.Position = (long)blockAddress * 4096;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static byte[] ReadSuperblockBytes(string path)
    {
        var buffer = new byte[3072];
        using var stream = File.OpenRead(path);
        stream.Position = 1024;
        stream.ReadExactly(buffer);
        return buffer;
    }

}