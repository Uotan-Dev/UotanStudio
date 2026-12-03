using System.Text.Json;
using UotanStudio.Messages;
using UotanStudio.Pipeline.Delivery;
using UotanStudio.Services.Firmware;
using UotanStudio.ViewModels.Workspace;
using Xunit;

namespace UotanStudio.Tests.Delivery;

public sealed class SourceContainerConfigTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "source-config-" + Guid.NewGuid().ToString("N"));

    public SourceContainerConfigTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private static DeliverySourceContainerSettings PayloadSettings() => new()
    {
        Kind = "payload",
        SourceName = "payload.bin",
        DeviceType = "VAB",
        MinorVersion = 4,
        PartitionNames = ["system", "vendor"],
        GroupNames = ["main"],
        GroupSizes = [1024]
    };

    private static void WriteConfig(string path, DeliverySourceContainerSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(
            settings, SourceContainerJsonContext.Default.DeliverySourceContainerSettings));
    }

    [Fact]
    public async Task ExportAsync_DerivedSubProject_WritesReadableConfig()
    {
        var project = Path.Combine(_root, "project");
        var stored = SourceContainerMetadataService.GetPath(project, "payload");
        Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
        WriteConfig(stored, PayloadSettings());
        var exported = Path.Combine(_root, "exported-config.json");

        await SourceContainerMetadataService.ExportAsync(project, true, "payload", exported,
            TestContext.Current.CancellationToken);

        var settings = SourceContainerMetadataService.ReadConfigFile(exported);
        Assert.NotNull(settings);
        Assert.Equal("payload", settings.Kind);
        Assert.Equal("payload.bin", settings.SourceName);
        Assert.Equal(new[] { "system", "vendor" }, settings.PartitionNames);
    }

    [Fact]
    public async Task ImportAsync_ValidConfig_WritesToSubProjectMetadata()
    {
        var stored = Path.Combine(_root, "payload-config.json");
        WriteConfig(stored, PayloadSettings());
        var project = Path.Combine(_root, "project");

        await SourceContainerMetadataService.ImportAsync(stored, project, "payload",
            TestContext.Current.CancellationToken);

        Assert.True(SourceContainerMetadataService.HasConfig(project, "payload"));
        Assert.False(SourceContainerMetadataService.HasConfig(project, "super"));
        var settings = SourceContainerMetadataService.Read(project, "payload");
        Assert.NotNull(settings);
        Assert.Equal(4u, settings.MinorVersion);
        Assert.Equal("main", Assert.Single(settings.GroupNames));
    }

    [Fact]
    public async Task ImportAsync_KindMismatch_LeavesSubProjectUntouched()
    {
        var stored = Path.Combine(_root, "payload-config.json");
        WriteConfig(stored, PayloadSettings());
        var project = Path.Combine(_root, "project");

        await Assert.ThrowsAsync<InvalidDataException>(() => SourceContainerMetadataService.ImportAsync(
            stored, project, "super", TestContext.Current.CancellationToken));

        Assert.False(SourceContainerMetadataService.HasConfig(project, "payload"));
        Assert.False(SourceContainerMetadataService.HasConfig(project, "super"));
    }

    [Fact]
    public void RefreshContainerConfigGates_DerivedDirectory_ShowsOnlyMatchingKind()
    {
        var project = Path.Combine(_root, "project");
        WriteConfig(SourceContainerMetadataService.GetPath(project, "super"), new() { Kind = "super" });
        var payloadNode = new ExplorerNode(Path.Combine(_root, "payload-project"), true);
        var superNode = new ExplorerNode(project, true);

        payloadNode.RefreshContainerConfigGates();
        superNode.RefreshContainerConfigGates();

        Assert.False(payloadNode.CanExportSuperConfig);
        Assert.False(payloadNode.CanExportPayloadConfig);
        Assert.True(superNode.CanExportSuperConfig);
        Assert.False(superNode.CanExportPayloadConfig);
    }

    [Fact]
    public void RefreshContainerConfigGates_PayloadFile_ShowsOnlyPayloadEntry()
    {
        var payload = Path.Combine(_root, "payload.bin");
        File.WriteAllBytes(payload, "CrAU0000"u8.ToArray());
        var node = new ExplorerNode(payload, false);

        node.RefreshContainerConfigGates();

        Assert.False(node.CanExportSuperConfig);
        Assert.True(node.CanExportPayloadConfig);
    }

    [Fact]
    public void RefreshContainerConfigGates_OrdinaryFile_ShowsNoEntry()
    {
        var image = Path.Combine(_root, "system.img");
        File.WriteAllBytes(image, new byte[64]);
        var node = new ExplorerNode(image, false);

        node.RefreshContainerConfigGates();

        Assert.False(node.CanExportSuperConfig);
        Assert.False(node.CanExportPayloadConfig);
    }

    [Fact]
    public async Task FindContainerImportsAsync_PayloadMagic_ReturnsOnlyContainer()
    {
        var payload = Path.Combine(_root, "payload.bin");
        File.WriteAllBytes(payload, "CrAU0000"u8.ToArray());
        var plain = Path.Combine(_root, "system.img");
        File.WriteAllBytes(plain, new byte[64]);

        var found = await ImageViewModel.FindContainerImportsAsync([payload, plain],
            TestContext.Current.CancellationToken);

        Assert.Equal([payload], found);
    }

    [Fact]
    public void AddSubProjectRequestMessage_CarriesPrefillPaths()
    {
        var message = new AddSubProjectRequestMessage(["payload.bin"]);

        Assert.Equal(["payload.bin"], message.InitialImagePaths);
        Assert.Empty(new AddSubProjectRequestMessage().InitialImagePaths);
    }
}