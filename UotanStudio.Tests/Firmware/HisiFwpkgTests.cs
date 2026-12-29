using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.HisiFwpkg;
using UotanStudio.Hash.Crc16Xmodem;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Tests FWPKG headers, GB18030 and UTF-8 names, CRC-16 coverage, bounds, encrypted sidecars, metadata and safe extraction.
/// <para>验证海思 FWPKG 的两种头部、GB18030 与 UTF-8 文件名、CRC-16 校验范围、结构边界、加密旁文件、元数据及路径与重名冲突处理。</para>
/// </summary>
[Collection("Workspace state")]
public class HisiFwpkgTests
{
    private const string FormatName = "HiSilicon FWPKG Package";
    private const uint NewFixtureFlag = 0xEFBEADDC;

    private sealed record ImageSpec(
        string Name,
        byte[] Data,
        uint BurnAddress = 0x1000,
        uint BurnSize = 0x2000,
        uint Type = 1,
        uint? StartIndexOverride = null,
        uint? ImageSizeOverride = null,
        byte[]? NameBytes = null);

    [Fact]
    public void Crc16Xmodem_MatchesReferenceSopCrc16Vectors()
    {
        Assert.Equal((ushort)0x31C3, Crc16Xmodem.Compute("123456789"u8));
        Assert.Equal((ushort)0xFA6A, Crc16Xmodem.Compute([0x01, 0x00, 0x54, 0x00, 0x00, 0x00]));
    }

