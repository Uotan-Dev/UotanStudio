using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4PlannerParityTests
{
    private const int BlockSize = 4096;
    private const int InodeSize = 256;
    private const long DefaultTargetSizeBytes = 16L * 1024 * 1024;
    private const long MultigroupTargetSizeBytes = 34816L * BlockSize;
    private const long BuildTimeSeconds = 1_700_000_000;
    private const string SuperblockOffset = "1024";
    private const string EmptyGoldenHash = "03cc8a8471e287d6d04081fe3e3ad179bca8c20caef10474c1e953ca6cb20d00";
    private const string SingleGoldenHash = "37c0658af2bb14eab8d5f5e37f7c57328ded02d15dda2ae73a3e23a776b498a0";
    private const string NestedGoldenHash = "e802e38ca59f86480b8f23c0c09876fb696c101177877c397b7ae77e21da872b";
    private const string SymlinkGoldenHash = "6d26371352e4b487a4ca637fbfb9d5e663af688c861cc5c8d990cc85ec5f20cb";
    private const string LargeFileGoldenHash = "476804141b2c61476916a4a25a8b9d222cc04adcdac8f3786eeee929a66fc477";
    private const string MultigroupGoldenHash = "e4527cab389b45a3e6557b8129a41201aaafc954946b8d1ad424118650e1affb";
    private const string CapsGoldenHash = "72aa8833a9e054b9e1ef6ff8a66eac140303aaa04847dbf19e1525102d6d758c";
    private const string Extra1GoldenHash = "7f0ef071a7469c9fc640ee95611703f65614cbe443ee496b9296f5372152b759";
    private const string Extra3GoldenHash = "2e16a1f060bb7c68f66cdb93fba62aac1db8a0a35bc933397018dea1b4706c55";
    private static readonly byte[] GoldenUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];
    private static readonly byte[] GoldenHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];

    [Theory]
    [InlineData("empty", EmptyGoldenHash)]
    [InlineData("single", SingleGoldenHash)]
    [InlineData("nested", NestedGoldenHash)]
    [InlineData("symlink", SymlinkGoldenHash)]
    [InlineData("largefile", LargeFileGoldenHash)]
    [InlineData("multigroup", MultigroupGoldenHash)]
    [InlineData("caps", CapsGoldenHash)]
    [InlineData("extra1", Extra1GoldenHash)]
    [InlineData("extra3", Extra3GoldenHash)]
    public void Build_AndroidFixture_MatchesOfficialGoldenImage(string fixture, string expectedHash)
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, fixture);
        var fsConfig = WriteFsConfig(temp, fixture, source);
        var output = Path.Combine(temp.Path, "out", $"{fixture}.img");
        var targetSizeBytes = fixture == "multigroup" ? MultigroupTargetSizeBytes : DefaultTargetSizeBytes;

        Assert.Equal(ExpectedFsConfigHash(fixture), HashFile(fsConfig));
        Ext4Builder.Build(source, output, CreateOptions(fsConfig, targetSizeBytes));

        Assert.Equal(targetSizeBytes, new FileInfo(output).Length);
        Assert.Equal(expectedHash, HashFile(output));
    }

    [Fact]
    public void Build_DefaultOptions_MatchesOfficialEmptyGoldenImage()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(temp.Path, "out", "defaults.img");

        Ext4Builder.Build(source, output, new Ext4Options { FsConfigPath = fsConfig });

        Assert.Equal(EmptyGoldenHash, HashFile(output));
    }

    [Fact]
    public void Build_DefaultOptions_SuperblockCarriesAndroidSystemProfileFeatures()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(temp.Path, "out", "features.img");
        Ext4Builder.Build(source, output, new Ext4Options { FsConfigPath = fsConfig });
        var image = File.ReadAllBytes(output);
        var superblock = image.AsSpan(1024, 1024);

        Assert.Equal(4096U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x00..]));
        Assert.Equal(4096U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x04..]));
        Assert.Equal(40U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x08..]));
        Assert.Equal(0x2CU, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x5C..]));
        Assert.Equal(0x42U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x60..]));
        Assert.Equal(0x7BU, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x64..]));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(superblock[0xFE..]));
        Assert.Equal(0U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x3FC..]));
        Assert.Equal("system", Encoding.UTF8.GetString(superblock[0x78..0x88]).TrimEnd('\0'));
        Assert.Equal("/system", Encoding.UTF8.GetString(superblock[0x88..0xC8]).TrimEnd('\0'));
        Assert.NotEqual(0U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x64..]) & 0x10U);
        Assert.Equal(0U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x5C..]) & 0x10U);
        Assert.Equal(0U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x60..]) & 0x280U);
        Assert.Equal(0U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x64..]) & 0x400U);
    }

    [Fact]
    public void Build_ExplicitOptions_ReflectCustomIdentityAndGeometryInSuperblock()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(temp.Path, "out", "explicit.img");
        byte[] uuid = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10];
        byte[] hashSeed = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F, 0x30];
        Ext4Builder.Build(source, output, new Ext4Options
        {
            FsConfigPath = fsConfig,
            VolumeName = "custom",
            Uuid = uuid,
            HashSeed = hashSeed,
            BuildTime = 1_650_000_000,
            InodesCount = 2048,
            ReservedBlocksPercent = 2.0,
            TargetSizeBytes = DefaultTargetSizeBytes,
            MountPoint = "/",
        });
        var superblock = File.ReadAllBytes(output).AsSpan(1024, 1024);

        Assert.Equal(2048U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x00..]));
        Assert.Equal(81U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x08..]));
        Assert.Equal(1_650_000_000U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x108..]));
        Assert.Equal("custom", Encoding.UTF8.GetString(superblock[0x78..0x88]).TrimEnd('\0'));
        Assert.Equal("/", Encoding.UTF8.GetString(superblock[0x88..0xC8]).TrimEnd('\0'));
        Assert.Equal(uuid, superblock[0x68..0x78].ToArray());
        Assert.Equal(hashSeed, superblock[0xEC..0xFC].ToArray());
    }

    [Fact]
    public void Build_ExplicitInodeRatio_DerivesInodeCountFromRatio()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(temp.Path, "out", "ratio.img");

        Ext4Builder.Build(source, output, new Ext4Options
        {
            FsConfigPath = fsConfig,
            InodeRatio = 16384,
            TargetSizeBytes = DefaultTargetSizeBytes,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(1024U, BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(1024 + 0x00, 4)));
    }

    [Fact]
    public void Build_StreamOverloadAtNonZeroPosition_PreservesPrefixAndMatchesPathBytes()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "nested");
        var fsConfig = WriteFsConfig(temp, "nested", source);
        var options = CreateOptions(fsConfig);
        var imagePath = Path.Combine(temp.Path, "out", "path.img");
        Ext4Builder.Build(source, imagePath, options);
        var expected = File.ReadAllBytes(imagePath);
        var prefix = "EXT4-PREFIX"u8.ToArray();
        using var stream = new MemoryStream();
        stream.Write(prefix);
        stream.Position = prefix.Length;

        Ext4Builder.Build(source, stream, options);

        var bytes = stream.ToArray();
        Assert.Equal(prefix, bytes.AsSpan(0, prefix.Length).ToArray());
        Assert.Equal(expected.Length, bytes.Length - prefix.Length);
        Assert.Equal(expected, bytes.AsSpan(prefix.Length).ToArray());
        Assert.Equal(NestedGoldenHash, HashFile(imagePath));
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public void Build_NonSeekableStream_MatchesPathBytesAndKeepsStreamOpen()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var options = CreateOptions(fsConfig);
        var imagePath = Path.Combine(temp.Path, "out", "path.img");
        Ext4Builder.Build(source, imagePath, options);
        var expected = File.ReadAllBytes(imagePath);
        using var target = new MemoryStream();
        using var nonSeekable = new NonSeekableWriteStream(target);

        Ext4Builder.Build(source, nonSeekable, options);

        Assert.Equal(expected, target.ToArray());
        Assert.Equal(SingleGoldenHash, HashFile(imagePath));
        Assert.True(target.CanWrite);
    }

    [Fact]
    public void Build_PlannerWithProgress_ReportsSingleCompletedMeasurement()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var output = Path.Combine(temp.Path, "out", "progress.img");
        var progress = new SyncProgress<(long Processed, long Total)>();

        Ext4Builder.Build(source, output, CreateOptions(fsConfig), progress);

        Assert.Equal([(DefaultTargetSizeBytes, DefaultTargetSizeBytes)], progress.Reports);
        Assert.Equal(SingleGoldenHash, HashFile(output));
    }

    [Fact]
    public void Build_TargetTooSmall_PreservesExistingOutputAndLeavesNoTempFile()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "existing.img");
        var sentinel = "existing image"u8.ToArray();
        File.WriteAllBytes(output, sentinel);

        Assert.Throws<InvalidOperationException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, targetSizeBytes: 4096)));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_CancelledBuild_PreservesExistingOutputAndLeavesNoTempFile()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "existing.img");
        var sentinel = "existing image"u8.ToArray();
        File.WriteAllBytes(output, sentinel);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var options = new Ext4Options
        {
            FsConfigPath = fsConfig,
            TargetSizeBytes = DefaultTargetSizeBytes,
            CancellationToken = cancellation.Token,
        };

        Assert.ThrowsAny<OperationCanceledException>(() => Ext4Builder.Build(source, output, options));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_StreamFailure_LeavesExistingStreamContentUnchanged()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var options = CreateOptions(fsConfig, targetSizeBytes: 4096);
        var sentinel = "stream prefix"u8.ToArray();
        using var stream = new MemoryStream();
        stream.Write(sentinel);
        stream.Position = 0;

        Assert.Throws<InvalidOperationException>(() => Ext4Builder.Build(source, stream, options));

        Assert.Equal(sentinel, stream.ToArray());
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public void Build_UnsupportedBlockOrInodeSize_ThrowsUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = WriteFsConfig(temp, "single", source);
        var output = Path.Combine(temp.Path, "out", "unsupported.img");

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, blockSize: 8192)));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig, inodeSize: 300)));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_OutputInsideSource_ThrowsUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(source, "image.img");

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig)));

        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_StreamFileInsideSource_ThrowsUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var fsConfig = WriteFsConfig(temp, "empty", source);
        var output = Path.Combine(source, "image.img");
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, stream, CreateOptions(fsConfig)));
    }

    [Fact]
    public void Build_MissingFsConfig_ThrowsFileNotFoundAndPreservesExistingOutput()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "existing.img");
        var sentinel = "existing image"u8.ToArray();
        File.WriteAllBytes(output, sentinel);
        var missing = Path.Combine(temp.Path, "configs", "missing.fs_config");

        Assert.Throws<FileNotFoundException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(missing)));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_FsConfigMissingEntry_ThrowsMissingEntryFailure()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "single");
        var fsConfig = Path.Combine(temp.Path, "configs", "incomplete.fs_config");
        Directory.CreateDirectory(Path.GetDirectoryName(fsConfig)!);
        File.WriteAllText(fsConfig, "/ 0 0 0755\n/lost+found 0 0 0700\n", new UTF8Encoding(false));
        var output = Path.Combine(temp.Path, "out", "missing-entry.img");

        var error = Assert.Throws<InvalidOperationException>(() =>
            Ext4Builder.Build(source, output, CreateOptions(fsConfig)));

        Assert.Contains("failed to find", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_UnalignedTargetSize_ThrowsArgumentException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var output = Path.Combine(temp.Path, "out", "unaligned.img");

        Assert.Throws<ArgumentException>(() => Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = DefaultTargetSizeBytes + 1,
        }));

        Assert.False(File.Exists(output));
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
    }

    [Fact]
    public void Build_VolumeNameOverSixteenBytes_ThrowsInvalidOperationException()
    {
        using var temp = new TempDirectory();
        var source = CreateFixture(temp, "empty");
        var output = Path.Combine(temp.Path, "out", "long-label.img");
        var label = new string('v', 17);

        var error = Assert.Throws<InvalidOperationException>(() =>
            Ext4Builder.Build(source, output, new Ext4Options { VolumeName = label }));

        Assert.Contains("17 UTF-8 bytes", error.Message);
        Assert.False(File.Exists(output));
    }

    private static Ext4Options CreateOptions(string? fsConfigPath, long targetSizeBytes = DefaultTargetSizeBytes,
        int blockSize = BlockSize, int inodeSize = InodeSize)
        => new()
        {
            TargetSizeBytes = targetSizeBytes,
            BlockSize = blockSize,
            InodeSize = inodeSize,
            Uuid = GoldenUuid.ToArray(),
            HashSeed = GoldenHashSeed.ToArray(),
            BuildTime = BuildTimeSeconds,
            VolumeName = "system",
            FsConfigPath = fsConfigPath,
            MountPoint = "/system",
        };

    private static string ExpectedFsConfigHash(string fixture) => fixture switch
    {
        "empty" => "876962c737f12409f2148b4209fe089d91a5d020ca3ceb4d577d6f7b4663175d",
        "single" => "382ec9121e99b0f833648758f1698fa7e179710f51dcc5d193899c52ba769810",
        "nested" => "f39f6af264ae4719909edfc3180fdfc07489ebc16a589f953f2a9cd475d25577",
        "symlink" => "9b23e1c880a2bd460bfdb874d05c21e29d8c4396929849846c98b5fa7845e0b6",
        "largefile" => "c72f350c1457d7fdb01239abd6d0fdb4a3946c8fd68cd2422084a454a5472e46",
        "multigroup" => "8e81a740425d40b0592fd78a2667a46072966ff0216aa13c0f6b0c2c5627cb9f",
        "caps" => "08ac6cb96ef7690480b817edeb15d5e1885adf1640c7db9b84d55e69f5b3c8d3",
        "extra1" => "748ebc39343e87264ca6528cf5a280e1b08d6ef87f4eabb13887c67bfa58a8b5",
        "extra3" => "63ac0a70df76d0dd43a3b80031dcd7a554cd38c38cc405986e0587b8b36f006f",
        _ => throw new ArgumentOutOfRangeException(nameof(fixture)),
    };

    private static string CreateFixture(TempDirectory temp, string name)
    {
        var source = Path.Combine(temp.Path, "fixtures", name);
        Directory.CreateDirectory(source);
        switch (name)
        {
            case "empty":
                break;
            case "single":
                WriteFixtureFile(source, "hello.txt", "hello ext4 parity\n");
                WriteFixtureFile(source, "sub/in.txt", "sub");
                break;
            case "nested":
                WriteFixtureFile(source, "root.txt", "root file\n");
                WriteFixtureFile(source, "dir1/file1.txt", "nested file one\n");
                WriteFixtureFile(source, "dir1/sub/file2.txt", "nested file two\n");
                break;
            case "symlink":
                WriteFixtureFile(source, "a_file.txt", "hello ext4 parity\n");
                WriteFixtureFile(source, "dir/file.txt", "nested file two\n");
                File.CreateSymbolicLink(Path.Combine(source, "b_link_short"), "a_file.txt");
                File.CreateSymbolicLink(Path.Combine(source, "c_link_long"), new string('x', 100));
                break;
            case "largefile":
                WriteLargeFile(source);
                break;
            case "multigroup":
                WriteFixtureFile(source, "a.txt", "multi group\n");
                WriteFixtureFile(source, "sub/b.txt", "sub\n");
                break;
            case "caps":
                WriteFixtureFile(source, "hello.txt", "hello ext4 parity\n");
                WriteFixtureFile(source, "bin/ping", "#!/bin/sh\nexit 0\n");
                break;
            case "extra1":
                WriteExtra1Fixture(source);
                break;
            case "extra3":
                WriteExtra3Fixture(source);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }

        NormalizeFixtureMetadata(source, name);
        return source;
    }

    private static void WriteExtra1Fixture(string source)
    {
        var big = new byte[10000];
        for (var index = 0; index < big.Length; index++)
        {
            big[index] = (byte)((7 + 31 * index) % 251);
        }

        var sparse = new byte[16384];
        sparse.AsSpan(0, 4096).Fill((byte)'A');
        for (var index = 0; index < 4096; index++)
        {
            sparse[8192 + index] = (byte)((13 * index) % 256);
        }

        WriteFixtureBytes(source, "big.bin", big);
        WriteFixtureBytes(source, "sparse.bin", sparse);
        WriteFixtureBytes(source, "zero.bin", new byte[4096]);
        WriteFixtureFile(source, "sub/deep/leaf.txt", "leaf-content");
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        for (var index = 0; index < 300; index++)
        {
            WriteFixtureFile(source, $"many/f{index:D3}.txt", $"item-{index}\n");
        }
    }

    private static void WriteExtra3Fixture(string source)
    {
        var fileName55 = new string('x', 55);
        var fileName56 = new string('y', 56);
        var fileName57 = new string('z', 57);
        WriteFixtureFile(source, $"d59/{fileName55}", "d59");
        WriteFixtureFile(source, $"d60/{fileName56}", "d60");
        WriteFixtureFile(source, $"d61/{fileName57}", "d61");
        File.CreateSymbolicLink(Path.Combine(source, "s59"), $"d59/{fileName55}");
        File.CreateSymbolicLink(Path.Combine(source, "s60"), $"d60/{fileName56}");
        File.CreateSymbolicLink(Path.Combine(source, "s61"), $"d61/{fileName57}");
        File.CreateSymbolicLink(Path.Combine(source, "sdir"), "d60");
        WriteFixtureFile(source, "z.txt", "z");
        WriteFixtureFile(source, "中文.txt", "unicode-name");
    }

    private static void WriteLargeFile(string source)
    {
        var line = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ\n"u8.ToArray();
        var payload = new byte[2 * 1024 * 1024];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = line[index % line.Length];
        }

        WriteFixtureBytes(source, "large.bin", payload);
    }

    private static void WriteFixtureFile(string source, string relativePath, string content)
    {
        var path = Path.Combine(source, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WriteFixtureBytes(string source, string relativePath, byte[] content)
    {
        var path = Path.Combine(source, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    private static void NormalizeFixtureMetadata(string source, string name)
    {
        var entries = new List<(string Relative, bool Directory, bool Link)>();
        CollectEntries(source, string.Empty, entries);
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode fileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            const UnixFileMode directoryMode = fileMode | UnixFileMode.UserExecute
                | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            foreach (var entry in entries)
            {
                var fullPath = Path.Combine(source, entry.Relative.Replace('/', Path.DirectorySeparatorChar));
                if (entry.Link)
                {
                    continue;
                }

                var mode = entry.Directory ? directoryMode
                    : name == "caps" && entry.Relative == "bin/ping" ? directoryMode : fileMode;
                File.SetUnixFileMode(fullPath, mode);
            }

            File.SetUnixFileMode(source, directoryMode);
        }

        var pinned = DateTimeOffset.FromUnixTimeSeconds(BuildTimeSeconds).UtcDateTime;
        foreach (var entry in entries)
        {
            if (entry.Link)
            {
                continue;
            }

            var fullPath = Path.Combine(source, entry.Relative.Replace('/', Path.DirectorySeparatorChar));
            if (entry.Directory)
            {
                Directory.SetLastWriteTimeUtc(fullPath, pinned);
            }
            else
            {
                File.SetLastWriteTimeUtc(fullPath, pinned);
            }
        }

        Directory.SetLastWriteTimeUtc(source, pinned);
    }

    private static void CollectEntries(string root, string relative, List<(string Relative, bool Directory, bool Link)> entries)
    {
        var current = relative.Length == 0 ? root : Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        foreach (var path in Directory.EnumerateFileSystemEntries(current))
        {
            var name = Path.GetFileName(path);
            var entryPath = relative.Length == 0 ? name : relative + "/" + name;
            var attributes = File.GetAttributes(path);
            var link = (attributes & FileAttributes.ReparsePoint) != 0;
            var directory = (attributes & FileAttributes.Directory) != 0 && !link;
            entries.Add((entryPath, directory, link));
            if (directory)
            {
                CollectEntries(root, entryPath, entries);
            }
        }
    }

    private static string WriteFsConfig(TempDirectory temp, string name, string source)
    {
        var path = Path.Combine(temp.Path, "configs", $"{name}.fs_config");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var entries = new List<(string Relative, bool Directory, bool Link)>();
        CollectEntries(source, string.Empty, entries);
        entries.Sort((left, right) => string.CompareOrdinal(left.Relative, right.Relative));
        var builder = new StringBuilder();
        builder.Append("/ 0 0 0755\n");
        builder.Append("/lost+found 0 0 0700\n");
        foreach (var entry in entries)
        {
            var mode = entry.Link ? "0777" : entry.Directory ? "0755" : "0644";
            var suffix = string.Empty;
            if (name == "caps" && entry.Relative == "bin/ping")
            {
                mode = "0755";
                suffix = " capabilities=0x2000";
            }

            builder.Append("/system/").Append(entry.Relative).Append(" 0 0 ").Append(mode).Append(suffix).Append('\n');
        }

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private sealed class NonSeekableWriteStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}