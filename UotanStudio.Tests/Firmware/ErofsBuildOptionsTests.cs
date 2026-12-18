using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsBuildOptionsTests
{
    private const int BlockSize = 4096;
    private const ulong PinnedBuildTime = 1_700_000_000UL;
    private static readonly byte[] PinnedUuid = Enumerable.Range(0, 16).Select(i => (byte)(0x40 + i)).ToArray();

    private static ErofsOptions Options() => new()
    {
        Compress = false,
        BlockSize = BlockSize,
        Uuid = PinnedUuid,
        BuildTime = PinnedBuildTime,
    };

    [Fact]
    public void Build_HardDereference_SplitsHostHardlinksIntoDistinctInodes()
    {
        using var source = new TempDirectory();
        source.WriteBytes("first.bin", "linked"u8.ToArray());
        Assert.True(CreateHardLink(Path.Combine(source.Path, "second.bin"), Path.Combine(source.Path, "first.bin")));

        var shared = InMemoryImage.Erofs(source.Path, Options());
        using (var parser = new ErofsParser(shared))
        {
            var entries = parser.EnumerateFiles().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.Equal(entries["first.bin"].Nid, entries["second.bin"].Nid);
            Assert.Equal(2UL, entries["first.bin"].LinkCount);
        }

        var options = Options();
        options.HardDereference = true;
        var separate = InMemoryImage.Erofs(source.Path, options);
        using (var parser = new ErofsParser(separate))
        {
            var entries = parser.EnumerateFiles().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.NotEqual(entries["first.bin"].Nid, entries["second.bin"].Nid);
            Assert.Equal(1UL, entries["first.bin"].LinkCount);
            Assert.Equal(1UL, entries["second.bin"].LinkCount);
            Assert.Equal("linked", Encoding.UTF8.GetString(parser.ReadFileBytes("first.bin")));
            Assert.Equal("linked", Encoding.UTF8.GetString(parser.ReadFileBytes("second.bin")));
        }
    }

    [Fact]
    public void Build_InlineDataDisabled_StoresRegularFileTailInDataBlock()
    {
        using var source = new TempDirectory();
        source.WriteBytes("small.txt", "payload"u8.ToArray());

        var withInline = InMemoryImage.Erofs(source.Path, Options());
        using (var parser = new ErofsParser(withInline))
        {
            var record = parser.ReadRebuildOptions().SourceInodesByPath!["small.txt"];
            Assert.Equal(ErofsDataLayout.Inline, record.DataLayout);
            Assert.Equal("payload", Encoding.UTF8.GetString(parser.ReadFileBytes("small.txt")));
        }

        var options = Options();
        options.InlineData = false;
        var withoutInline = InMemoryImage.Erofs(source.Path, options);
        using (var parser = new ErofsParser(withoutInline))
        {
            var record = parser.ReadRebuildOptions().SourceInodesByPath!["small.txt"];
            Assert.Equal(ErofsDataLayout.Flat, record.DataLayout);
            Assert.Equal("payload", Encoding.UTF8.GetString(parser.ReadFileBytes("small.txt")));
        }
    }

    [Fact]
    public void Build_DataUnitAndFileSystemAlignBlocks_AlignAddressesAndPublishedBlocks()
    {
        using var source = new TempDirectory();
        var payload = new byte[4 * BlockSize];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 251);
        }

        source.WriteBytes("data.bin", payload);
        var options = Options();
        options.DataUnit = 4;
        options.FileSystemAlignBlocks = 5;
        var image = InMemoryImage.Erofs(source.Path, options);

        using (var parser = new ErofsParser(image))
        {
            var record = parser.ReadRebuildOptions().SourceInodesByPath!["data.bin"];
            var flat = Assert.IsType<ErofsFlatIdata>(record.Idata.Value);
            Assert.NotEqual(0u, flat.BlockAddress);
            Assert.Equal(0u, flat.BlockAddress % 4u);
            Assert.Equal(payload, parser.ReadFileBytes("data.bin"));
        }

        var superblock = ErofsSuperblock.FromImage(image);
        Assert.Equal(0u, superblock.Blocks % 8u);
    }

    [Fact]
    public void Build_ChunkSmallerThanDataUnit_IgnoresAlignmentWithWarning()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", new byte[BlockSize]);
        var options = Options();
        options.ChunkSize = BlockSize;
        options.DataUnit = 4;
        var image = InMemoryImage.Erofs(source.Path, options);
        Assert.Contains(options.BuildWarnings, warning => warning.Contains("data unit", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new byte[BlockSize], new ErofsParser(image).ReadFileBytes("data.bin"));
    }

    [Fact]
    public void Build_IncludeRules_KeepWhitelistedEntriesAndAncestors()
    {
        using var source = new TempDirectory();
        source.WriteBytes("keep/a.txt", "a"u8.ToArray());
        source.WriteBytes("keep/sub/c.txt", "c"u8.ToArray());
        source.WriteBytes("drop/b.txt", "b"u8.ToArray());
        source.WriteBytes("lib/x.so", "x"u8.ToArray());
        source.WriteBytes("lib/y.so", "y"u8.ToArray());
        var options = Options();
        options.IncludePaths = ["keep"];
        options.IncludeRegexes = [@"^lib/x\.so$"];
        options.ExcludePaths = ["keep/sub"];
        var image = InMemoryImage.Erofs(source.Path, options);
        using var parser = new ErofsParser(image);
        var files = parser.EnumerateFiles().Select(entry => entry.Path).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "keep/a.txt", "lib/x.so" }, files);
        var paths = parser.EnumerateEntries().Select(entry => entry.Path).ToArray();
        Assert.Contains("keep", paths);
        Assert.Contains("lib", paths);
        Assert.DoesNotContain("drop", paths);
        Assert.DoesNotContain("keep/sub", paths);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Build_InvalidIncludePath_IsRejected(string entry)
    {
        using var source = new TempDirectory();
        source.WriteBytes("a.txt", "a"u8.ToArray());
        var options = Options();
        options.IncludePaths = [entry];
        Assert.Throws<ArgumentException>(() => InMemoryImage.Erofs(source.Path, options));
    }

    [Fact]
    public void Build_InvalidIncludeRegex_IsRejected()
    {
        using var source = new TempDirectory();
        source.WriteBytes("a.txt", "a"u8.ToArray());
        var options = Options();
        options.IncludeRegexes = ["[unterminated"];
        Assert.Throws<ArgumentException>(() => InMemoryImage.Erofs(source.Path, options));
    }

    [Fact]
    public void Build_FragmentDedupeMode_InodeRejectedAndOffBuilds()
    {
        using var source = new TempDirectory();
        var content = string.Concat(Enumerable.Repeat("fragment payload ", 600));
        source.WriteBytes("a.txt", Encoding.UTF8.GetBytes(content));
        source.WriteBytes("b.txt", Encoding.UTF8.GetBytes(content));

        var rejected = Options();
        rejected.Fragments = true;
        rejected.FragmentDedupeMode = ErofsFragmentDedupeMode.Inode;
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, rejected));

        var off = Options();
        off.Fragments = true;
        off.FragmentDedupeMode = ErofsFragmentDedupeMode.Off;
        var image = InMemoryImage.Erofs(source.Path, off);
        using var parser = new ErofsParser(image);
        Assert.Equal(content, Encoding.UTF8.GetString(parser.ReadFileBytes("a.txt")));
        Assert.Equal(content, Encoding.UTF8.GetString(parser.ReadFileBytes("b.txt")));
    }

    [Fact]
    public void Build_OverlayWhiteoutAndAttributes_PreserveOrStrip()
    {
        using var source = new TempDirectory();
        source.WriteBytes("d/f.txt", "file"u8.ToArray());
        var entries = Manifest(source.Path);
        entries["d"] = entries["d"] with
        {
            Xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["trusted.overlay.opaque"] = "y"u8.ToArray(),
                ["user.keep"] = "1"u8.ToArray(),
            },
        };
        entries["d/w"] = new FileSystemSourceEntry
        {
            Path = "d/w",
            Kind = FileSystemSourceEntryKind.CharacterDevice,
            Mode = 0x21A4,
            Rdev = 0,
        };

        var preserve = Options();
        preserve.SourceEntries = entries;
        var preserveImage = InMemoryImage.Erofs(source.Path, preserve);
        using (var parser = new ErofsParser(preserveImage))
        {
            var parsed = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.True(parsed["d/w"].IsCharacterDevice);
            Assert.Equal(0u, parsed["d/w"].DeviceId);
            Assert.Contains(parsed["d"].Xattrs!, x => x.Name == "trusted.overlay.opaque");
            Assert.Contains(parsed["d"].Xattrs!, x => x.Name == "trusted.overlay.origin" && x.Value.Length == 0);
            Assert.Contains(parsed["d"].Xattrs!, x => x.Name == "user.keep");
        }

        var strip = Options();
        strip.SourceEntries = entries;
        strip.StripOverlayMetadata = true;
        var stripImage = InMemoryImage.Erofs(source.Path, strip);
        using (var parser = new ErofsParser(stripImage))
        {
            var parsed = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.False(parsed.ContainsKey("d/w"));
            Assert.DoesNotContain(parsed["d"].Xattrs ?? [], x => x.Name.StartsWith("trusted.overlay.", StringComparison.Ordinal));
            Assert.Contains(parsed["d"].Xattrs!, x => x.Name == "user.keep");
            Assert.Equal("file", Encoding.UTF8.GetString(parser.ReadFileBytes("d/f.txt")));
        }
    }

    private static Dictionary<string, FileSystemSourceEntry> Manifest(string root)
    {
        var entries = new Dictionary<string, FileSystemSourceEntry>(StringComparer.Ordinal)
        {
            [string.Empty] = new()
            {
                Path = string.Empty,
                Kind = FileSystemSourceEntryKind.Directory,
                Mode = 0x41ED,
            },
            ["d"] = new()
            {
                Path = "d",
                Kind = FileSystemSourceEntryKind.Directory,
                Mode = 0x41ED,
            },
            ["d/f.txt"] = new()
            {
                Path = "d/f.txt",
                Kind = FileSystemSourceEntryKind.RegularFile,
                Mode = 0x81A4,
                MtimeSeconds = 1_600_000_000,
            },
        };
        _ = root;
        return entries;
    }

    [Fact]
    public void Build_SecondaryAlgorithm_WritesHead2RowsAndBothConfigurations()
    {
        using var source = new TempDirectory();
        var text = string.Concat(Enumerable.Repeat("secondary compression payload with repeated words ", 500));
        var random = new byte[24_000];
        new Random(77).NextBytes(random);
        source.WriteBytes("text.txt", Encoding.UTF8.GetBytes(text));
        source.WriteBytes("random.bin", random);

        ErofsOptions Secondary()
        {
            var options = Options();
            options.Compress = true;
            options.Algorithm = ErofsCompressionAlgorithm.Lz4;
            options.CompressionLevel = 1;
            options.SecondaryAlgorithm = ErofsCompressionAlgorithm.Deflate;
            options.SecondaryCompressionLevel = 1;
            return options;
        }

        var image = InMemoryImage.Erofs(source.Path, Secondary());
        var superblock = ErofsSuperblock.FromImage(image);
        Assert.Equal((ushort)0x5, superblock.AvailableComprAlgs);
        Assert.NotEqual(0u, superblock.FeatureIncompat & ErofsSuperblock.IncompatCompressHead2);
        using (var parser = new ErofsParser(image))
        {
            Assert.Equal(text, Encoding.UTF8.GetString(parser.ReadFileBytes("text.txt")));
            Assert.Equal(random, parser.ReadFileBytes("random.bin"));
            var rebuilt = parser.ReadRebuildOptions();
            Assert.Contains(rebuilt.SourceInodesByPath!.Values,
                inode => inode.SecondaryAlgorithm == ErofsCompressionAlgorithm.Deflate);
        }

        Assert.Equal(image, InMemoryImage.Erofs(source.Path, Secondary()));
    }

    [Fact]
    public void Build_SecondaryAlgorithmWithFragments_RoundTripsContent()
    {
        using var source = new TempDirectory();
        var content = string.Concat(Enumerable.Repeat("fragment and secondary codec payload ", 600));
        source.WriteBytes("a.txt", Encoding.UTF8.GetBytes(content));
        source.WriteBytes("b.txt", Encoding.UTF8.GetBytes(content));
        var options = Options();
        options.Compress = true;
        options.Algorithm = ErofsCompressionAlgorithm.Lz4;
        options.SecondaryAlgorithm = ErofsCompressionAlgorithm.Zstd;
        options.SecondaryCompressionLevel = 3;
        options.Fragments = true;
        var image = InMemoryImage.Erofs(source.Path, options);
        using var parser = new ErofsParser(image);
        Assert.Equal(content, Encoding.UTF8.GetString(parser.ReadFileBytes("a.txt")));
        Assert.Equal(content, Encoding.UTF8.GetString(parser.ReadFileBytes("b.txt")));
    }

    [Fact]
    public void Build_SecondaryAlgorithmInvalidCombinations_AreRejected()
    {
        using var source = new TempDirectory();
        source.WriteBytes("a.txt", "payload"u8.ToArray());

        var equal = Options();
        equal.Compress = true;
        equal.Algorithm = ErofsCompressionAlgorithm.Lz4;
        equal.SecondaryAlgorithm = ErofsCompressionAlgorithm.Lz4;
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, equal));

        var dedupe = Options();
        dedupe.Compress = true;
        dedupe.SecondaryAlgorithm = ErofsCompressionAlgorithm.Deflate;
        dedupe.Dedup = true;
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, dedupe));

        var uncompressed = Options();
        uncompressed.Compress = false;
        uncompressed.SecondaryAlgorithm = ErofsCompressionAlgorithm.Deflate;
        Assert.Throws<ArgumentException>(() => InMemoryImage.Erofs(source.Path, uncompressed));

        var level = Options();
        level.Compress = true;
        level.SecondaryAlgorithm = ErofsCompressionAlgorithm.Deflate;
        level.SecondaryCompressionLevel = 99;
        Assert.Throws<ArgumentOutOfRangeException>(() => InMemoryImage.Erofs(source.Path, level));
    }

    [Fact]
    public void Build_MultipleBlobDevices_DistributesFilesAndRoundTrips()
    {
        using var temp = new TempDirectory();
        var source = System.IO.Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var first = Enumerable.Repeat((byte)0x11, 2 * BlockSize).ToArray();
        var second = Enumerable.Repeat((byte)0x22, 2 * BlockSize).ToArray();
        File.WriteAllBytes(System.IO.Path.Combine(source, "a.bin"), first);
        File.WriteAllBytes(System.IO.Path.Combine(source, "b.bin"), second);
        var imagePath = System.IO.Path.Combine(temp.Path, "multi.erofs");
        var firstBlob = System.IO.Path.Combine(temp.Path, "blob1.img");
        var secondBlob = System.IO.Path.Combine(temp.Path, "blob2.img");
        var options = Options();
        options.ChunkSize = BlockSize;
        options.ExtraDeviceCount = 2;
        options.ExtraDeviceImages = [new ErofsDeviceSpec("blob1", 8 * BlockSize), new ErofsDeviceSpec("blob2", 8 * BlockSize)];
        options.BlobDeviceIds = [1, 2];
        options.BlobDevicePaths = [firstBlob, secondBlob];
        new ErofsBuilder().Build(source, imagePath, options);

        Assert.True(File.Exists(firstBlob));
        Assert.True(File.Exists(secondBlob));
        Assert.True(new FileInfo(firstBlob).Length > 0);
        Assert.True(new FileInfo(secondBlob).Length > 0);
        using var primary = File.OpenRead(imagePath);
        using var blob1 = File.OpenRead(firstBlob);
        using var blob2 = File.OpenRead(secondBlob);
        using var parser = new ErofsParser([primary, blob1, blob2]);
        Assert.Equal(first, parser.ReadFileBytes("a.bin"));
        Assert.Equal(second, parser.ReadFileBytes("b.bin"));
    }

    [Fact]
    public void Build_BlobDevicePaths_InvalidShape_IsRejected()
    {
        using var temp = new TempDirectory();
        var source = System.IO.Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllBytes(System.IO.Path.Combine(source, "a.bin"), new byte[BlockSize]);
        var imagePath = System.IO.Path.Combine(temp.Path, "multi.erofs");

        var duplicate = Options();
        duplicate.ChunkSize = BlockSize;
        duplicate.ExtraDeviceCount = 2;
        duplicate.ExtraDeviceImages = [new ErofsDeviceSpec("blob1", 8 * BlockSize), new ErofsDeviceSpec("blob2", 8 * BlockSize)];
        duplicate.BlobDeviceIds = [1, 2];
        duplicate.BlobDevicePaths = ["same.img", "same.img"];
        Assert.Throws<ArgumentException>(() => new ErofsBuilder().Build(source, imagePath, duplicate));

        var missing = Options();
        missing.ChunkSize = BlockSize;
        missing.ExtraDeviceCount = 2;
        missing.ExtraDeviceImages = [new ErofsDeviceSpec("blob1", 8 * BlockSize), new ErofsDeviceSpec("blob2", 8 * BlockSize)];
        missing.BlobDeviceIds = [1, 2];
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => new ErofsBuilder().Build(source, imagePath, missing));
    }

    [Fact]
    public void WriteIndexes_FragmentOffsetAboveFourGigabytes_KeepsFullFragmentOffsetInRows()
    {
        const ulong fragmentOff = (1UL << 32) | 0x12345678UL;
        var state = new ErofsCompressInodeState
        {
            InodeIsize = 32,
            XattrIsize = 0,
            Size = BlockSize,
            FragmentSize = BlockSize,
            FragmentOff = fragmentOff,
            AlgorithmHead1 = 0,
            LclusterBits = 12,
            Advise = ZErofsMapHeader.AdviseFragmentPcluster,
        };
        var extents = new List<ErofsInMemExtent>
        {
            new() { Length = BlockSize, Plen = 0, Raw = false, Pstart = 0, AlgorithmFormat = 0 },
        };

        var result = ErofsCompressIndexWriter.WriteIndexes(state, extents,
            new ErofsCompressGeometry(12, BlockSize, false, false), noZCompact: false, deduplicated: false);

        Assert.Equal(ErofsDataLayout.Compressed, state.DataLayout);
        var header = ZErofsMapHeader.FromBytes(result.Buffer);
        Assert.True(header.HasFragmentPcluster);
        Assert.Equal(unchecked((uint)fragmentOff), header.FragmentOff);
        var row = result.Buffer.AsSpan(ErofsCompressIndexWriter.LegacyMapHeaderSize);
        Assert.Equal(ZErofsLclusterIndex.LclusterTypeHead1, (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(row) & 3));
        Assert.Equal((uint)(fragmentOff >> 32), BinaryPrimitives.ReadUInt32LittleEndian(row[4..]));
    }

    [Fact]
    public void ShouldPromoteTo48Bit_Threshold_MatchesAddressRange()
    {
        var limit = (ulong)uint.MaxValue * BlockSize;
        Assert.False(ErofsPlannerImageBuilder.ShouldPromoteTo48Bit(limit - 1, BlockSize));
        Assert.True(ErofsPlannerImageBuilder.ShouldPromoteTo48Bit(limit, BlockSize));
        Assert.False(ErofsPlannerImageBuilder.ShouldPromoteTo48Bit(limit, 0));
    }

    private static bool CreateHardLink(string fileName, string existingFileName)
        => OperatingSystem.IsWindows()
            ? CreateHardLinkWindows(fileName, existingFileName, IntPtr.Zero)
            : Link(existingFileName, fileName) == 0;

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLinkWindows(string fileName, string existingFileName, IntPtr linkAttribute);

    [DllImport("libc", SetLastError = true, EntryPoint = "link")]
    private static extern int Link(string oldPath, string newPath);
}