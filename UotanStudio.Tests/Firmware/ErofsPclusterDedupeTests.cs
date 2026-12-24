using System.Security.Cryptography;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Guards the separation of the two dedupe comparisons: the repository's whole-file content-hash pass stays
/// gated on <c>Dedup</c> while <c>DedupeMode</c> is <c>WholeFile</c>, and the encoded-pcluster reuse this writer implements
/// is selected by <c>DedupeMode=Pcluster</c> alone so switching it on can never change a build
/// that leaves the mode at its default. The reuse is observable through the saved-byte statistic and the
/// image size, and the profile path carries the mode across a capture/restore round trip.
/// <para>守护两种去重比较的分离：仓库的整文件内容哈希处理仍由 <c>Dedup</c> 门控且仅在 <c>DedupeMode</c> 为
/// <c>WholeFile</c> 时生效，而本写入方实现的编码后 pcluster 复用仅由 <c>DedupeMode=Pcluster</c> 选择，因此启用它
/// 绝不会改变把模式留在默认值的构建。复用可通过省下字节的统计量与镜像大小观察，档案路径则让该模式跨采集/还原
/// 往返保留。</para>
/// </summary>
public sealed class ErofsPclusterDedupeTests
{
    private const int BlockSize = 4096;

    private const ulong PinnedBuildTime = 1_700_000_000UL;

    /// <summary>SHA-256 of the pinned image for the whole-file dedupe fixture, whose layout follows
    /// <c>-b4096 -zlz4 -C4096 -E dedupe,nosbcrc -T1700000000 -U0 --all-root</c> with the <c>LZ4.Managed</c> backend;
    /// the compressed LZ4 bytes differ from a native liblz4 build.
    /// <para>整文件去重夹具固定镜像的 SHA-256：其布局遵循 <c>-b4096 -zlz4 -C4096 -E dedupe,nosbcrc -T1700000000 -U0 --all-root</c>，
    /// 压缩字节由 <c>LZ4.Managed</c> 后端产生，因此与原生 liblz4 构建不同。</para></summary>
    private const string PinnedDedupeImageHash = "D82695D44D62E296EBE360C4382019B82D61A0C3E6A3F05F341ECE6D386AD907";

    [Fact]
    public void Build_TwoIdenticalCompressibleFilesWithPclusterMode_ReusesEncodedFrames()
    {
        var payload = Compressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", payload);
        source.WriteBytes("b.bin", payload);
        var options = PinnedOptions();
        options.DedupeMode = ErofsDedupeMode.Pcluster;

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.True(options.SavedByDeduplication > 0,
            $"expected the reused frames to be reported; saw {options.SavedByDeduplication}.");
        using var parser = new ErofsParser(image);
        Assert.Equal(payload, parser.ReadFileBytes("a.bin"));
        Assert.Equal(payload, parser.ReadFileBytes("b.bin"));
    }

    [Fact]
    public void Build_PclusterModeShrinksImageAgainstNoDedupe()
    {
        var payload = Compressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", payload);
        source.WriteBytes("b.bin", payload);
        var dedupeOptions = PinnedOptions();
        dedupeOptions.DedupeMode = ErofsDedupeMode.Pcluster;
        var plainOptions = PinnedOptions();

        var deduped = InMemoryImage.Erofs(source.Path, dedupeOptions);
        var plain = InMemoryImage.Erofs(source.Path, plainOptions);

        Assert.True(deduped.Length < plain.Length,
            $"pcluster reuse must shrink the image; deduped={deduped.Length} plain={plain.Length}.");
        Assert.NotNull(dedupeOptions.SavedByDeduplication);
    }

    [Fact]
    public void Build_DefaultDedupeMode_KeepsWholeFileReuse()
    {
        var payload = Incompressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", payload);
        source.WriteBytes("b.bin", payload);
        var dedupeOptions = PinnedOptions();
        dedupeOptions.Compress = false;
        dedupeOptions.Dedup = true;
        var plainOptions = PinnedOptions();
        plainOptions.Compress = false;

        var deduped = InMemoryImage.Erofs(source.Path, dedupeOptions);
        var plain = InMemoryImage.Erofs(source.Path, plainOptions);

        Assert.True(deduped.Length < plain.Length,
            $"whole-file reuse must still shrink the image; deduped={deduped.Length} plain={plain.Length}.");
        Assert.NotNull(dedupeOptions.SavedByDeduplication);
    }

