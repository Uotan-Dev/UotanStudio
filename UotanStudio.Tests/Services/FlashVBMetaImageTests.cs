using System.Buffers.Binary;
using UotanStudio.Firmware.Formats.Avb.Signing;
using UotanStudio.Services.Flash;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class FlashVBMetaImageTests
{
    [Theory]
    [InlineData("--disable-verity --disable-verification", AvbVBMetaFlag.HashtreeDisabled | AvbVBMetaFlag.VerificationDisabled)]
    [InlineData("--disable-verity", AvbVBMetaFlag.HashtreeDisabled)]
    [InlineData("--disable-verification", AvbVBMetaFlag.VerificationDisabled)]
    [InlineData(null, AvbVBMetaFlag.HashtreeDisabled | AvbVBMetaFlag.VerificationDisabled)]
    public void ResolveDisableFlags_Command_SelectsExpectedFlags(string? command, AvbVBMetaFlag expected)
    {
        Assert.Equal(expected, FlashVBMetaImage.ResolveDisableFlags(command));
    }

    [Theory]
    [InlineData("--disable-verity --disable-verification", 3u)]
    [InlineData("--disable-verity", 1u)]
    [InlineData("--disable-verification", 2u)]
    public async Task PrepareAsync_SelectedCommand_WritesRequestedFlagsOnly(string command, uint expectedFlags)
    {
        var directory = Path.Combine(Path.GetTempPath(), "uotan-avb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "vbmeta.img");
            await File.WriteAllBytesAsync(source, CreateVBMeta(0), TestContext.Current.CancellationToken);
            var output = await FlashVBMetaImage.PrepareAsync(
                source, FlashVBMetaImage.ResolveDisableFlags(command), TestContext.Current.CancellationToken);
            try
            {
                Assert.NotEqual(source, output);
                var patched = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
                var original = await File.ReadAllBytesAsync(source, TestContext.Current.CancellationToken);
                Assert.Equal(AvbSigner.HeaderSize, patched.Length);
                Assert.Equal(expectedFlags, BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(120, 4)));
                Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(120, 4)));
            }
            finally
            {
                File.Delete(output);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("--disable-verity", 3u, 1u)]
    [InlineData("--disable-verification", 1u, 2u)]
    public async Task PrepareAsync_UnselectedFlag_IsCleared(string command, uint initialFlags, uint expectedFlags)
    {
        var directory = Path.Combine(Path.GetTempPath(), "uotan-avb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "vbmeta.img");
            await File.WriteAllBytesAsync(source, CreateVBMeta(initialFlags), TestContext.Current.CancellationToken);
            var output = await FlashVBMetaImage.PrepareAsync(
                source, FlashVBMetaImage.ResolveDisableFlags(command), TestContext.Current.CancellationToken);
            try
            {
                var patched = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
                Assert.Equal(expectedFlags, BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(120, 4)));
            }
            finally
            {
                File.Delete(output);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static byte[] CreateVBMeta(uint flags)
    {
        var image = new byte[AvbSigner.HeaderSize];
        "AVB0"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt64BigEndian(image.AsSpan(12, 8), 0);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(120, 4), flags);
        return image;
    }
}