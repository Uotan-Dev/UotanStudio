using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Workspace;
using Xunit;

namespace UotanStudio.Tests.ViewModels;

[Collection("Document unpack")]
public sealed class ProjectCreationUnpackTests
{
    [Fact]
    public async Task UnpackFromProjectCreationAsync_InvalidImage_ReturnsFailureSummaryWithoutThrowing()
    {
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var session = new ProjectSession(null, ProjectContextService.Instance.Core);
        await session.CreateNewSolutionAsync(Path.Combine(temp.Path, "Demo.uotan"), token);
        try
        {
            var context = ProjectContextService.Instance;
            var source = Path.Combine(context.EnsureImagesDirectory(), "broken.img");
            await File.WriteAllBytesAsync(source, "not an image"u8.ToArray(), token);
            var entry = new ImageEntryViewModel
            {
                DisplayName = Path.GetFileName(source),
                RelativePath = context.RelativePath(source) ?? throw new InvalidOperationException("Source is outside the project."),
                Format = "unknown"
            };
            var images = ImageViewModel.Instance;

            var warning = await images.UnpackFromProjectCreationAsync([entry], unpackFully: true, token);

            Assert.Equal(string.Format(LanguageService.Instance.GetString("Image_OperationSummary"), 0, 1, 0), warning);
            Assert.False(images.IsOperating);
            Assert.False(entry.IsUnpacked);
        }
        finally
        {
            await session.CloseAsync(persistProject: false, cancellationToken: token, confirmChange: false);
        }
        Assert.False(ProjectContextService.Instance.IsProjectOpen);
    }
}