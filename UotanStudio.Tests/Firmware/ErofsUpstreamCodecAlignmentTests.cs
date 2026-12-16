using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>Checks that codec selection, levels, dictionaries and windows follow the format definitions,
/// including the secondary-algorithm HEAD2 layout. <para>检查编解码器选择、等级、字典与窗口是否遵循格式定义，
/// 并覆盖次算法 HEAD2 布局。</para></summary>
public class ErofsUpstreamCodecAlignmentTests
{
    private const int BlockSize = 4096;

    [Theory]
    [InlineData(-1, 6, false)]
    [InlineData(0, 0, false)]
    [InlineData(4, 4, false)]
    [InlineData(6, 6, false)]
    [InlineData(9, 9, false)]
    [InlineData(100, 0, true)]
    [InlineData(105, 5, true)]
    [InlineData(109, 9, true)]
    public void ResolveLzmaPreset_UpstreamLevels_MapToPresetAndExtreme(int level, int preset, bool extreme)
    {
        var resolved = ErofsCompressionLevel.ResolveLzmaPreset(level);

        Assert.Equal(preset, resolved.Preset);
        Assert.Equal(extreme, resolved.Extreme);
    }

    [Fact]
    public void Validate_LzmaLevelInPresetGap_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lzma, 10));

    [Theory]
    [InlineData(12, 12)]
    [InlineData(0, 0)]
    [InlineData(-1, 9)]
    public void Validate_Lz4HighCompression_FollowsUpstreamDefaultAndCeiling(int level, int expected)
        => Assert.Equal(expected,
            ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lz4, level, highCompression: true));

    [Fact]
    public void Validate_Lz4HighCompressionAboveMaximum_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lz4, 13, highCompression: true));

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-100)]
    public void Validate_PlainLz4_ReturnsLevelUnchanged(int level)
        => Assert.Equal(level, ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lz4, level));

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(-100, 1)]
    [InlineData(0, 0)]
    [InlineData(9, 9)]
    public void ResolveDeflateLevel_NegativeUsesDefault(int level, int expected)
        => Assert.Equal(expected, ErofsCompressionLevel.ResolveDeflateLevel(level));

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void Validate_DeflateNegative_IsAccepted(int level)
        => Assert.Equal(level, ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Deflate, level));

    [Fact]
    public void Validate_DeflateAboveMaximum_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Deflate, 10));

    [Theory]
    [InlineData(-100)]
    [InlineData(-1)]
    public void Validate_LzmaNegative_IsAccepted(int level)
        => Assert.Equal(level, ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lzma, level));

    [Fact]
    public void Validate_LzmaAboveMaximum_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Lzma, 110));

    [Theory]
    [InlineData(-200000, -200000)]
    [InlineData(-131073, -131073)]
    [InlineData(-131072, -131072)]
    [InlineData(-5, -5)]
    [InlineData(0, 0)]
    [InlineData(22, 22)]
    public void Validate_ZstdPassesNegativeToTheEngine(int level, int expected)
        => Assert.Equal(expected, ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Zstd, level));

    [Fact]
    public void Validate_ZstdAboveMaximum_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => ErofsCompressionLevel.Validate(ErofsCompressionAlgorithm.Zstd, 23));

    [Fact]
    public void ParseSelection_LibDeflateToken_MapsToDeflateEncoder()
    {
        var selection = ErofsAlgorithmSelectors.ParseSelection("libdeflate");

        Assert.Equal(ErofsCompressionAlgorithm.Deflate, selection.Algorithm);
        Assert.False(selection.Lz4HighCompression);
        Assert.Equal(ErofsDeflateEncoder.LibDeflate, selection.DeflateEncoder);
        Assert.Contains(ErofsAlgorithmSelectors.LibDeflate, ErofsAlgorithmSelectors.Ordered);
        Assert.Equal("libdeflate", ErofsAlgorithmSelectors.Normalize("LIBDEFLATE"));
    }

    [Fact]
    public void Normalize_KiteAlias_ResolvesToDeflateWithoutJoiningThePickerList()
    {
        Assert.Equal(ErofsAlgorithmSelectors.Deflate, ErofsAlgorithmSelectors.Normalize("kite"));
        Assert.Equal(ErofsAlgorithmSelectors.Deflate, ErofsAlgorithmSelectors.Normalize("KITE"));
        Assert.DoesNotContain(ErofsAlgorithmSelectors.Kite, ErofsAlgorithmSelectors.Ordered);
    }

    [Fact]
    public void Build_ZstdDefaultWindowLog_DerivesFromUpstreamDictionary()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x5A, 16 * 1024).ToArray());

        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Algorithm = ErofsCompressionAlgorithm.Zstd,
            SuperblockChecksum = false,
        });

        var superblock = ErofsSuperblock.FromImage(image);
        var offset = 1024 + 128 + superblock.SbExtSlots * 16;
        Assert.Equal(6, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset)));
        Assert.Equal(5, image[offset + 3]);
        Assert.Equal(payload(source), ReadFile(image));
    }

    [Fact]
    public void Validate_DeflateDictionaryBelowFixedWindow_IsRejected()
    {
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Deflate,
            DictionarySize = 8192,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Fact]
    public void Build_DeflateWindowBits_DoesNotChangeTheRecordedConfiguration()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x71, 12 * 1024).ToArray());

        static ErofsOptions Options(int windowBits) => new()
        {
            BlockSize = BlockSize,
            Algorithm = ErofsCompressionAlgorithm.Deflate,
            WindowBits = windowBits,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = 1_700_000_000UL,
        };

        var narrowed = InMemoryImage.Erofs(source.Path, Options(13));
        var automatic = InMemoryImage.Erofs(source.Path, Options(0));
        Assert.Equal(automatic, narrowed);

        var superblock = ErofsSuperblock.FromImage(narrowed);
        var offset = 1024 + 128 + superblock.SbExtSlots * 16;
        Assert.Equal(6, BinaryPrimitives.ReadUInt16LittleEndian(narrowed.AsSpan(offset)));
        Assert.Equal(0x0F, narrowed[offset + 2]);
        Assert.Equal(0, narrowed[offset + 3]);
        Assert.Equal(payload(source), ReadFile(narrowed));
    }

    [Theory]
    [InlineData(ErofsCompressionAlgorithm.Lzma, -1)]
    [InlineData(ErofsCompressionAlgorithm.Lzma, 109)]
    [InlineData(ErofsCompressionAlgorithm.Deflate, -1)]
    [InlineData(ErofsCompressionAlgorithm.Zstd, -5)]
    [InlineData(ErofsCompressionAlgorithm.Zstd, -100)]
    [InlineData(ErofsCompressionAlgorithm.Zstd, -131072)]
    public void Build_UpstreamLevels_RoundTrip(ErofsCompressionAlgorithm algorithm, int level)
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x4D, 24 * 1024).ToArray());

        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Algorithm = algorithm,
            CompressionLevel = level,
            SuperblockChecksum = false,
        });

        Assert.Equal(payload(source), ReadFile(image));
    }

    [Theory]
    [InlineData(ErofsCompressionAlgorithm.Deflate, 65536)]
    [InlineData(ErofsCompressionAlgorithm.Zstd, 3000)]
    [InlineData(ErofsCompressionAlgorithm.Lzma, 2048)]
    public void Validate_DictionaryOutsideCodecRange_IsRejected(ErofsCompressionAlgorithm algorithm, int dictionarySize)
    {
        var options = new ErofsOptions { Algorithm = algorithm, DictionarySize = dictionarySize };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Fact]
    public void Validate_SecondaryAlgorithmEqualToPrimary_IsRejected()
    {
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            SecondaryAlgorithm = ErofsCompressionAlgorithm.Lz4,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    private static byte[] payload(TempDirectory source)
        => File.ReadAllBytes(Path.Combine(source.Path, "data.bin"));

    private static byte[] ReadFile(byte[] image)
    {
        using var parser = new ErofsParser(image);
        return parser.ReadFileBytes("data.bin");
    }
}