using UotanStudio.Core.Repacking;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Amlogic;
using UotanStudio.Services.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Covers the workspace integration of AMLogic ampack images: format probing through the image service,
/// the shared container analysis/extraction chain, and the detected-format unpack that publishes repack
/// metadata.
/// <para>覆盖 AMLogic ampack 镜像的工作区接入：经镜像服务进行格式探测、共享容器分析与提取链路，
/// 以及写出重打包元数据的按探测解包。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class AmlogicWorkspaceIntegrationTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly string? _previousMetadataRoot = RepackMetadata.DefaultMetadataRoot;

    public AmlogicWorkspaceIntegrationTests()
    {
        RepackMetadata.DefaultMetadataRoot = null;
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        RepackMetadata.DefaultMetadataRoot = _previousMetadataRoot;
        _temp.Dispose();
    }

    [Fact]
    public async Task UnpackDetected_ExtractsPayloadAndPublishesMetadata()
    {
        var image = await CreateImageAsync();
        var output = Path.Combine(_temp.Path, "images");

        var result = await FirmwareService.Instance.UnpackDetectedAsync(image, output,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal([1, 2, 3, 4, 5], await File.ReadAllBytesAsync(Path.Combine(output, "DDR.USB"),
            TestContext.Current.CancellationToken));
        Assert.Equal([7, 7, 7], await File.ReadAllBytesAsync(Path.Combine(output, "boot.PARTITION"),
            TestContext.Current.CancellationToken));
        var metadata = RepackMetadata.Read(output);
        Assert.NotNull(metadata);
        Assert.Equal("AMLogic ampack", metadata!.FormatName);
        Assert.True(metadata.CanPackDirectory);
        Assert.Equal("1", metadata.PackingOptions["Version"]);
        Assert.Equal("4", metadata.PackingOptions["Alignment"]);
        Assert.Equal("DDR.USB", metadata.PackingOptions["VerifiedEntries"]);
    }

    [Fact]
    public async Task ImageInput_RecognizesAmpackAndAdmitsUnpack()
    {
        var image = await CreateImageAsync();

        var format = ImageInputService.ProbeFormat(image);

        Assert.Equal(ImageFormatKind.Amlogic, format);
        Assert.Equal("ampack", ImageInputService.DetectFormat(image));
        Assert.Equal(ImageFormatKind.Amlogic, ImageInputService.ParseFormatLabel("ampack"));
        Assert.True(ImageInputService.SupportsUnpack(image, format));
    }

    [Fact]
    public async Task ContainerChain_ListsSizesAndExtractsOnlySelectedEntries()
    {
        var image = await CreateImageAsync();

        var structure = ContainerStructureAnalyzer.Analyze(image);

        Assert.Equal(ContainerKind.Vendor, structure.Kind);
        Assert.Equal("ampack", structure.VendorLabel);
        Assert.Equal<string>(["DDR.USB", "boot.PARTITION"], [.. structure.Entries.Select(entry => entry.Name)]);
        Assert.Equal(5L, structure.Entries[0].SizeBytes);

        var output = Path.Combine(_temp.Path, "selected");
        var selected = await ContainerEntryExtractor.ExtractAsync(image, ["boot.PARTITION"],
            outputDirectory: output, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["boot.PARTITION"], selected.Entries);
        Assert.Equal([7, 7, 7], await File.ReadAllBytesAsync(selected.OutputPaths[0],
            TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(output, "DDR.USB")));
    }

    private async Task<string> CreateImageAsync()
    {
        var source = Path.Combine(_temp.Path, "source");
        Directory.CreateDirectory(source);
        await File.WriteAllBytesAsync(Path.Combine(source, "DDR.USB"), [1, 2, 3, 4, 5],
            TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(source, "boot.PARTITION"), [7, 7, 7],
            TestContext.Current.CancellationToken);
        var image = Path.Combine(_temp.Path, "workspace.img");
        var packed = await new AmlogicFormatHandler().PackAsync(source, image, new AmlogicPackOptions
        {
            Version = AmlogicImageVersion.V1,
            VerifiedEntries = ["DDR.USB"]
        }, TestContext.Current.CancellationToken);
        Assert.True(packed.Success, packed.Summary);
        return image;
    }
}