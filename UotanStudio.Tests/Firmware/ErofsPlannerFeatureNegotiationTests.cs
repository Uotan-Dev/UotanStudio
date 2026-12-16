using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Guards the explicit feature declaration channel of the ported planner: a declaration matching the words the
/// layout actually derives is accepted and reproduces the automatic build byte for byte, while a declaration that asks
/// for a missing or extra bit is refused instead of having its words fabricated or dropped.
/// <para>守护规划器的显式特性声明通道：与实际布局推导字相符的声明被接受并逐字节复现自动构建，而缺少或多出
/// 位的声明被拒绝，绝不伪造或丢弃其字。</para>
/// </summary>
public sealed class ErofsPlannerFeatureNegotiationTests
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;

    [Fact]
    public void Build_ExplicitFeaturesEqualDerivedWords_WritesIdenticalImage()
    {
        using var source = new TempDirectory();
        WriteFixture(source);
        var derived = ErofsSuperblock.FromImage(BuildPlanned(source.Path, CreateOptions()));
        Assert.NotEqual(0u, derived.FeatureIncompat);
        var options = CreateOptions();
        options.Features = ErofsFeatureSet.FromWords(derived.FeatureCompat, derived.FeatureIncompat);

        var image = BuildPlanned(source.Path, options);

        Assert.Equal(BuildPlanned(source.Path, CreateOptions()), image);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(image)),
            Convert.ToHexString(SHA256.HashData(BuildPlanned(source.Path, CreateOptions()))));
        var requested = ErofsSuperblock.FromImage(image);
        Assert.Equal(derived.FeatureCompat, requested.FeatureCompat);
        Assert.Equal(derived.FeatureIncompat, requested.FeatureIncompat);
    }

    [Fact]
    public void Build_ExplicitFeaturesWithExtraBit_ReturnsNotSupported()
    {
        using var source = new TempDirectory();
        WriteFixture(source);
        var derived = ErofsSuperblock.FromImage(BuildPlanned(source.Path, CreateOptions()));
        var extraBit = ~derived.FeatureIncompat & ErofsSuperblock.IncompatChunkedFile;
        Assert.NotEqual(0u, extraBit);
        var options = CreateOptions();
        options.Features = ErofsFeatureSet.FromWords(derived.FeatureCompat, derived.FeatureIncompat | extraBit);

        var status = BuildDirectly(source.Path, options);

        Assert.Equal(-95, status);
    }

    [Fact]
    public void Build_ExplicitFeaturesMissingBit_ReturnsNotSupported()
    {
        using var source = new TempDirectory();
        WriteFixture(source);
        var derived = ErofsSuperblock.FromImage(BuildPlanned(source.Path, CreateOptions()));
        var missingCompat = derived.FeatureCompat & ~ErofsSuperblock.CompatMtime;
        var missingIncompat = derived.FeatureIncompat & (derived.FeatureIncompat - 1);
        Assert.NotEqual(derived.FeatureCompat, missingCompat);
        Assert.NotEqual(derived.FeatureIncompat, missingIncompat);
        var withoutCompat = CreateOptions();
        withoutCompat.Features = ErofsFeatureSet.FromWords(missingCompat, derived.FeatureIncompat);
        var withoutIncompat = CreateOptions();
        withoutIncompat.Features = ErofsFeatureSet.FromWords(derived.FeatureCompat, missingIncompat);

        Assert.Equal(-95, BuildDirectly(source.Path, withoutCompat));
        Assert.Equal(-95, BuildDirectly(source.Path, withoutIncompat));
    }

    private static int BuildDirectly(string sourcePath, ErofsOptions options)
    {
        using var output = new TempDirectory();
        return ErofsPlannerImageBuilder.Build(sourcePath, Path.Combine(output.Path, "image.erofs"), options);
    }

    private static byte[] BuildPlanned(string sourcePath, ErofsOptions options)
    {
        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        new ErofsBuilder().Build(sourcePath, imagePath, options);
        return File.ReadAllBytes(imagePath);
    }

    private static ErofsOptions CreateOptions() => new()
    {
        BlockSize = BlockSize,
        Uuid = new byte[16],
        BuildTime = BuildTime,
        VolumeName = string.Empty,
        XattrNameFilter = true,
        Compress = true,
        Algorithm = ErofsCompressionAlgorithm.Lz4,
        Lz4HighCompression = true,
        CompressionLevel = 9,
        Fragments = true,
        Dedup = true,
    };

    private static void WriteFixture(TempDirectory source)
    {
        source.WriteBytes("empty.bin", []);
        source.Write("text/readme.txt", "hello erofs golden fixture\n");
        source.WriteBytes("data/block.bin", Deterministic(BlockSize));
        source.WriteBytes("data/multiblock.bin", Deterministic(3 * BlockSize));
        source.Write("compressible.txt", Compressible(64 * 1024));
        source.Write("dir/sub/inner.txt", "inner\n");
        source.Write("tiny/one.txt", "t\n");
        Directory.CreateDirectory(Path.Combine(source.Path, "emptydir"));
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(source.Path, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, pinned);
        }

        foreach (var directory in Directory.EnumerateDirectories(source.Path, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(directory, pinned);
        }

        Directory.SetLastWriteTimeUtc(source.Path, pinned);
    }

    private static byte[] Deterministic(int length)
    {
        var payload = new byte[length];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 31 + index / 7) & 0xFF);
        }

        return payload;
    }

    private static string Compressible(int length)
    {
        var builder = new StringBuilder(length);
        while (builder.Length < length)
        {
            builder.Append("the quick brown fox jumps over the lazy dog 0123456789\n");
        }

        return builder.ToString(0, length);
    }
}