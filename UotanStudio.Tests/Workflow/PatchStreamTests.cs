using UotanStudio.Services.Patching;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class PatchStreamTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task CopyFileAsync_StagedReplacement_StreamsOverlayWithoutPublishing()
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(_directory.FullName, "input.txt");
        await File.WriteAllTextAsync(path, "old", token);
        await using var run = new PatchRun(preview: true);
        await run.StageTextAsync(path, "updated", "utf8", PatchFileMode.Replace, token);
        await using var target = File.Create(Path.Combine(_directory.FullName, "copy.txt"));

        await run.CopyFileAsync(path, target, token);

        Assert.Equal(7, target.Length);
        target.Position = 0;
        Assert.Equal((int)'u', target.ReadByte());
        Assert.Equal(3, new FileInfo(path).Length);
    }

    [Fact]
    public async Task CopyFileAsync_ChangedDependency_RejectsBeforeWriting()
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(_directory.FullName, "input.txt");
        await File.WriteAllTextAsync(path, "old", token);
        await using var run = new PatchRun(preview: true);
        await run.HashAsync(path, token);
        await File.WriteAllTextAsync(path, "new", token);
        await using var target = File.Create(Path.Combine(_directory.FullName, "copy.txt"));

        await Assert.ThrowsAsync<PatchConflictException>(() => run.CopyFileAsync(path, target, token));
        Assert.Equal(0, target.Length);
    }
}