using UotanStudio.Core;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Regression coverage for bundle-container routing: a ZIP whose members are not images falls back to the vendor
/// handler, an archive that carries a vendor bundle is listed as a ZIP with that inner package, a handler that
/// reports components only still yields selectable entries (and is cut off at the per-container bound), the
/// extractor resolves the path a handler actually produced instead of silently reporting nothing, and a plain ZIP does
/// not pass for an APK.
/// <para>bundle 容器路由的回归覆盖：成员都不是镜像的 ZIP 回退到厂商处理器；携带厂商整包的归档仍作为 ZIP 并列出
/// 内部整包；只上报组件的处理器仍产生可勾选条目（并在单容器上限处截断）；提取器解析处理器实际产出的路径而不是
/// 静默报告零产物；普通 ZIP 不被当成 APK。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class ContainerRoutingRegressionTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public ContainerRoutingRegressionTests() => FirmwareFormatRegistry.RegisterAll();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Analyze_FtfWithoutImageMember_FallsBackToTheVendorHandler()
    {
        var path = WriteZip("firmware.ftf", [("LOADER.sin", NonMagicContent(64))]);

        var structure = ContainerStructureAnalyzer.Analyze(path);

        Assert.Equal(ContainerKind.Vendor, structure.Kind);
        Assert.Equal("ftf", structure.VendorLabel);
        Assert.Equal(["LOADER.sin"], structure.Entries.Select(entry => entry.Name));
        Assert.False(structure.IsTruncated);
    }

    [Fact]
    public void Analyze_ZipCarryingVendorBundle_StaysZipAndListsTheInnerPackage()
    {
        var path = WriteZip("target_file.zip", [("update_full_base2.nb0", NonMagicContent(128))]);

        var structure = ContainerStructureAnalyzer.Analyze(path);

        Assert.Equal(ContainerKind.Zip, structure.Kind);
        var entry = Assert.Single(structure.Entries);
        Assert.Equal("update_full_base2.nb0", entry.Name);
        Assert.Equal("nb0", entry.Format);
        Assert.Equal("bundle", entry.InnerFormat);
        Assert.False(entry.FromPayload);
    }

    [Fact]
    public void Analyze_HandlerReportingComponentsOnly_ListsComponentNames()
    {
        FormatDetector.Register(new FixtureBundleHandler("Test Component Bundle", "compbundle", [],
        [
            FirmwareComponent.Of("system.img", 4096),
            FirmwareComponent.Of("boot.img", 2048),
            FirmwareComponent.Of("system.img", 4096)
        ], string.Empty, null));
        var path = _temp.WriteBytes("image.compbundle", NonMagicContent(64));

        var structure = ContainerStructureAnalyzer.Analyze(path);

        Assert.Equal(ContainerKind.Vendor, structure.Kind);
        Assert.Equal(["system.img", "boot.img"], structure.Entries.Select(entry => entry.Name));
        Assert.Equal(4096L, structure.Entries[0].SizeBytes);
        Assert.False(structure.IsTruncated);
    }

    [Fact]
    public void Analyze_HandlerDeclaringMoreEntriesThanTheBound_TruncatesAndFlagsTheStructure()
    {
        var entries = Enumerable.Range(0, 10001).Select(index => $"part{index:D5}.img").ToArray();
        FormatDetector.Register(new FixtureBundleHandler("Test Oversized Bundle", "bigbundle", entries, [], string.Empty, null));
        var path = _temp.WriteBytes("image.bigbundle", NonMagicContent(64));

        var structure = ContainerStructureAnalyzer.Analyze(path);

        Assert.Equal(ContainerKind.Vendor, structure.Kind);
        Assert.Equal(10000, structure.Entries.Count);
        Assert.True(structure.IsTruncated);
    }

    [Fact]
    public void ApkHandler_ZipWithoutAndroidManifest_IsRejected()
    {
        var plain = WriteZip("firmware.zip", [("system.img", NonMagicContent(64))]);
        var package = WriteZip("real.apk", [("AndroidManifest.xml", NonMagicContent(16))]);
        var handler = new ApkFormatHandler();

        Assert.False(handler.CanHandle(plain));
        Assert.True(handler.CanHandle(package));
        Assert.NotEqual("Android Package (APK)", FormatDetector.Detect(plain)?.FormatName);
    }

    [Fact]
    public async Task ExtractAsync_HandlerReportingRelativeNestedPath_ResolvesThatPath()
    {
        FormatDetector.Register(new FixtureBundleHandler("Test Relative Nested Bundle", "relnested",
            ["nested/boot.img"], [], "nested/boot.img",
            (directory, token) => WriteNestedAsync(directory, "nested/boot.img", [1, 2, 3, 4], token)));
        var container = _temp.WriteBytes("image.relnested", NonMagicContent(64));
        var output = Path.Combine(_temp.Path, "relnested-out");

        var result = await ContainerEntryExtractor.ExtractAsync(container, ["nested/boot.img"],
            outputDirectory: output, cancellationToken: TestContext.Current.CancellationToken);

        var produced = Assert.Single(result.OutputPaths);
        Assert.Equal(Path.Combine(output, "nested", "boot.img"), produced);
        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(produced, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExtractAsync_HandlerWritingIntoAnotherDirectory_IsFoundByBaseName()
    {
        FormatDetector.Register(new FixtureBundleHandler("Test Recursive Nested Bundle", "recnested",
            ["reported/loader.img"], [], "other/loader.img",
            (directory, token) => WriteNestedAsync(directory, "deep/loader.img", [9, 8, 7], token)));
        var container = _temp.WriteBytes("image.recnested", NonMagicContent(64));
        var output = Path.Combine(_temp.Path, "recnested-out");

        var result = await ContainerEntryExtractor.ExtractAsync(container, ["reported/loader.img"],
            outputDirectory: output, cancellationToken: TestContext.Current.CancellationToken);

        var produced = Assert.Single(result.OutputPaths);
        Assert.Equal(Path.Combine(output, "deep", "loader.img"), produced);
    }

    [Fact]
    public async Task ExtractAsync_HandlerProducingNothing_ThrowsNamingTheMissingEntry()
    {
        FormatDetector.Register(new FixtureBundleHandler("Test Silent Bundle", "silent", ["ghost.img"], [], string.Empty, null));
        var container = _temp.WriteBytes("image.silent", NonMagicContent(64));
        var output = Path.Combine(_temp.Path, "silent-out");

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => ContainerEntryExtractor.ExtractAsync(
            container, ["ghost.img"], outputDirectory: output,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("ghost.img", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SonyFtf_SelectedSin_ExtractsOnlyThatImage()
    {
        var path = WriteZip("bundle.ftf", [("kernel.sin", [1, 2, 3]), ("system.sin", [4, 5, 6])]);
        var output = Path.Combine(_temp.Path, "ftf-out");
        var handler = FormatDetector.Detect(path);

        Assert.Equal("Sony FTF", handler?.FormatName);
        var result = await handler!.UnpackAsync(path, output,
            new UnpackOptions { SelectedEntries = ["system.sin"] },
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(["system.sin"], result.Entries);
        Assert.Equal([4, 5, 6], await File.ReadAllBytesAsync(Path.Combine(output, "system.sin"),
            TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(output, "kernel.sin")));
    }

    [Fact]
    public void ClaimedExtensions_AreDeduplicatedLowercaseAndSorted()
    {
        var claimed = FirmwareFormatRegistry.ClaimedExtensions;

        Assert.Contains("ofp", claimed);
        Assert.Contains("ops", claimed);
        Assert.Contains("ozip", claimed);
        Assert.Contains("img", claimed);
        Assert.Contains("app", claimed);
        Assert.Equal(claimed.Order(StringComparer.Ordinal), claimed);
        Assert.Equal(claimed.Distinct(StringComparer.Ordinal), claimed);
        Assert.All(claimed, extension => Assert.Equal(extension.ToLowerInvariant(), extension));
    }

    private string WriteZip(string name, IReadOnlyList<(string Name, byte[] Data)> entries)
    {
        var path = Path.Combine(_temp.Path, name);
        using var stream = File.Create(path);
        using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (entryName, data) in entries)
        {
            var entry = archive.CreateEntry(entryName, System.IO.Compression.CompressionLevel.NoCompression);
            using var entryStream = entry.Open();
            entryStream.Write(data);
        }

        return path;
    }

    private static byte[] NonMagicContent(int length)
    {
        var content = new byte[length];
        content.AsSpan().Fill(0x5A);
        return content;
    }

    private static async Task WriteNestedAsync(string directory, string relativePath, byte[] content,
        CancellationToken cancellationToken)
    {
        var target = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllBytesAsync(target, content, cancellationToken);
    }

    private sealed class FixtureBundleHandler(
        string formatName,
        string extension,
        IReadOnlyList<string> entries,
        IReadOnlyList<FirmwareComponent> components,
        string reportedName,
        Func<string, CancellationToken, Task>? write) : IReadonlyFormatHandler
    {
        public string FormatName => formatName;

        public IReadOnlyList<string> FileExtensions { get; } = [extension];

        public bool CanHandle(string filePath) => !string.IsNullOrWhiteSpace(filePath)
            && string.Equals(Path.GetExtension(filePath), "." + extension, StringComparison.OrdinalIgnoreCase);

        public Task<FirmwareOpResult> ReadMetadataAsync(string filePath,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FirmwareOpResult.Ok("Fixture bundle metadata.", entries: entries,
                components: components));

        public async Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
            UnpackOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (write is null)
            {
                return FirmwareOpResult.Ok("Fixture bundle produced no file.", entries: []);
            }

            await write(outputDirectory, cancellationToken).ConfigureAwait(false);
            return FirmwareOpResult.Ok("Fixture bundle produced one file.",
                entries: reportedName.Length == 0 ? [] : [reportedName]);
        }
    }
}