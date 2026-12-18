using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsBuildCompressionTests
{
    private const long BuildTimeSeconds = 1_700_000_000;
    private const long MiB = 1024L * 1024;
    private const string KernelVersion = "uotan-f2fs-compression-kernel";

    [Theory]
    [InlineData(CompressionAlgorithm.Lz4, 1)]
    [InlineData(CompressionAlgorithm.Lzo, 0)]
    [InlineData(CompressionAlgorithm.Zstd, 2)]
    public void Build_CompressionAlgorithms_RoundTripAndRecordKernelIds(CompressionAlgorithm algorithm, byte expectedKernelId)
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        WriteCompressibleTree(source);
        var imagePath = Path.Combine(temp.Path, "compressed.img");
        F2fsBuilder.Build(source, imagePath, CreateOptions(algorithm, 2, 1, compressionReadOnly: false,
            enableCompression: true));

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var large = entries.Single(static entry => entry.Path == "large.bin");
        Assert.NotNull(large.Metadata);
        Assert.NotNull(large.Metadata!.F2fsCompression);
        Assert.Equal(expectedKernelId, large.Metadata.F2fsCompression!.Algorithm);
        Assert.Equal((byte)2, large.Metadata.F2fsCompression.LogClusterSize);
        Assert.Equal((ushort)0, large.Metadata.F2fsCompression.Flags);
        var small = entries.Single(static entry => entry.Path == "small.txt");
        Assert.Null(small.Metadata!.F2fsCompression);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "large.bin")), ReadEntry(parser, "large.bin"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "noise.bin")), ReadEntry(parser, "noise.bin"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "small.txt")), ReadEntry(parser, "small.txt"));
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 4)]
    public void Build_CompressionClusterSizes_RoundTripAndRecordLogClusterSize(int logClusterSize, int minBlocks)
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        WriteCompressibleTree(source);
        var imagePath = Path.Combine(temp.Path, "cluster.img");
        F2fsBuilder.Build(source, imagePath, CreateOptions(CompressionAlgorithm.Lz4, logClusterSize, minBlocks,
            compressionReadOnly: false, enableCompression: true));

        using var parser = new F2fsParser(imagePath);
        var large = parser.ListEntriesWithRoot().Single(static entry => entry.Path == "large.bin");
        Assert.NotNull(large.Metadata?.F2fsCompression);
        Assert.Equal((byte)logClusterSize, large.Metadata!.F2fsCompression!.LogClusterSize);
        Assert.Equal((byte)1, large.Metadata.F2fsCompression.Algorithm);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "large.bin")), ReadEntry(parser, "large.bin"));
    }

    [Theory]
    [InlineData(CompressionAlgorithm.Lz4)]
    [InlineData(CompressionAlgorithm.Lzo)]
    [InlineData(CompressionAlgorithm.Zstd)]
    public void Compressor_SavesCompressibleClusterAndRejectsIncompressibleOrShortReads(CompressionAlgorithm algorithm)
    {
        var internalAlgorithm = algorithm switch
        {
            CompressionAlgorithm.Lz4 => F2fsSloadCompressionAlgorithm.Lz4,
            CompressionAlgorithm.Lzo => F2fsSloadCompressionAlgorithm.Lzo,
            CompressionAlgorithm.Zstd => F2fsSloadCompressionAlgorithm.Zstd,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };
        var options = new F2fsSloadCompressionOptions
        {
            Enabled = true,
            Algorithm = internalAlgorithm,
            LogClusterSize = 2,
            MinBlocks = 1,
        };
        var compressor = new F2fsSloadClusterCompressor(options);
        var cluster = new byte[compressor.ClusterBytes];
        for (var i = 0; i < cluster.Length; i++)
        {
            cluster[i] = (byte)("F2FS-COMPRESS-0123456789ABCDEF"[i % 30]);
        }

        Assert.True(compressor.TryCompress(cluster, cluster.Length, out var compressed));
        Assert.NotEmpty(compressed);
        Assert.Equal(0, compressed.Length % 4096);
        Assert.True(compressed.Length < cluster.Length);
        Assert.True(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(compressed) > 0);
        Assert.False(compressor.TryCompress(cluster, cluster.Length - 1, out var shortResult));
        Assert.Empty(shortResult);
        var noise = new byte[compressor.ClusterBytes];
        var state = 0x12345678u;
        for (var i = 0; i < noise.Length; i++)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            noise[i] = (byte)(state >> 24);
        }

        Assert.False(compressor.TryCompress(noise, noise.Length, out var noiseResult));
        Assert.Empty(noiseResult);
    }

    [Fact]
    public void Compressor_MinBlocksBoundary_AcceptsOnlyClustersSavingEnoughBlocks()
    {
        var options = new F2fsSloadCompressionOptions
        {
            Enabled = true,
            Algorithm = F2fsSloadCompressionAlgorithm.Lz4,
            LogClusterSize = 2,
            MinBlocks = 3,
        };
        var compressor = new F2fsSloadClusterCompressor(options);
        var cluster = new byte[compressor.ClusterBytes];
        Array.Fill(cluster, (byte)'A');
        Assert.True(compressor.TryCompress(cluster, cluster.Length, out var accepted));
        Assert.Equal(4096, accepted.Length);
        options = new F2fsSloadCompressionOptions
        {
            Enabled = true,
            Algorithm = F2fsSloadCompressionAlgorithm.Lz4,
            LogClusterSize = 2,
            MinBlocks = 4,
        };
        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }

    [Fact]
    public void CompressionFilters_MatchLastExtensionAndRejectMixedLists()
    {
        var include = new F2fsSloadCompressionOptions
        {
            Enabled = true,
            IncludeExtensions = ["txt"],
        };
        Assert.True(include.Accepts("dir/file.txt"));
        Assert.False(include.Accepts("dir/file.bin"));
        Assert.False(include.Accepts("dir/file.TXT"));
        Assert.False(include.Accepts("noextension"));
        var exclude = new F2fsSloadCompressionOptions
        {
            Enabled = true,
            ExcludeExtensions = ["txt"],
        };
        Assert.False(exclude.Accepts("dir/file.txt"));
        Assert.True(exclude.Accepts("dir/file.bin"));
        Assert.True(exclude.Accepts("noextension"));
        Assert.Throws<ArgumentException>(() => new F2fsSloadCompressionOptions
        {
            Enabled = true,
            IncludeExtensions = ["txt"],
            ExcludeExtensions = ["bin"],
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new F2fsSloadCompressionOptions
        {
            Enabled = true,
            Algorithm = (F2fsSloadCompressionAlgorithm)0,
        }.Validate());
    }

    [Fact]
    public void Build_CompressionExtensionIncludeFilter_CompressesOnlyListedExtensions()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        WriteFilterTree(source);
        var imagePath = Path.Combine(temp.Path, "include.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            EnableCompression = true,
            CompressionIncludeExtensions = ["txt"],
            ImageSizeBytes = 96 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        AssertCompressed(entries, "data.txt", compressed: true);
        AssertCompressed(entries, "data.bin", compressed: false);
        AssertCompressed(entries, "upper.TXT", compressed: false);
        foreach (var name in new[] { "data.txt", "data.bin", "upper.TXT" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(source, name)), ReadEntry(parser, name));
        }
    }

    [Fact]
    public void Build_CompressionExtensionExcludeFilter_SkipsListedExtensions()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        WriteFilterTree(source);
        var imagePath = Path.Combine(temp.Path, "exclude.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            EnableCompression = true,
            CompressionExcludeExtensions = ["txt"],
            ImageSizeBytes = 96 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        AssertCompressed(entries, "data.txt", compressed: false);
        AssertCompressed(entries, "data.bin", compressed: true);
        AssertCompressed(entries, "upper.TXT", compressed: true);
        foreach (var name in new[] { "data.txt", "data.bin", "upper.TXT" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(source, name)), ReadEntry(parser, name));
        }
    }

    [Fact]
    public void Build_CompressionReadOnly_ChangesLayoutAndRoundTrips()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        WriteCompressibleTree(source);
        var writablePath = Path.Combine(temp.Path, "writable.img");
        var releasedPath = Path.Combine(temp.Path, "released.img");
        F2fsBuilder.Build(source, writablePath, CreateOptions(CompressionAlgorithm.Lz4, 2, 1,
            compressionReadOnly: false, enableCompression: true));
        F2fsBuilder.Build(source, releasedPath, CreateOptions(CompressionAlgorithm.Lz4, 2, 1,
            compressionReadOnly: true, enableCompression: true));
        Assert.NotEqual(HashFile(writablePath), HashFile(releasedPath));
        using var parser = new F2fsParser(releasedPath);
        var large = parser.ListEntriesWithRoot().Single(static entry => entry.Path == "large.bin");
        Assert.NotNull(large.Metadata?.F2fsCompression);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "large.bin")), ReadEntry(parser, "large.bin"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "noise.bin")), ReadEntry(parser, "noise.bin"));
    }

    private static F2fsOptions CreateOptions(CompressionAlgorithm algorithm, int logClusterSize, int minBlocks,
        bool compressionReadOnly, bool enableCompression)
        => new()
        {
            Profile = F2fsProfile.Standard,
            BuildTime = BuildTimeSeconds,
            Uuid = Guid.Empty,
            KernelVersion = KernelVersion,
            EnableCompression = enableCompression,
            CompressionAlgorithm = algorithm,
            CompressionLogClusterSize = logClusterSize,
            CompressionMinBlocks = minBlocks,
            CompressionReadOnly = compressionReadOnly,
            ImageSizeBytes = 96 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        };

    private static void WriteCompressibleTree(string root)
    {
        Directory.CreateDirectory(root);
        var unit = "F2FS-COMPRESSION-0123456789ABCDEF\n"u8.ToArray();
        var large = new byte[1_000_000];
        for (var offset = 0; offset < large.Length; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, large.Length - offset);
            unit.AsSpan(0, count).CopyTo(large.AsSpan(offset));
        }

        File.WriteAllBytes(Path.Combine(root, "large.bin"), large);
        File.WriteAllText(Path.Combine(root, "small.txt"), "tiny");
        var noise = new byte[64 * 1024];
        var state = 0x12345678u;
        for (var i = 0; i < noise.Length; i++)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            noise[i] = (byte)(state >> 24);
        }

        File.WriteAllBytes(Path.Combine(root, "noise.bin"), noise);
    }

    private static void WriteFilterTree(string root)
    {
        Directory.CreateDirectory(root);
        var unit = "F2FS-FILTER-0123456789ABCDEF\n"u8.ToArray();
        var payload = new byte[512 * 1024];
        for (var offset = 0; offset < payload.Length; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, payload.Length - offset);
            unit.AsSpan(0, count).CopyTo(payload.AsSpan(offset));
        }

        File.WriteAllBytes(Path.Combine(root, "data.txt"), payload);
        File.WriteAllBytes(Path.Combine(root, "data.bin"), payload);
        File.WriteAllBytes(Path.Combine(root, "upper.TXT"), payload);
    }

    private static void AssertCompressed(IReadOnlyList<F2fsFileEntry> entries, string path, bool compressed)
    {
        var entry = entries.Single(item => item.Path == path);
        if (compressed)
        {
            Assert.NotNull(entry.Metadata?.F2fsCompression);
        }
        else
        {
            Assert.Null(entry.Metadata?.F2fsCompression);
        }
    }

    private static byte[] ReadEntry(F2fsParser parser, string path)
    {
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
}