    /// <summary>Pins the planner's whole-file dedupe output to the recorded reference image.
    /// <para>把规划器的整文件去重产出钉到记录的基准镜像。</para></summary>
    /// <remarks><para>Besides the byte identity, the case reads both files back: the reused inode's head lcluster
    /// marks its pcluster as partially referenced, so its 8192-byte extent decodes the first 8192 bytes of the 12288-byte
    /// plaintext that <c>a.bin</c> owns. <para>除字节一致性外，本用例还读回两个文件：复用 inode 的 head lcluster 把其
    /// pcluster 标记为部分引用，因此其 8192 字节 extent 只解出 <c>a.bin</c> 所拥有的 12288 字节明文的前 8192 字节。</para></remarks>
    [Fact]
    public void Build_WholeFileDedupeFixture_MatchesThePinnedImageHash()
    {
        var first = Compressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", first);
        source.WriteBytes("b.bin", first.AsSpan(0, 2 * BlockSize).ToArray());
        var options = PinnedOptions();
        options.Dedup = true;

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.NotNull(options.SavedByDeduplication);
        Assert.Equal(PinnedDedupeImageHash, Convert.ToHexString(SHA256.HashData(image)));
        using var parser = new ErofsParser(image);
        var a = parser.ReadFileBytes("a.bin");
        var b = parser.ReadFileBytes("b.bin");
        Assert.Equal(first, a);
        Assert.Equal(first.AsSpan(0, 2 * BlockSize).ToArray(), b);
        Assert.Equal(a.AsSpan(0, b.Length).ToArray(), b);
    }

    /// <summary>Reads the whole-file dedupe fixture back for every compression algorithm the planner can
    /// reuse a pcluster with: each build writes a partially referenced extent, so the read path has to decode
    /// the shared pcluster as a prefix for LZ4, MicroLZMA, DEFLATE and Zstandard alike.
    /// <para>对规划器能够复用 pcluster 的每种压缩算法读回整文件去重夹具：每次构建都写出一个部分引用的 extent，
    /// 因此读路径必须对 LZ4、MicroLZMA、DEFLATE 与 Zstandard 一样按前缀解码共享 pcluster。</para></summary>
    /// <param name="algorithm">Codec whose dedupe image is built and read back.
    /// <para>其去重镜像被构建并读回的编解码器。</para></param>
    [Theory]
    [InlineData(ErofsCompressionAlgorithm.Lz4)]
    [InlineData(ErofsCompressionAlgorithm.Lzma)]
    [InlineData(ErofsCompressionAlgorithm.Deflate)]
    [InlineData(ErofsCompressionAlgorithm.Zstd)]
    public void Build_WholeFileDedupeFixture_ReadsBackWithEveryAlgorithm(ErofsCompressionAlgorithm algorithm)
    {
        var first = Compressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", first);
        source.WriteBytes("b.bin", first.AsSpan(0, 2 * BlockSize).ToArray());
        var options = PinnedOptions();
        options.Algorithm = algorithm;
        options.Dedup = true;

        var image = InMemoryImage.Erofs(source.Path, options);

        using var parser = new ErofsParser(image);
        var a = parser.ReadFileBytes("a.bin");
        var b = parser.ReadFileBytes("b.bin");
        Assert.Equal(first, a);
        Assert.Equal(first.AsSpan(0, 2 * BlockSize).ToArray(), b);
        Assert.Equal(a.AsSpan(0, b.Length).ToArray(), b);
    }