    [Fact]
    public void Read_LegacyFixture_MatchesReferenceCrcVector()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("legacy.fwpkg", BuildBootFixture());

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.False(package.IsNewFormat);
        Assert.Equal(HisiFwpkgFormat.LegacyFlag, package.Flag);
        Assert.Equal((ushort)0xBE67, package.StoredCrc);
        Assert.Equal(package.StoredCrc, package.ComputedCrc);
        Assert.True(package.CrcMatches);
        Assert.Equal(84u, package.TotalFileSize);
        Assert.Equal(64, package.HeaderSize);
        Assert.Equal(string.Empty, package.VersionName);
        Assert.Equal(1, package.ImageCount);
        var image = Assert.Single(package.Images);
        Assert.Equal(0, image.Index);
        Assert.Equal("boot.bin", image.Name);
        Assert.Equal("boot.bin", image.OutputFileName);
        Assert.Equal(64u, image.StartIndex);
        Assert.Equal(4u, image.ImageSize);
        Assert.Equal(0x1000u, image.BurnAddress);
        Assert.Equal(0x2000u, image.BurnSize);
        Assert.Equal(HisiFwpkgImageType.Esbc, image.ImageType);
        Assert.Equal(45u, image.TypeCode);
    }

    [Fact]
    public void Read_NewFixture_MatchesReferenceCrcVector()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("new.fwpkg", BuildNewFixture());

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.True(package.IsNewFormat);
        Assert.Equal(NewFixtureFlag, package.Flag);
        Assert.Equal("HISILICON_V1", package.VersionName);
        Assert.Equal((ushort)0x1459, package.StoredCrc);
        Assert.Equal(package.StoredCrc, package.ComputedCrc);
        Assert.True(package.CrcMatches);
        Assert.Equal(576u, package.TotalFileSize);
        Assert.Equal(552, package.HeaderSize);
        Assert.Equal(1, package.ImageCount);
        var image = Assert.Single(package.Images);
        Assert.Equal("system.img", image.Name);
        Assert.Equal("system.img", image.OutputFileName);
        Assert.Equal(552u, image.StartIndex);
        Assert.Equal(8u, image.ImageSize);
        Assert.Equal(0x20000000u, image.BurnAddress);
        Assert.Equal(0x400000u, image.BurnSize);
        Assert.Equal(HisiFwpkgImageType.App3321, image.ImageType);
        Assert.Equal(18u, image.TypeCode);
    }

    [Fact]
    public void Read_LegacyHeaderWithTwoImages_ParsesGeometryAndTypes()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("two.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("boot.bin", [1, 2, 3, 4], BurnAddress: 0x1000, BurnSize: 0x2000, Type: 0),
            new ImageSpec("system.img", [5, 6, 7, 8, 9, 10, 11, 12], BurnAddress: 0x20000000, BurnSize: 0x400000, Type: 1),
        ]));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.Equal(2, package.Images.Count);
        Assert.Equal(116, package.HeaderSize);
        Assert.Equal(160u, package.TotalFileSize);
        var boot = package.Images[0];
        Assert.Equal("boot.bin", boot.Name);
        Assert.Equal(116u, boot.StartIndex);
        Assert.Equal(4u, boot.ImageSize);
        Assert.Equal(HisiFwpkgImageType.Loader, boot.ImageType);
        var system = package.Images[1];
        Assert.Equal("system.img", system.Name);
        Assert.Equal(136u, system.StartIndex);
        Assert.Equal(8u, system.ImageSize);
        Assert.Equal(HisiFwpkgImageType.Normal, system.ImageType);
    }

    [Fact]
    public void Read_UnknownImageType_RetainsRawTypeCode()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("unknown.fwpkg", BuildPackage(false, images:
            [new ImageSpec("mystery.bin", [1, 2, 3, 4], Type: 0xDEADBEEFu)]));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        var image = Assert.Single(package.Images);
        Assert.Equal(HisiFwpkgImageType.Unknown, image.ImageType);
        Assert.Equal(0xDEADBEEFu, image.TypeCode);
        Assert.Equal("mystery.bin", image.OutputFileName);
    }

    [Fact]
    public void Read_NewHeaderWithLongEntryName_PreservesFullName()
    {
        using var temp = new TempDirectory();
        var name = new string('a', 100) + ".bin";
        var path = temp.WriteBytes("long.fwpkg", BuildPackage(true, versionName: "v1", images:
            [new ImageSpec(name, [1, 2], Type: 18)]));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        var image = Assert.Single(package.Images);
        Assert.Equal(name, image.Name);
        Assert.Equal(name, image.OutputFileName);
        Assert.Equal("v1", package.VersionName);
    }

    [Fact]
    public async Task Read_CorruptCrc_ReportsMismatchAndHandlerFails()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("badcrc.fwpkg", BuildPackage(false, images:
            [new ImageSpec("boot.bin", [1, 2, 3, 4])], corruptCrc: true));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.False(package.CrcMatches);
        Assert.NotEqual(package.StoredCrc, package.ComputedCrc);
        var handler = new HisiFwpkgFormatHandler();
        var metadata = await handler.ReadMetadataAsync(path, TestContext.Current.CancellationToken);
        Assert.False(metadata.Success);
        Assert.Contains("CRC mismatch", metadata.Summary, StringComparison.Ordinal);
        var outputDirectory = Path.Combine(temp.Path, "out");
        var unpack = await handler.UnpackAsync(path, outputDirectory, null, TestContext.Current.CancellationToken);
        Assert.False(unpack.Success);
        Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Read_ShorterThanCommonHeader_Throws()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("tiny.fwpkg", [0xDF, 0xAD, 0xBE, 0xEF, 0x00]);

        Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public void Read_TruncatedHeaderAndPayload_Throws()
    {
        using var temp = new TempDirectory();
        var full = BuildBootFixture();
        var truncatedHeader = temp.WriteBytes("truncated-header.fwpkg", full[..63]);
        var truncatedPayload = temp.WriteBytes("truncated-payload.fwpkg", full[..80]);

        Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(truncatedHeader, TestContext.Current.CancellationToken);
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(truncatedPayload, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public void Read_ImageCountAboveLimit_Throws()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("too-many.fwpkg", BuildPackage(false, declaredImageCount: 0x100));

        var exception = Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);
        });

        Assert.Contains("image limit", exception.Message, StringComparison.Ordinal);
        Assert.False(new HisiFwpkgFormatHandler().CanHandle(path));
    }

    [Fact]
    public void Read_MaximumImageCount_IsAccepted()
    {
        using var temp = new TempDirectory();
        var images = new ImageSpec[255];
        for (var index = 0; index < images.Length; index++)
        {
            images[index] = new ImageSpec("img-" + index.ToString("D3", CultureInfo.InvariantCulture) + ".bin", []);
        }
        var path = temp.WriteBytes("max-count.fwpkg", BuildPackage(false, images: images));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.True(package.CrcMatches);
        Assert.Equal(255, package.ImageCount);
        Assert.Equal(255, package.Images.Count);
        Assert.Equal(12 + (255 * 52), package.HeaderSize);
        Assert.Equal(255, package.Images.Select(image => image.OutputFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Read_ZeroImagePackage_IsAccepted()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("empty.fwpkg", BuildPackage(false, images: []));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.True(package.CrcMatches);
        Assert.Equal(0, package.ImageCount);
        Assert.Empty(package.Images);
        Assert.Equal(12, package.HeaderSize);
        Assert.Equal(12u, package.TotalFileSize);
    }

    [Fact]
    public void Read_NewFlagRangeBounds_AreAccepted()
    {
        using var temp = new TempDirectory();
        var flags = new[] { HisiFwpkgFormat.NewFlagMinimum, HisiFwpkgFormat.NewFlagMaximum };
        foreach (var flag in flags)
        {
            var path = temp.WriteBytes("flag-" + flag.ToString("X8", CultureInfo.InvariantCulture) + ".fwpkg",
                BuildPackage(true, versionName: "v", images: [new ImageSpec("system.img", [1, 2])], flag: flag));
            var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

            Assert.True(package.IsNewFormat);
            Assert.Equal(flag, package.Flag);
            Assert.True(package.CrcMatches);
        }
    }

    [Fact]
    public void Read_EntryOutsidePackageBounds_Throws()
    {
        using var temp = new TempDirectory();
        var cases = new (string Label, ImageSpec Image)[]
        {
            ("starts inside header", new ImageSpec("a.bin", [1, 2, 3, 4], StartIndexOverride: 12)),
            ("ends past package", new ImageSpec("b.bin", [1, 2, 3, 4], ImageSizeOverride: 0x1000)),
            ("start overflow", new ImageSpec("c.bin", [], ImageSizeOverride: 1, StartIndexOverride: uint.MaxValue)),
            ("empty entry starts past package", new ImageSpec("d.bin", [], StartIndexOverride: 100000)),
        };

        foreach (var (label, image) in cases)
        {
            var path = temp.WriteBytes("case-" + label.Replace(' ', '-') + ".fwpkg",
                BuildPackage(false, images: [image]));
            var exception = Assert.Throws<InvalidDataException>(() =>
            {
                HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);
            });
            Assert.Contains("FWPKG", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Read_InconsistentTotalFileSize_Throws()
    {
        using var temp = new TempDirectory();
        var belowHeader = temp.WriteBytes("below.fwpkg", BuildPackage(false, images:
            [new ImageSpec("a.bin", [1, 2, 3, 4])], totalFileSize: 20));
        var aboveFile = temp.WriteBytes("above.fwpkg", BuildPackage(false, images:
            [new ImageSpec("a.bin", [1, 2, 3, 4])], totalFileSize: 4096));

        Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(belowHeader, TestContext.Current.CancellationToken);
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(aboveFile, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public void Read_UnknownFlag_ThrowsUnsupportedFormat()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("unknown-flag.fwpkg", BuildPackage(false, flag: 0xEFBEAD00u));

        var exception = Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);
        });

        Assert.Contains("magic", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Read_EncryptedSidecar_ReportsEncryptionUnsupportedAndKeepsInput()
    {
        using var temp = new TempDirectory();
        var ciphertext = new byte[128];
        for (var index = 0; index < ciphertext.Length; index++)
        {
            ciphertext[index] = (byte)index;
        }
        var path = temp.WriteBytes("encrypted.fwpkg", ciphertext);
        temp.WriteBytes("key.produce.ciphertext", [1, 2, 3]);

        var exception = Assert.Throws<InvalidDataException>(() =>
        {
            HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);
        });

        Assert.Contains("encrypted", exception.Message, StringComparison.OrdinalIgnoreCase);
        var result = await new HisiFwpkgFormatHandler().ReadMetadataAsync(path, TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Contains("encrypted", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ciphertext, File.ReadAllBytes(path));
    }

    [Fact]
    public void CanHandle_ChecksMagicAndBasicBounds()
    {
        using var temp = new TempDirectory();
        var handler = new HisiFwpkgFormatHandler();
        var valid = temp.WriteBytes("valid.fwpkg", BuildBootFixture());
        var flagOnly = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(flagOnly, HisiFwpkgFormat.LegacyFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(flagOnly.AsSpan(6, 2), 1);
        var truncated = temp.WriteBytes("truncated.fwpkg", flagOnly);
        var tooMany = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(tooMany, HisiFwpkgFormat.LegacyFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(tooMany.AsSpan(6, 2), 0x100);
        var tooManyPath = temp.WriteBytes("too-many-header.fwpkg", tooMany);

        Assert.True(handler.CanHandle(valid));
        Assert.False(handler.CanHandle(truncated));
        Assert.False(handler.CanHandle(tooManyPath));
        Assert.False(handler.CanHandle(Path.Combine(temp.Path, "missing.fwpkg")));
        Assert.False(handler.CanHandle(" "));
    }

    [Fact]
    public void Detect_NewPackage_SelectsRegisteredHandler()
    {
        FirmwareFormatRegistry.RegisterAll();
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("firmware.fwpkg", BuildNewFixture());

        var handler = FormatDetector.Detect(path);

        Assert.NotNull(handler);
        Assert.Equal(FormatName, handler!.FormatName);
        Assert.Equal("fwpkg", Assert.Single(handler.FileExtensions));
        var stray = temp.WriteBytes("stray.fwpkg", new byte[16]);
        Assert.False(new HisiFwpkgFormatHandler().CanHandle(stray));
        var strayHandler = FormatDetector.Detect(stray);
        Assert.True(strayHandler is null || strayHandler.FormatName != FormatName);
    }

    [Fact]
    public async Task ReadMetadata_NewHeader_ReturnsFieldsAndVersion()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("new.fwpkg", BuildNewFixture());

        var result = await new HisiFwpkgFormatHandler().ReadMetadataAsync(path, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("HiSilicon FWPKG HISILICON_V1: 1 images", result.Summary);
        Assert.Equal("system.img", Assert.Single(result.Entries));
        Assert.Equal(FormatName, result.Metadata["Format"]);
        Assert.Equal("New", result.Metadata["HeaderKind"]);
        Assert.Equal("0xEFBEADDC", result.Metadata["Flag"]);
        Assert.Equal("1", result.Metadata["ImageCount"]);
        Assert.Equal("576", result.Metadata["TotalFileSize"]);
        Assert.Equal("552", result.Metadata["HeaderSize"]);
        Assert.Equal("0x1459", result.Metadata["CrcStored"]);
        Assert.Equal("0x1459", result.Metadata["CrcComputed"]);
        Assert.Equal("Verified", result.Metadata["CrcStatus"]);
        Assert.Equal("HISILICON_V1", result.Metadata["Version"]);
    }

    [Fact]
    public async Task ReadMetadata_LegacyHeader_OmitsVersionKey()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("legacy.fwpkg", BuildBootFixture());

        var result = await new HisiFwpkgFormatHandler().ReadMetadataAsync(path, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("HiSilicon FWPKG: 1 images", result.Summary);
        Assert.Equal("Legacy", result.Metadata["HeaderKind"]);
        Assert.Equal("0xEFBEADDF", result.Metadata["Flag"]);
        Assert.Equal("0xBE67", result.Metadata["CrcStored"]);
        Assert.False(result.Metadata.ContainsKey("Version"));
        Assert.Equal("boot.bin", Assert.Single(result.Entries));
    }

    [Fact]
    public async Task Unpack_LegacyHeader_ExtractsExactPayloads()
    {
        using var temp = new TempDirectory();
        var boot = new byte[] { 1, 2, 3, 4 };
        var system = new byte[] { 5, 6, 7, 8, 9, 10, 11, 12 };
        var path = temp.WriteBytes("legacy.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("boot.bin", boot, BurnAddress: 0x1000, BurnSize: 0x2000, Type: 0),
            new ImageSpec("system.img", system, BurnAddress: 0x20000000, BurnSize: 0x400000, Type: 1),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(new[] { "boot.bin", "system.img" }, result.Entries);
        Assert.Equal(boot, File.ReadAllBytes(Path.Combine(outputDirectory, "boot.bin")));
        Assert.Equal(system, File.ReadAllBytes(Path.Combine(outputDirectory, "system.img")));
        Assert.Equal(2, result.Components.Count);
        Assert.Equal("boot.bin", result.Components[0].Name);
        Assert.Equal(4, result.Components[0].SizeBytes);
        Assert.Equal("system.img", result.Components[1].Name);
        Assert.Equal(8, result.Components[1].SizeBytes);
        Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*.tmp-*"));
    }

    [Fact]
    public async Task Unpack_NewHeader_ExtractsExactPayload()
    {
        using var temp = new TempDirectory();
        var payload = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80 };
        var path = temp.WriteBytes("new.fwpkg", BuildPackage(true, versionName: "HISILICON_V1", images:
            [new ImageSpec("system.img", payload, BurnAddress: 0x20000000, BurnSize: 0x400000, Type: 18)]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(outputDirectory, "system.img")));
        Assert.Equal("system.img", Assert.Single(result.Entries));
    }

    [Fact]
    public async Task Unpack_EmptyEntry_CreatesEmptyFile()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("empty.fwpkg", BuildPackage(false, images: [new ImageSpec("empty.bin", [])]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("empty.bin", Assert.Single(result.Entries));
        Assert.Empty(File.ReadAllBytes(Path.Combine(outputDirectory, "empty.bin")));
    }

    [Fact]
    public async Task Unpack_UnsafeAndDuplicateNames_StayInsideOutputAndRemainUnique()
    {
        using var temp = new TempDirectory();
        var payload = new byte[] { 0xAA, 0xBB, 0xCC };
        var path = temp.WriteBytes("traversal.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("../../escape.bin", payload),
            new ImageSpec("..\\..\\escape2.bin", payload),
            new ImageSpec("/absolute.bin", payload),
            new ImageSpec("..", payload),
            new ImageSpec("", payload),
            new ImageSpec("same.bin", [1]),
            new ImageSpec("same.bin", [2]),
            new ImageSpec("CON", payload),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(8, result.Entries.Count);
        Assert.Equal(8, result.Entries.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var outputFull = Path.GetFullPath(outputDirectory);
        var outputPrefix = outputFull + Path.DirectorySeparatorChar;
        foreach (var name in result.Entries)
        {
            Assert.Equal(name, Path.GetFileName(name));
            var fullPath = Path.GetFullPath(Path.Combine(outputDirectory, name));
            Assert.StartsWith(outputPrefix, fullPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(fullPath));
        }
        Assert.False(File.Exists(Path.Combine(temp.Path, "escape.bin")));
        Assert.False(File.Exists(Path.Combine(temp.Path, "escape2.bin")));
        Assert.True(File.Exists(Path.Combine(outputDirectory, "escape.bin")));
        Assert.True(File.Exists(Path.Combine(outputDirectory, "escape2.bin")));
        Assert.True(File.Exists(Path.Combine(outputDirectory, "absolute.bin")));
        Assert.Contains("_CON", result.Entries);
        var sameFiles = result.Entries.Where(name => name.StartsWith("same", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, sameFiles.Length);
        Assert.Contains(sameFiles, name => File.ReadAllBytes(Path.Combine(outputDirectory, name)).SequenceEqual(new byte[] { 1 }));
        Assert.Contains(sameFiles, name => File.ReadAllBytes(Path.Combine(outputDirectory, name)).SequenceEqual(new byte[] { 2 }));
    }

    [Fact]
    public async Task Unpack_OutputDirectoryConflict_ExtractsToAlternateName()
    {
        using var temp = new TempDirectory();
        var payload = new byte[] { 9, 8, 7 };
        var path = temp.WriteBytes("conflict.fwpkg", BuildPackage(false, images: [new ImageSpec("boot.bin", payload)]));
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(Path.Combine(outputDirectory, "boot.bin"));
        File.WriteAllBytes(Path.Combine(outputDirectory, "boot.bin", "keep.txt"), [1]);

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        var name = Assert.Single(result.Entries);
        Assert.NotEqual("boot.bin", name);
        Assert.True(File.Exists(Path.Combine(outputDirectory, "boot.bin", "keep.txt")));
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(outputDirectory, name)));
    }

    [Fact]
    public async Task Unpack_OutputDirectoryHoldingInput_PreservesInputFile()
    {
        using var temp = new TempDirectory();
        var payload = new byte[] { 4, 3, 2, 1 };
        var path = temp.WriteBytes("boot.bin", BuildPackage(false, images: [new ImageSpec("boot.bin", payload)]));
        var original = File.ReadAllBytes(path);

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, temp.Path, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("boot_2.bin", Assert.Single(result.Entries));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(temp.Path, "boot_2.bin")));
    }

    [Fact]
    public async Task Unpack_ExceedingMaximumOutputBytes_FailsWithoutWriting()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("limit.fwpkg", BuildPackage(false, images:
            [new ImageSpec("boot.bin", [1, 2, 3, 4])]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory,
            new UnpackOptions { MaximumOutputBytes = 2 }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Unpack_OverwriteFalseWithExistingFile_FailsAndKeepsExisting()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("overwrite.fwpkg", BuildPackage(false, images:
            [new ImageSpec("boot.bin", [1, 2, 3, 4])]));
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        File.WriteAllBytes(Path.Combine(outputDirectory, "boot.bin"), [0xAA]);

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory,
            new UnpackOptions { Overwrite = false }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(new byte[] { 0xAA }, File.ReadAllBytes(Path.Combine(outputDirectory, "boot.bin")));
    }

    [Fact]
    public async Task Unpack_SelectedEntries_ExtractsOnlySelected()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("select.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("boot.bin", [1, 2]),
            new ImageSpec("system.img", [3, 4, 5]),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory,
            new UnpackOptions { SelectedEntries = ["system.img"] }, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(new[] { "system.img" }, result.Entries);
        Assert.Equal(new byte[] { 3, 4, 5 }, File.ReadAllBytes(Path.Combine(outputDirectory, "system.img")));
        Assert.False(File.Exists(Path.Combine(outputDirectory, "boot.bin")));
    }

    [Fact]
    public async Task ReadMetadataAndUnpack_CanceledToken_Throws()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("cancel.fwpkg", BuildBootFixture());
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var handler = new HisiFwpkgFormatHandler();
        var outputDirectory = Path.Combine(temp.Path, "out");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.ReadMetadataAsync(path, source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.UnpackAsync(path, outputDirectory, null, source.Token));
        Assert.False(Directory.Exists(outputDirectory));
    }

    [Fact]
    public void Read_LegacyHeader_DecodesGb18030NamesAndKeepsNulTruncation()
    {
        using var temp = new TempDirectory();
        var chinese = "中文镜像.bin";
        var second = "启动镜像";
        var secondWithNul = EncodeGb18030(second)
            .Concat(new byte[] { 0 })
            .Concat(Encoding.ASCII.GetBytes("ignored.bin"))
            .ToArray();
        var fullWidthAscii = new string('a', 32);
        var path = temp.WriteBytes("gbk-names.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec(chinese, [1, 2, 3, 4], NameBytes: EncodeGb18030(chinese)),
            new ImageSpec(second, [5, 6], NameBytes: secondWithNul),
            new ImageSpec(fullWidthAscii, [7, 8]),
        ]));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.True(package.CrcMatches);
        Assert.Equal(3, package.Images.Count);
        Assert.Equal(chinese, package.Images[0].Name);
        Assert.Equal(chinese, package.Images[0].OutputFileName);
        Assert.Equal(second, package.Images[1].Name);
        Assert.Equal(second, package.Images[1].OutputFileName);
        Assert.Equal(new string('a', 31), package.Images[2].Name);
        Assert.Equal(new string('a', 31), package.Images[2].OutputFileName);
    }

    [Fact]
    public void Read_NewHeader_DecodesUtf8ChineseVersionAndName()
    {
        using var temp = new TempDirectory();
        var name = "系统镜像.bin";
        var version = "版本一";
        var path = temp.WriteBytes("utf8-names.fwpkg", BuildPackage(true, versionName: version, images:
            [new ImageSpec(name, [1, 2], NameBytes: Encoding.UTF8.GetBytes(name))]));

        var package = HisiFwpkgReader.Read(path, TestContext.Current.CancellationToken);

        Assert.True(package.IsNewFormat);
        Assert.True(package.CrcMatches);
        Assert.Equal(version, package.VersionName);
        var image = Assert.Single(package.Images);
        Assert.Equal(name, image.Name);
        Assert.Equal(name, image.OutputFileName);
    }

    [Fact]
    public void Read_InvalidNameBytes_UseReplacementCharacter()
    {
        using var temp = new TempDirectory();
        var invalid = new byte[] { 0xFF, (byte)'.', (byte)'b', (byte)'i', (byte)'n' };
        var legacyPath = temp.WriteBytes("legacy-invalid.fwpkg", BuildPackage(false, images:
            [new ImageSpec("ignored", [1, 2], NameBytes: invalid)]));
        var newPath = temp.WriteBytes("new-invalid.fwpkg", BuildPackage(true, images:
            [new ImageSpec("ignored", [3, 4], NameBytes: invalid)]));

        var legacy = HisiFwpkgReader.Read(legacyPath, TestContext.Current.CancellationToken);
        var modern = HisiFwpkgReader.Read(newPath, TestContext.Current.CancellationToken);

        Assert.Equal("\uFFFD.bin", Assert.Single(legacy.Images).Name);
        Assert.Equal("\uFFFD.bin", Assert.Single(legacy.Images).OutputFileName);
        Assert.Equal("\uFFFD.bin", Assert.Single(modern.Images).Name);
        Assert.Equal("\uFFFD.bin", Assert.Single(modern.Images).OutputFileName);
    }

    [Fact]
    public async Task Unpack_LegacyGb18030UnsafeAndDuplicateNames_StayInsideOutput()
    {
        using var temp = new TempDirectory();
        var escape = "..\\..\\逃逸-fwpkg.bin";
        var duplicate = "重复.bin";
        var truncated = "截断.bin";
        var truncatedWithNul = EncodeGb18030(truncated)
            .Concat(new byte[] { 0 })
            .Concat(Encoding.ASCII.GetBytes("ignored.bin"))
            .ToArray();
        var invalid = new byte[] { 0xFF, (byte)'.', (byte)'b', (byte)'i', (byte)'n' };
        var path = temp.WriteBytes("gbk-unsafe.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec(escape, [9, 8, 7], NameBytes: EncodeGb18030(escape)),
            new ImageSpec(duplicate, [1], NameBytes: EncodeGb18030(duplicate)),
            new ImageSpec(duplicate, [2], NameBytes: EncodeGb18030(duplicate)),
            new ImageSpec(truncated, [3, 4], NameBytes: truncatedWithNul),
            new ImageSpec("ignored", [5, 6], NameBytes: invalid),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory, null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(5, result.Entries.Count);
        Assert.Equal(5, result.Entries.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("逃逸-fwpkg.bin", result.Entries);
        Assert.Contains(truncated, result.Entries);
        Assert.Contains("\uFFFD.bin", result.Entries);
        Assert.Contains(duplicate, result.Entries);
        Assert.Contains("重复-1.bin", result.Entries);
        var outputFull = Path.GetFullPath(outputDirectory);
        var outputPrefix = outputFull + Path.DirectorySeparatorChar;
        foreach (var name in result.Entries)
        {
            Assert.Equal(name, Path.GetFileName(name));
            var fullPath = Path.GetFullPath(Path.Combine(outputDirectory, name));
            Assert.StartsWith(outputPrefix, fullPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(fullPath));
        }
        Assert.Equal(new byte[] { 9, 8, 7 }, File.ReadAllBytes(Path.Combine(outputDirectory, "逃逸-fwpkg.bin")));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(outputDirectory, duplicate)));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(outputDirectory, "重复-1.bin")));
        Assert.False(File.Exists(Path.GetFullPath(Path.Combine(outputDirectory, "..", "..", "逃逸-fwpkg.bin"))));
    }

    [Fact]
    public void Read_HeaderStreamCanceledMidRead_ObservesCancellation()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("cancel-header.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("first.bin", [1, 2, 3, 4]),
            new ImageSpec("second.bin", [5, 6, 7, 8]),
        ]));
        using var source = new CancellationTokenSource();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var stream = new InterruptingReadStream(file, source, 4);

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            HisiFwpkgReader.Read(stream, source.Token);
        });
        Assert.True(source.IsCancellationRequested);
    }

    [Fact]
    public async Task Unpack_SecondEntryExceedsOutputLimit_WritesNoEarlierEntry()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("precheck-limit.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("first.bin", [1, 2, 3, 4]),
            new ImageSpec("second.bin", [5, 6, 7, 8, 9, 10, 11, 12]),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory,
            new UnpackOptions { MaximumOutputBytes = 4 }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.False(File.Exists(Path.Combine(outputDirectory, "first.bin")));
        Assert.Empty(Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Unpack_SecondEntryExistingWithOverwriteFalse_WritesNoEarlierEntryAndKeepsExisting()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("precheck-existing.fwpkg", BuildPackage(false, images:
        [
            new ImageSpec("first.bin", [1, 2, 3, 4]),
            new ImageSpec("second.bin", [5, 6, 7, 8]),
        ]));
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var existing = new byte[] { 0xAA, 0xBB, 0xCC };
        File.WriteAllBytes(Path.Combine(outputDirectory, "second.bin"), existing);

        var result = await new HisiFwpkgFormatHandler().UnpackAsync(path, outputDirectory,
            new UnpackOptions { Overwrite = false }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.False(File.Exists(Path.Combine(outputDirectory, "first.bin")));
        Assert.Equal(existing, File.ReadAllBytes(Path.Combine(outputDirectory, "second.bin")));
    }

    [Fact]
    public async Task Unpack_CanceledDuringPayloadWrite_RemovesStagingAndKeepsExistingTarget()
    {
        using var temp = new TempDirectory();
        var payload = new byte[64];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)index;
        }
        var path = temp.WriteBytes("cancel-write.fwpkg", BuildPackage(false, images:
            [new ImageSpec("first.bin", payload)]));
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);
        var existing = new byte[] { 0xAA, 0xBB, 0xCC };
        File.WriteAllBytes(Path.Combine(outputDirectory, "first.bin"), existing);
        using var source = new CancellationTokenSource();
        var handler = new HisiFwpkgFormatHandler(openPath =>
            new InterruptingReadStream(new FileStream(openPath, FileMode.Open, FileAccess.Read, FileShare.Read), source, 4));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.UnpackAsync(path, outputDirectory, null, source.Token));

        Assert.True(source.IsCancellationRequested);
        Assert.Equal(existing, File.ReadAllBytes(Path.Combine(outputDirectory, "first.bin")));
        var files = Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories).ToArray();
        var onlyFile = Assert.Single(files);
        Assert.Equal("first.bin", Path.GetFileName(onlyFile));
    }

    private static byte[] BuildBootFixture()
        => BuildPackage(false, images:
            [new ImageSpec("boot.bin", [1, 2, 3, 4], BurnAddress: 0x1000, BurnSize: 0x2000, Type: 45)]);

    private static byte[] BuildNewFixture()
        => BuildPackage(true, versionName: "HISILICON_V1", images:
            [new ImageSpec("system.img", [0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80],
                BurnAddress: 0x20000000, BurnSize: 0x400000, Type: 18)]);

    private static byte[] BuildPackage(bool newFormat, string versionName = "", ImageSpec[]? images = null,
        uint? flag = null, ushort? declaredImageCount = null, uint? totalFileSize = null, bool corruptCrc = false)
    {
        images ??= [];
        var imageNameLength = newFormat ? 260 : 32;
        var entrySize = newFormat ? 280 : 52;
        var versionLength = newFormat ? 260 : 0;
        var headerSize = 12 + versionLength + (entrySize * images.Length);
        var layout = new List<(ImageSpec Image, uint Start)>();
        var position = headerSize;
        foreach (var image in images)
        {
            layout.Add((image, (uint)position));
            position += image.Data.Length + 16;
        }
        var buffer = new byte[position];
        WriteU32(buffer, 0, flag ?? (newFormat ? NewFixtureFlag : HisiFwpkgFormat.LegacyFlag));
        WriteU16(buffer, 6, declaredImageCount ?? (ushort)images.Length);
        WriteU32(buffer, 8, totalFileSize ?? (uint)buffer.Length);
        if (newFormat)
        {
            WriteName(buffer.AsSpan(12, versionLength), versionName);
        }
        var entriesOffset = 12 + versionLength;
        for (var index = 0; index < layout.Count; index++)
        {
            var (image, sequentialStart) = layout[index];
            var entryOffset = entriesOffset + (index * entrySize);
            WriteName(buffer.AsSpan(entryOffset, imageNameLength), image.Name, image.NameBytes);
            WriteU32(buffer, entryOffset + imageNameLength, image.StartIndexOverride ?? sequentialStart);
            WriteU32(buffer, entryOffset + imageNameLength + 4, image.ImageSizeOverride ?? (uint)image.Data.Length);
            WriteU32(buffer, entryOffset + imageNameLength + 8, image.BurnAddress);
            WriteU32(buffer, entryOffset + imageNameLength + 12, image.BurnSize);
            WriteU32(buffer, entryOffset + imageNameLength + 16, image.Type);
            image.Data.CopyTo(buffer, sequentialStart);
        }
        var crc = Crc16Xmodem.Compute(buffer.AsSpan(6, headerSize - 6));
        if (corruptCrc)
        {
            crc ^= 0xFFFF;
        }
        WriteU16(buffer, 4, crc);
        return buffer;
    }

    private static void WriteName(Span<byte> field, string name, byte[]? nameBytes = null)
    {
        var bytes = nameBytes ?? Encoding.UTF8.GetBytes(name);
        var count = Math.Min(bytes.Length, field.Length);
        bytes.AsSpan(0, count).CopyTo(field);
    }

    private static byte[] EncodeGb18030(string text)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(54936).GetBytes(text);
    }

    private static void WriteU16(byte[] buffer, int offset, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), value);

    private static void WriteU32(byte[] buffer, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), value);
    private sealed class InterruptingReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly CancellationTokenSource _source;
        private readonly int _maxChunk;
        private bool _interrupted;

        public InterruptingReadStream(Stream inner, CancellationTokenSource source, int maxChunk)
        {
            _inner = inner;
            _source = source;
            _maxChunk = maxChunk;
        }

        public override bool CanRead => _inner.CanRead;

        public override bool CanSeek => _inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = _inner.Read(buffer[..Math.Min(buffer.Length, _maxChunk)]);
            Interrupt();
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ReadAsyncCore(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }

        private async ValueTask<int> ReadAsyncCore(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var read = await _inner.ReadAsync(buffer[..Math.Min(buffer.Length, _maxChunk)], cancellationToken).ConfigureAwait(false);
            Interrupt();
            return read;
        }

        private void Interrupt()
        {
            if (_interrupted)
            {
                return;
            }
            _interrupted = true;
            _source.Cancel();
        }
    }
}