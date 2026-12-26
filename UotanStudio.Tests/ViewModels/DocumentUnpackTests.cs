using System.IO.Compression;
using UotanStudio.Archive.Zip;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Core.Repacking;
using UotanStudio.Services.Projects;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Workspace;
using Xunit;

namespace UotanStudio.Tests.ViewModels;

[CollectionDefinition("Document unpack", DisableParallelization = true)]
public sealed class DocumentUnpackCollection;

[Collection("Document unpack")]
public sealed class DocumentUnpackTests
{
    [Fact]
    public async Task RunExplorerOperationAsync_NoSolution_UsesRegisteredGzipHandler()
    {
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "payload.gz");
        using (var file = File.Create(source))
        using (var gzip = CompressionService.CreateCompressionStream(file, CompressionFormat.Gzip))
        {
            gzip.Write("firmware"u8);
        }

        await ImageViewModel.Instance.RunExplorerOperationAsync(source, pack: false);

        var output = Path.Combine(temp.Path, "payload", "payload");
        Assert.Equal("firmware", await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken));
        Assert.NotNull(RepackMetadata.ResolveActualMetadataPath(Path.Combine(temp.Path, "payload"), RepackMetadataContext.LocalDirectory));
    }

    [Fact]
    public async Task RunExplorerOperationAsync_InvalidStandaloneZip_RemovesPartialOutput()
    {
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
        using var temp = new TempDirectory();
        var source = temp.Write("broken.zip", "invalid archive");
        var images = ImageViewModel.Instance;

        await images.RunExplorerOperationAsync(source, pack: false);

        Assert.False(Directory.Exists(Path.Combine(temp.Path, "broken")));
        Assert.Equal("invalid archive", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        Assert.False(images.IsOperating);
    }

    [Fact]
    public async Task RunExplorerOperationAsync_NoSolution_ExtractsBesideSourceWithoutOverwritingExistingFiles()
    {
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "sample.zip");
        using (var archive = ZipContainer.Create(source))
        {
            using var entry = archive.CreateEntry("folder/content.txt", CompressionLevel.Fastest).Open();
            entry.Write("original"u8);
        }

        var images = ImageViewModel.Instance;
        await images.RunExplorerOperationAsync(source, pack: false);

        var output = Path.Combine(temp.Path, "sample", "folder", "content.txt");
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("original", await File.ReadAllTextAsync(output, token));
        await File.WriteAllTextAsync(output, "edited", token);
        await images.RunExplorerOperationAsync(source, pack: false);

        Assert.Equal("edited", await File.ReadAllTextAsync(output, token));
        Assert.True(File.Exists(source));
        Assert.False(images.IsOperating);
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
    }
}