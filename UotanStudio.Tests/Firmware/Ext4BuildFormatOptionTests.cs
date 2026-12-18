using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4BuildFormatOptionTests
{
    private const int SuperOffset = 1024;

    [Fact]
    public void BuildOptions_MapsEveryPackingOptionKey()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BlockSize"] = "2048",
            ["InodeSize"] = "512",
            ["Profile"] = "Modern",
            ["Features"] = "metadata_csum",
            ["VolumeName"] = "vendor",
            ["MountPoint"] = "/vendor",
            ["TargetSizeBytes"] = "16777216",
            ["InodesCount"] = "4096",
            ["InodeRatio"] = "8192",
            ["ReservedBlocksPercent"] = "2.5",
            ["JournalBlocks"] = "1500",
            ["RaidStride"] = "8",
            ["RaidStripeWidth"] = "32",
            ["ReservedUid"] = "1000",
            ["ReservedGid"] = "2000",
            ["FlexBgSize"] = "16",
            ["CopyHostExtendedAttributes"] = "false",
            ["BuildTime"] = "1700000000",
            ["FsConfigPath"] = "cfg",
            ["FileContextsPath"] = "ctx",
        };

        var options = Ext4FormatHandler.BuildOptions(values, CancellationToken.None);

        Assert.Equal(2048, options.BlockSize);
        Assert.Equal(512, options.InodeSize);
        Assert.Equal(Ext4Profile.Modern, options.Profile);
        Assert.Equal("metadata_csum", options.Features);
        Assert.Equal("vendor", options.VolumeName);
        Assert.Equal("/vendor", options.MountPoint);
        Assert.Equal(16_777_216L, options.TargetSizeBytes);
        Assert.Equal(4096U, options.InodesCount);
        Assert.Equal(8192, options.InodeRatio);
        Assert.Equal(2.5, options.ReservedBlocksPercent);
        Assert.Equal(1500, options.JournalBlocks);
        Assert.Equal(8, options.RaidStride);
        Assert.Equal(32L, options.RaidStripeWidth);
        Assert.Equal(1000, options.ReservedUid);
        Assert.Equal(2000, options.ReservedGid);
        Assert.Equal(16, options.FlexBgSize);
        Assert.False(options.CopyHostExtendedAttributes);
        Assert.Equal(1_700_000_000L, options.BuildTime);
        Assert.Equal("cfg", options.FsConfigPath);
        Assert.Equal("ctx", options.FileContextsPath);
    }

    [Fact]
    public void BuildOptions_InvalidValues_ThrowUnsupportedFeatureException()
    {
        var invalid = new (string Key, string Value)[]
        {
            ("Profile", "Future"),
            ("BlockSize", "abc"),
            ("InodeSize", "512x"),
            ("InodesCount", "-1"),
            ("ReservedBlocksPercent", "NaNx"),
            ("CopyHostExtendedAttributes", "maybe"),
        };
        foreach (var (key, value) in invalid)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value };
            Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
                Ext4FormatHandler.BuildOptions(values, CancellationToken.None));
        }
    }

    [Fact]
    public async Task PackAsync_LegacyOptionKeys_ReturnFailureAndPreserveOutput()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "legacy-src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "alpha");
        var output = Path.Combine(temp.Path, "legacy.img");
        var handler = new Ext4FormatHandler();
        var cases = new[]
        {
            ("\"BlockSharingMode\":\"ShareDuplicateData\"", "block sharing"),
            ("\"CapacityPolicy\":\"Minimize\"", "capacity minimization"),
            ("\"EnableSparse\":\"true\"", "sparse hole"),
            ("\"ReadOnly\":\"true\"", "read-only"),
        };
        foreach (var (optionPair, expected) in cases)
        {
            var metadata = "{\"schema\":\"UotanStudio.Firmware.Repack\",\"version\":1,\"formatName\":\"EROFS\",\"sourceFileName\":\"system.img\",\"sourceLength\":1,\"sourceProperties\":{},\"packingOptions\":{" + optionPair + "},\"configuration\":{}}";
            File.WriteAllText(Path.Combine(source, "metadata.json"), metadata, new UTF8Encoding(false));
            File.WriteAllBytes(output, "keep"u8.ToArray());

            var result = await handler.PackAsync(source, output, TestContext.Current.CancellationToken);

            Assert.False(result.Success, optionPair);
            Assert.Contains(expected, result.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("keep"u8.ToArray(), File.ReadAllBytes(output));
        }
    }

    [Fact]
    public async Task PackAsync_FreshDirectory_BuildsDefaultSystemImage()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "fresh-src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "alpha");
        var output = Path.Combine(temp.Path, "fresh.img");

        var result = await new Ext4FormatHandler().PackAsync(source, output, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        var image = File.ReadAllBytes(output);
        Assert.Equal(16L * 1024 * 1024, image.Length);
        Assert.Equal(0x2CU, U32(image, SuperOffset + 0x5C));
        Assert.Equal(0x42U, U32(image, SuperOffset + 0x60));
        Assert.Equal(0x7BU, U32(image, SuperOffset + 0x64));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");
    }

    private static uint U32(byte[] image, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(offset, 4));
}