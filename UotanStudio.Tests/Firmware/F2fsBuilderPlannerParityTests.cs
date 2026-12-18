using System.Security.Cryptography;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsBuilderPlannerParityTests
{
    private const ulong MiB = 1024UL * 1024;
    private const long BuildTimeSeconds = 1_700_000_000;
    private const string OracleKernelVersion = "6.18.58.1-microsoft-standard-WSL2";
    private const string LargeBinHash = "21C11C01A41B032E4D53FBB8FC187F95856509C6D696F1927227BE630552C000";
    private const long PlainNoSymPayloadBytes = 4_096_164;
    private const string AndroidEmptyTreeHash = "0F56F3A9FDF6DA9C15CBB59F38A970E432540CF3C26FC8D550A5A4BF50A222DF";
    private const string AndroidPlainNoSymHash = "1F7425E133EB7FF537FD82F222E18F861BD003FF9035DE26FDB660A594766BFC";
    private const string AndroidCompressDataHash = "8DDE6E78FAA0570567D53EF0320ECB031811EC94675B78B11F8629262C76F8EB";
    private const string AndroidSystemHash = "6983B75019521EB5477DF9446CF785C88C90F719686A3D297F31BEBFEEA83CED";
    private const string AndroidSystemCompressHash = "3F04CC729BCDE6EE3277A59EF4B88004F702B64FE1EC5C32E0F8E90D4AAB4C7A";

    [Fact]
    public void Build_EmptyDirectory_MatchesOfficialAndroidEmptyTreeBaseline()
    {
        using var source = new TempDirectory();
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "empty.img");

        F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken));

        Assert.Equal((long)(96 * MiB), new FileInfo(imagePath).Length);
        Assert.Equal(AndroidEmptyTreeHash, HashFile(imagePath));
        var superblock = ReadSuperblock(imagePath);
        Assert.Equal(F2fsSuperblock.Magic, superblock.MagicValue);
        Assert.Equal(string.Empty, superblock.VolumeName);
        Assert.Equal(Guid.Empty.ToByteArray(true), superblock.Uuid);
        Assert.Equal(0x499u, superblock.Feature);
        Assert.Equal(1, superblock.HotExtensionCount);
    }

    [Fact]
    public void Build_PlainNoSymTree_MatchesOfficialAndroidPlainNoSymBaseline()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "plainnosym.img");

        F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken));

        Assert.Equal((long)(96 * MiB), new FileInfo(imagePath).Length);
        Assert.Equal(AndroidPlainNoSymHash, HashFile(imagePath));
    }

    [Fact]
    public void Build_CompressedPlainNoSymTree_MatchesOfficialAndroidCompressDataBaseline()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "compress-data.img");

        F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, compress: true));

        Assert.Equal((long)(96 * MiB), new FileInfo(imagePath).Length);
        Assert.Equal(AndroidCompressDataHash, HashFile(imagePath));
    }

    [Fact]
    public void Build_AndroidSystemImage_MatchesOfficialSystemBaseline()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "system.img");

        F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, readOnly: true));

        Assert.Equal((long)(96 * MiB), new FileInfo(imagePath).Length);
        Assert.Equal(AndroidSystemHash, HashFile(imagePath));
        var superblock = ReadSuperblock(imagePath);
        Assert.Equal(0x4018u, superblock.Feature);
    }

    [Fact]
    public void Build_AndroidSystemImageCompressed_MatchesOfficialSystemCompressBaseline()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "system-compress.img");

        F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, compress: true, readOnly: true));

        Assert.Equal((long)(96 * MiB), new FileInfo(imagePath).Length);
        Assert.Equal(AndroidSystemCompressHash, HashFile(imagePath));
    }

    [Fact]
    public void Build_StreamOverload_MatchesPathOverloadBytes()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "path.img");
        var options = CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: (long)(64 * MiB));

        F2fsBuilder.Build(source.Path, imagePath, options);
        using var stream = new MemoryStream();
        F2fsBuilder.Build(source.Path, stream, options);

        Assert.Equal(new FileInfo(imagePath).Length, stream.Length);
        Assert.Equal(HashFile(imagePath), HashBytes(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    [Fact]
    public void Build_StreamAtNonZeroPosition_PreservesPrefixAndMatchesPathBytes()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "path.img");
        var options = CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: (long)(64 * MiB));
        F2fsBuilder.Build(source.Path, imagePath, options);
        var prefix = "F2FS-PREFIX"u8.ToArray();
        using var stream = new MemoryStream();
        stream.Write(prefix);
        stream.Position = prefix.Length;

        F2fsBuilder.Build(source.Path, stream, options);

        var buffer = stream.GetBuffer();
        Assert.Equal(prefix, buffer.AsSpan(0, prefix.Length).ToArray());
        Assert.Equal(new FileInfo(imagePath).Length, stream.Length - prefix.Length);
        Assert.Equal(HashFile(imagePath), HashBytes(buffer.AsSpan(prefix.Length, (int)(stream.Length - prefix.Length))));
    }

    [Fact]
    public void BuildWithProgress_PlainNoSymSource_ReportsCumulativePayloadBytesAndMatchesBaseline()
    {
        using var source = new TempDirectory();
        WritePlainNoSymTree(source.Path);
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "progress.img");
        var progress = new RecordingProgress<(long Processed, long Total)>();

        F2fsBuilder.BuildWithProgress(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken), progress);

        Assert.Equal(
            [
                (10L, PlainNoSymPayloadBytes),
                (30L, PlainNoSymPayloadBytes),
                (4_096_153L, PlainNoSymPayloadBytes),
                (PlainNoSymPayloadBytes, PlainNoSymPayloadBytes),
            ],
            progress.Items);
        Assert.Equal(AndroidPlainNoSymHash, HashFile(imagePath));
    }

    [Fact]
    public void Build_DefaultOptionsEmptySource_ProducesValidAndroidImage()
    {
        using var source = new TempDirectory();
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "default.img");
        var progress = new RecordingProgress<(long Processed, long Total)>();

        F2fsBuilder.BuildWithProgress(source.Path, imagePath, null, progress);

        Assert.Empty(progress.Items);
        var length = new FileInfo(imagePath).Length;
        Assert.True(length > 0);
        Assert.Equal(0L, length % (long)(2 * MiB));
        var block = new byte[4096];
        using (var stream = File.OpenRead(imagePath))
        {
            stream.ReadExactly(block);
        }

        Assert.True(F2fsSuperblock.HasMagic(block));
        var superblock = F2fsSuperblock.FromBytes(ReadSuperblockBytes(imagePath));
        Assert.Equal(string.Empty, superblock.VolumeName);
        Assert.Equal(0x499u, superblock.Feature);
        Assert.Equal(1, superblock.HotExtensionCount);
    }

    [Fact]
    public void Build_InvalidOptions_RejectsWithoutCreatingOrReplacingOutput()
    {
        using var source = new TempDirectory();
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "invalid.img");

        var imageSizeError = Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: 0)));
        Assert.Equal("ImageSizeBytes", imageSizeError.ParamName);
        Assert.False(File.Exists(imagePath));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: -4096)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: 4097)));
        var buildTimeError = Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, buildTime: -1)));
        Assert.Equal("BuildTime", buildTimeError.ParamName);
        var kernelVersionError = Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, kernelVersion: new string('v', 257))));
        Assert.Equal("KernelVersion", kernelVersionError.ParamName);
        Assert.Throws<ArgumentException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, mountPoint: "relative")));
        File.WriteAllText(imagePath, "sentinel");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: 0)));
        Assert.Equal("sentinel", File.ReadAllText(imagePath));
        using var stream = new MemoryStream();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            F2fsBuilder.Build(source.Path, stream, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: 0)));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void Build_CancelledToken_ThrowsAndLeavesNoOutput()
    {
        using var source = new TempDirectory();
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "cancelled.img");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(cancellation.Token)));

        Assert.False(File.Exists(imagePath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(output.Path));
    }

    [Fact]
    public void Build_ExplicitCapacityTooSmall_RejectsWithoutPublishing()
    {
        using var source = new TempDirectory();
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "too-small.img");

        Assert.Throws<InvalidOperationException>(() =>
            F2fsBuilder.Build(source.Path, imagePath, CreateParityOptions(TestContext.Current.CancellationToken, imageSizeBytes: (long)(16 * MiB))));

        Assert.False(File.Exists(imagePath));
    }

    private static F2fsOptions CreateParityOptions(CancellationToken cancellationToken, long? imageSizeBytes = (long)(96 * MiB),
        long? buildTime = BuildTimeSeconds, string? kernelVersion = OracleKernelVersion, bool compress = false,
        bool readOnly = false, string? mountPoint = null)
        => new()
        {
            EnableCompression = compress,
            ReadOnly = readOnly,
            MountPoint = mountPoint ?? (readOnly ? "/system" : "/"),
            ImageSizeBytes = imageSizeBytes,
            BuildTime = buildTime,
            KernelVersion = kernelVersion,
            Uuid = Guid.Empty,
            CancellationToken = cancellationToken,
        };

    private static void WritePlainNoSymTree(string root)
    {
        var subdir = Path.Combine(root, "subdir");
        Directory.CreateDirectory(subdir);
        WriteFixtureFile(Path.Combine(root, "blob.bin"), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
        WriteFixtureFile(Path.Combine(root, "hello.txt"), "Hello, F2FS parity!\n"u8.ToArray());
        WriteFixtureFile(Path.Combine(root, "large.bin"), BuildLargePayload());
        WriteFixtureFile(Path.Combine(subdir, "inner.txt"), "inner file\n"u8.ToArray());
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode fileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            const UnixFileMode directoryMode = fileMode | UnixFileMode.UserExecute
                | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            File.SetUnixFileMode(Path.Combine(root, "blob.bin"), fileMode);
            File.SetUnixFileMode(Path.Combine(root, "hello.txt"), fileMode);
            File.SetUnixFileMode(Path.Combine(root, "large.bin"), fileMode);
            File.SetUnixFileMode(Path.Combine(subdir, "inner.txt"), fileMode);
            File.SetUnixFileMode(root, directoryMode);
            File.SetUnixFileMode(subdir, directoryMode);
        }
    }

    private static byte[] BuildLargePayload()
    {
        var unit = "F2FS-PARITY-0123456789ABCDEF\n"u8.ToArray();
        const int size = 4_096_123;
        var payload = new byte[size];
        for (var offset = 0; offset < size; offset += unit.Length)
        {
            var count = Math.Min(unit.Length, size - offset);
            unit.AsSpan(0, count).CopyTo(payload.AsSpan(offset));
        }

        Assert.Equal(LargeBinHash, HashBytes(payload));
        return payload;
    }

    private static void WriteFixtureFile(string path, byte[] content)
    {
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeSeconds(BuildTimeSeconds).UtcDateTime);
    }

    private static byte[] ReadSuperblockBytes(string path)
    {
        var buffer = new byte[3072];
        using var stream = File.OpenRead(path);
        stream.Position = 1024;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static F2fsSuperblock ReadSuperblock(string path) => F2fsSuperblock.FromBytes(ReadSuperblockBytes(path));

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string HashBytes(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    private sealed class RecordingProgress<T> : IProgress<T>
    {
        private readonly List<T> _items = [];

        public IReadOnlyList<T> Items => _items;

        public void Report(T value) => _items.Add(value);
    }
}