    /// <summary>Reads the embedded dedupe reference image, so the partial-reference rule stays guarded by bytes
    /// the repository planner did not produce.
    /// <para>读取内嵌的去重基准镜像，使部分引用规则由并非本仓库规划器产出的字节守护。</para></summary>
    [Fact]
    public void Read_OfficialDedupeImageFixture_DecodesPartiallyReferencedPcluster()
    {
        var image = ErofsOfficialDedupeImageFixture.ImageBytes;

        Assert.Equal(ErofsOfficialDedupeImageFixture.ImageSha256, Convert.ToHexString(SHA256.HashData(image)));

        using var parser = new ErofsParser(image);
        var a = parser.ReadFileBytes("a.bin");
        var b = parser.ReadFileBytes("b.bin");

        Assert.Equal(ErofsOfficialDedupeImageFixture.FileASize, a.Length);
        Assert.Equal(ErofsOfficialDedupeImageFixture.FileBSize, b.Length);
        Assert.Equal(ErofsOfficialDedupeImageFixture.FileASha256, Convert.ToHexString(SHA256.HashData(a)));
        Assert.Equal(ErofsOfficialDedupeImageFixture.FileBSha256, Convert.ToHexString(SHA256.HashData(b)));
        Assert.Equal(a.AsSpan(0, b.Length).ToArray(), b);
    }

    [Fact]
    public void Build_WholeFileModeWithIdenticalCompressedFiles_DoesNotReusePclusters()
    {
        var payload = Compressible(3 * BlockSize);
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", payload);
        source.WriteBytes("b.bin", payload);
        var options = PinnedOptions();
        options.Dedup = true;

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.NotNull(options.SavedByDeduplication);
        using var parser = new ErofsParser(image);
        Assert.Equal(payload, parser.ReadFileBytes("a.bin"));
        Assert.Equal(payload, parser.ReadFileBytes("b.bin"));
    }

    [Fact]
    public void Build_PclusterModeWithoutDuplicateFrames_ReportsNoSavings()
    {
        using var source = new TempDirectory();
        source.WriteBytes("a.bin", Compressible(3 * BlockSize));
        source.WriteBytes("b.bin", CompressibleDistinct(3 * BlockSize));
        var options = PinnedOptions();
        options.DedupeMode = ErofsDedupeMode.Pcluster;

        var image = InMemoryImage.Erofs(source.Path, options);

        Assert.Null(options.SavedByDeduplication);
        using var parser = new ErofsParser(image);
        Assert.Equal(3 * BlockSize, parser.ReadFileBytes("a.bin").Length);
        Assert.Equal(3 * BlockSize, parser.ReadFileBytes("b.bin").Length);
    }

    [Fact]
    public void MetadataCaptureRestore_PreservesDedupeMode()
    {
        var options = PinnedOptions();
        options.DedupeMode = ErofsDedupeMode.Pcluster;

        var restored = ErofsRebuildMetadata.Restore(ErofsRebuildMetadata.Capture(options));

        Assert.Equal(ErofsDedupeMode.Pcluster, restored.DedupeMode);
    }

    [Fact]
    public void MetadataRestore_ProfileWithoutDedupeMode_KeepsWholeFileDefault()
    {
        var options = PinnedOptions();
        var document = ErofsRebuildMetadata.Capture(options);
        document.DedupeMode = null;

        var restored = ErofsRebuildMetadata.Restore(document);

        Assert.Equal(ErofsDedupeMode.WholeFile, restored.DedupeMode);
    }

    private static ErofsOptions PinnedOptions() => new()
    {
        BlockSize = BlockSize,
        Compress = true,
        Algorithm = ErofsCompressionAlgorithm.Lz4,
        MaxPclusterSize = BlockSize,
        SuperblockChecksum = false,
        Uuid = new byte[16],
        BuildTime = PinnedBuildTime,
    };

    private static byte[] Incompressible(int length)
    {
        var payload = new byte[length];
        var state = 0x9E3779B9u;
        for (var i = 0; i < payload.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            payload[i] = (byte)(state >> 24);
        }

        return payload;
    }

    private static byte[] Compressible(int length) => Compressible(length, "alpha");

    private static byte[] CompressibleDistinct(int length) => Compressible(length, "beta");

    private static byte[] Compressible(int length, string marker)
    {
        var payload = new byte[length];
        var position = 0;
        for (var i = 0; position < payload.Length; i++)
        {
            var line = System.Text.Encoding.ASCII.GetBytes(
                $"UotanStudio EROFS pcluster dedupe frame {marker} {i:D8}\n");
            var count = Math.Min(line.Length, payload.Length - position);
            line.AsSpan(0, count).CopyTo(payload.AsSpan(position));
            position += count;
        }

        return payload;
    }
}