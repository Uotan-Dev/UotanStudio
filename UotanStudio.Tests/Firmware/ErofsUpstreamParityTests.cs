using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsUpstreamParityTests
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;

    [Fact]
    public void Build_PlainFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false);

        Assert.Equal(122880, image.Length);
        Assert.Equal(
            "718BD8EE2357167D36F95427E8A0B75BE2ED7382D93A071F5B90E0193D3BE3E5",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_Lz4HighFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "72270596591F9D3059AC10A7C0D46BD74E8B507B3FA08E1E107CA3A46F1A1105",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_DeflateFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Deflate, compress: true, level: 1);

        Assert.Equal(28672, image.Length);
        Assert.Equal(
            "4B152A22BD3D9B4757F8AE8C6E785543739159F39BBC6234A48A6408C5C8C8D5",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_LegacyCompressionIndexes_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9,
            legacyIndexes: true);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "959117D5F2313067227C2D293CEEA73BACDA4E9957F4A60C5079C193CAD06FDB",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_ZtailpackingFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9,
            ztailpacking: true);

        Assert.Equal(8192, image.Length);
        Assert.Equal(
            "C53663D07A3FD844987D2F8EF8314E59398A760CA7FF2E4336B82A5665BC8B9F",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_LinkedFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WriteLinkedFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false);

        Assert.Equal(118784, image.Length);
        Assert.Equal(
            "F3A24DF1FFF31D0EDBDEC54ADE9C69D0C075E558A8314C3F4DB0177BF1EEF268",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_48BitLayout_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false, use48Bit: true);

        Assert.Equal(122880, image.Length);
        Assert.Equal(
            "D3CDB65349B151F706B98EABB1ADB5432DCEC39D1CA4C87FD2E2F1E7FF6E7BD0",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_XattrFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WriteXattrFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: false);
        options.FileXattrs = XattrFixtureAttributes();

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(8192, image.Length);
        Assert.Equal(
            "A86D6223E042A76F4AA6933C39C316ECE61C4F2CDB4CA8A7CB439E598357BDD1",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_LinkedFixtureWithLz4High_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WriteLinkedFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "81927CF6003AD53EB0C30FC73D8A71C798266C880AD0ABF13BDA01E4931D7960",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_Lz4FastFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "0A8CCA553CFFE50ACCE5C366D7BBDC3DC14DD3417C4E83D6D024AD1D4D4D23C3",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_FragmentsFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 9, fragments: true);

        Assert.Equal(8192, image.Length);
        Assert.Equal(
            "1B583DD47E1821B4FE984F88086B9AD14F2A310B0822FC390F782DA2F63A7D8C",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_FragmentsWithDedupe_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 9, fragments: true, dedup: true);

        Assert.Equal(8192, image.Length);
        Assert.Equal(
            "9DAE91067ABA5ED167F23B0E8280BD26589826D3B2533FFBCE3C9A1A35111138",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_CompressedDirectories_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 9, compressDirectories: true);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "1D3595F9C5ED030A3D8A93D53D0DD15FFA1D699532ED9D1A250DCE8918B5168D",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_LinkedFixtureWithLz4Optimal_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WriteLinkedFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 12);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "D224A25A1A8242B330CEF4DD3AE783570927E9615E06F10A1750286C092D9178",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_LongXattrPrefix_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        source.Write("a.txt", "a\n");
        source.Write("b.txt", "b\n");
        source.Write("c.txt", "c\n");
        PinTimestamps(source.Path);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: false);
        options.XattrNamePrefixes = ["user.long."];
        options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            ["a.txt"] = [Entry("user.long.alpha", "1"), Entry("user.short", "2")],
            ["b.txt"] = [Entry("user.long.beta", "3")],
            ["c.txt"] = [Entry("user.long.alpha", "1")],
        };

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(4096, image.Length);
        Assert.Equal(
            "0AE2B44D26BFB1AF0ED02CAF3C405C0241D1460F0CE330691EABD53DAFEC2A55",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_MetaboxFixture_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false, metabox: true);

        Assert.Equal(126976, image.Length);
        Assert.Equal(
            "8BAE7CD8823C161C4688AFEF9DB90A61C2670F1405601A0B31BBB0943F67A439",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_MetaboxWithLz4High_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 9, metabox: true);

        Assert.Equal(24576, image.Length);
        Assert.Equal(
            "147BF43A091CA959127AE3AF70915DF059BA506EAB465FFA8EF30842352989BD",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_ChunkedFile_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false, chunkSize: BlockSize);

        Assert.Equal(126976, image.Length);
        Assert.Equal(
            "9F084299055CB7B26D5A9A796DD959F208BC6847FEB48708052F0C67CD3EEBFE",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_512ByteBlocks_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false,
            fsBlockSize: 512);

        Assert.Equal(121344, image.Length);
        Assert.Equal(
            "66988B2BB30AC5B3D5626E2D6B19B225C02C6F1799C59D56DED8BC290B5E78AD",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_512ByteBlocksWithLz4High_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true,
            level: 9, fsBlockSize: 512);

        Assert.Equal(23552, image.Length);
        Assert.Equal(
            "FE302DEE58D2258601C32C67257DF0F303495011AF5EFB98F0885DCA17912A35",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_512ByteBlocksWithChunks_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var image = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false, chunkSize: 512,
            fsBlockSize: 512);

        Assert.Equal(36864, image.Length);
        Assert.Equal(
            "01A3E65C4E032EB30DFCD26DE63C2C13FF20EA1B72DE186AEBEA028FAC1BE739",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_ZstdWithDictionary_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Zstd, compress: true);
        options.DictionarySize = 65536;

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(20480, image.Length);
        Assert.Equal(
            "FD4522E2B8D80FAA31CE4C8CE289B592C3575874CD6521CCF59A9C9AF2FDC94B",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_PackedPclusterSize_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9,
            fragments: true);
        options.MaxPclusterSize = 8192;
        options.PackedPclusterSize = 8192;

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(8192, image.Length);
        Assert.Equal(
            "CFCF09A8E88D1CA89C03EDA2729A5CBE280943E522AD3A9504862A35A365BCE6",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_Metazone_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: false);
        options.Metazone = true;

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(126976, image.Length);
        Assert.Equal(
            "FACF4F89037F87D26CC26FDBC147FD0D9E9175E844CBE1F0DB9C758D46528FE3",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_PreserveMtime_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        source.Write("old.txt", "old content");
        source.Write("same.txt", "same content");
        source.Write("future.txt", "future content");
        File.SetLastWriteTimeUtc(Path.Combine(source.Path, "old.txt"), UnixTime(1_600_000_000));
        File.SetLastWriteTimeUtc(Path.Combine(source.Path, "same.txt"), UnixTime(1_700_000_000));
        File.SetLastWriteTimeUtc(Path.Combine(source.Path, "future.txt"), UnixTime(1_800_000_000));
        Directory.SetLastWriteTimeUtc(source.Path, UnixTime(1_700_000_000));

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: false);
        options.TimestampPolicy = UotanStudio.FileSystem.Erofs.Planner.ErofsTimestampPolicy.None;

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(4096, image.Length);
        Assert.Equal(
            "AD6351E647E94EA6E7D7D2BDA9AA9AA2D9B68F505AB364FF37E7043E4E297212",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_CompressHints_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: true, highCompression: true, level: 9);
        options.CompressHints = ["# comment", "0 compressible.txt"];

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(114688, image.Length);
        Assert.Equal(
            "1EC39F2F28383CC56660C577D8009C1233D14323B64EC19D7BEB250989B6E339",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_UncompressedFragmentsWithPrefix_MatchesOfficialMkfsErofsImage()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var options = CreateOptions(ErofsCompressionAlgorithm.Lz4, compress: false, fragments: true);
        options.XattrNamePrefixes = ["user.long."];

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(source.Path, imagePath, options);
        var image = File.ReadAllBytes(imagePath);

        Assert.Equal(122880, image.Length);
        Assert.Equal(
            "E72A86C1BC9F1565A9706157F1601D8A3DDF3FF5A57A9631F4B20ABDE284831F",
            Convert.ToHexString(SHA256.HashData(image)));
    }

    [Fact]
    public void Build_PlainFixture_IsDeterministic()
    {
        using var source = new TempDirectory();
        WritePlainFixture(source);

        var first = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false);
        var second = BuildPlanned(source.Path, ErofsCompressionAlgorithm.Lz4, compress: false);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(first)), Convert.ToHexString(SHA256.HashData(second)));
    }

    private static void WriteXattrFixture(TempDirectory source)
    {
        source.Write("attr-one.txt", "one\n");
        source.Write("attr-two.txt", "two\n");
        source.Write("empty-value.txt", "empty\n");
        source.Write("shared-a.txt", "shared\n");
        source.Write("dir/attr-three.txt", "three\n");
        source.Write("dir/sub/deep.txt", "deep\n");
        source.WriteBytes("binary.bin", Binary(5000));
        Assert.True(CreateHardLink(Path.Combine(source.Path, "shared-b.txt"),
            Path.Combine(source.Path, "shared-a.txt")));
        Assert.True(CreateHardLink(Path.Combine(source.Path, "shared-c.txt"),
            Path.Combine(source.Path, "shared-a.txt")));
        File.CreateSymbolicLink(Path.Combine(source.Path, "link-to-attr.txt"), "attr-one.txt");

        PinTimestamps(source.Path);
    }

    private static Dictionary<string, IReadOnlyList<ErofsXattrEntry>> XattrFixtureAttributes()
    {
        var blob = new byte[300];
        for (var index = 0; index < blob.Length; index++)
        {
            blob[index] = (byte)((index * 7 + 3) & 0xFF);
        }

        return new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            [""] = [Entry("user.root", "r")],
            ["attr-one.txt"] = [Entry("user.color", "blue"), Entry("user.tag", "alpha")],
            ["attr-two.txt"] = [Entry("user.color", "blue"), Entry("user.size", "small")],
            ["dir"] = [Entry("user.dirattr", "yes")],
            ["dir/attr-three.txt"] = [Entry("user.color", "blue"), Entry("user.note", "three")],
            ["dir/sub/deep.txt"] = [Entry("user.deep", "1"), Entry("user.blob", blob)],
            ["shared-a.txt"] = [Entry("user.shared", "common")],
            ["empty-value.txt"] = [Entry("user.empty", Array.Empty<byte>())],
            ["binary.bin"] = [Entry("user.bin", [0x00, 0x01, 0x02, 0xFF, 0xFE, 0x41, 0x00])],
        };
    }

    private static ErofsXattrEntry Entry(string name, string value) => Entry(name, Encoding.ASCII.GetBytes(value));

    private static ErofsXattrEntry Entry(string name, byte[] value) => new() { Name = name, Value = value };

    private static byte[] Binary(int length)
    {
        var payload = new byte[length];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 37 + 11) & 0xFF);
        }

        return payload;
    }

    private static void PinTimestamps(string root)
    {
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, pinned);
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(directory, pinned);
        }

        Directory.SetLastWriteTimeUtc(root, pinned);
    }

    private static byte[] BuildPlanned(string sourcePath, ErofsCompressionAlgorithm algorithm, bool compress,
        bool highCompression = false, int level = 1, bool legacyIndexes = false, bool ztailpacking = false,
        bool use48Bit = false, bool fragments = false, bool dedup = false, bool compressDirectories = false,
        bool metabox = false, int chunkSize = 0, int fsBlockSize = BlockSize)
    {
        var options = CreateOptions(algorithm, compress, highCompression, level, legacyIndexes, ztailpacking, use48Bit,
            fragments, dedup, compressDirectories, metabox, chunkSize, fsBlockSize);

        using var output = new TempDirectory();
        var imagePath = Path.Combine(output.Path, "image.erofs");
        BuildPlannedImage(sourcePath, imagePath, options);
        return File.ReadAllBytes(imagePath);
    }

    private static ErofsOptions CreateOptions(ErofsCompressionAlgorithm algorithm, bool compress,
        bool highCompression = false, int level = 1, bool legacyIndexes = false, bool ztailpacking = false,
        bool use48Bit = false, bool fragments = false, bool dedup = false, bool compressDirectories = false,
        bool metabox = false, int chunkSize = 0, int fsBlockSize = BlockSize)
    {
        return new ErofsOptions
        {
            Compress = compress,
            Algorithm = algorithm,
            Lz4HighCompression = highCompression,
            CompressionLevel = level,
            BlockSize = fsBlockSize,
            Uuid = new byte[16],
            BuildTime = BuildTime,
            AllRoot = true,
            VolumeName = string.Empty,
            XattrNameFilter = true,
            UseLegacyCompressionIndexes = legacyIndexes,
            CompressedTailPacking = ztailpacking,
            Use48BitLayout = use48Bit,
            Fragments = fragments,
            Dedup = dedup,
            CompressDirectories = compressDirectories,
            Metabox = metabox,
            MetaboxPclusterSize = metabox ? BlockSize : 0,
            ChunkSize = chunkSize,
        };
    }

    private static void WritePlainFixture(TempDirectory source)
    {
        source.WriteBytes("empty.bin", []);
        source.Write("text/readme.txt", "hello erofs golden fixture\n");
        source.WriteBytes("data/block.bin", Deterministic(BlockSize));
        source.WriteBytes("data/multiblock.bin", Deterministic(3 * BlockSize));
        source.Write("compressible.txt", Compressible(96 * 1024));
        source.Write("dir/sub/inner.txt", "inner\n");
        source.WriteBytes("dir/one-block.bin", Deterministic(BlockSize));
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

    private static void WriteLinkedFixture(TempDirectory source)
    {
        source.Write("a/b/c/deep.txt", "deep\n");
        source.Write("top.txt", "top\n");
        source.WriteBytes("zero.bin", []);
        source.WriteBytes("tail-4097.bin", Deterministic(4097, seed: 1));
        source.WriteBytes("tail-5000.bin", Deterministic(5000, seed: 2));
        source.WriteBytes("big-100k.bin", Deterministic(102400, seed: 3));
        for (var index = 0; index < 40; index++)
        {
            source.Write($"many/f{index:D2}.txt", $"file {index}\n");
        }

        Directory.CreateDirectory(Path.Combine(source.Path, "empty-dir"));
        File.CreateSymbolicLink(Path.Combine(source.Path, "link-to-top.txt"), "top.txt");
        Assert.True(CreateHardLink(Path.Combine(source.Path, "hard-top.txt"),
            Path.Combine(source.Path, "top.txt")));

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

    private static bool CreateHardLink(string fileName, string existingFileName)
        => OperatingSystem.IsWindows()
            ? CreateHardLinkWindows(fileName, existingFileName, IntPtr.Zero)
            : Link(existingFileName, fileName) == 0;

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLinkWindows(string fileName, string existingFileName, IntPtr linkAttribute);

    [DllImport("libc", SetLastError = true, EntryPoint = "link")]
    private static extern int Link(string oldPath, string newPath);

    private static void BuildPlannedImage(string sourcePath, string imagePath, ErofsOptions options)
    {
        new ErofsBuilder().Build(sourcePath, imagePath, options);
    }

    private static DateTime UnixTime(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;

    private static byte[] Deterministic(int length, int seed = 0)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)((i * 31 + i / 7 + seed * 13) & 0xFF);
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