using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4CapacityPolicyTests
{
    [Fact]
    public void Build_ExplicitTargetSize_WritesRequestedCapacityWithSystemProfile()
    {
        using var temp = new TempDirectory();
        temp.WriteBytes("root/system/build.prop", "ro.product.name=uotan\n"u8.ToArray());
        var output = Path.Combine(temp.Path, "system.img");
        const long targetSize = 8 * 1024 * 1024;

        Ext4Builder.Build(Path.Combine(temp.Path, "root"), output, new Ext4Options
        {
            TargetSizeBytes = targetSize,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        Assert.Equal(targetSize, new FileInfo(output).Length);
        using (var parser = new Ext4Parser(output))
        {
            Assert.Equal(targetSize, parser.PartitionSize);
            Assert.Contains(parser.ListFiles(), entry => entry.Path == "system/build.prop");
        }

        var image = File.ReadAllBytes(output);
        var superblock = image.AsSpan(1024, 1024);
        Assert.Equal(2048U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x04..]));
        Assert.Equal(20U, BinaryPrimitives.ReadUInt32LittleEndian(superblock[0x08..]));
        Assert.Equal("system", System.Text.Encoding.UTF8.GetString(superblock[0x78..0x88]).TrimEnd('\0'));
        Assert.Equal("/system", System.Text.Encoding.UTF8.GetString(superblock[0x88..0xC8]).TrimEnd('\0'));
    }

    [Fact]
    public void Build_TargetTooSmall_PreservesExistingDestination()
    {
        using var temp = new TempDirectory();
        temp.WriteBytes("root/large.bin", new byte[2 * 1024 * 1024]);
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "system.img");
        var existing = "existing"u8.ToArray();
        File.WriteAllBytes(output, existing);

        Assert.Throws<InvalidOperationException>(() => Ext4Builder.Build(Path.Combine(temp.Path, "root"), output,
            new Ext4Options
            {
                TargetSizeBytes = 4096,
                CancellationToken = TestContext.Current.CancellationToken,
            }));

        Assert.Equal(existing, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }

    [Fact]
    public void Build_UnsupportedLegacyValues_PreserveExistingDestination()
    {
        using var temp = new TempDirectory();
        temp.WriteBytes("root/file", "content"u8.ToArray());
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var output = Path.Combine(outputDirectory, "system.img");
        var existing = "existing"u8.ToArray();
        File.WriteAllBytes(output, existing);
        var source = Path.Combine(temp.Path, "root");

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, output, new Ext4Options { BlockSize = 123 }));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, output, new Ext4Options { InodeSize = 128 }));
        Assert.Throws<ArgumentException>(() =>
            Ext4Builder.Build(source, output, new Ext4Options { TargetSizeBytes = 4096 + 1 }));
        Assert.Throws<FileNotFoundException>(() =>
            Ext4Builder.Build(source, output, new Ext4Options
            {
                FsConfigPath = Path.Combine(temp.Path, "missing.fs_config"),
            }));

        Assert.Equal(existing, File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFiles(outputDirectory));
    }
}