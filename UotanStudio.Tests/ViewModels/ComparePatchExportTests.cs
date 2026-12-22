using UotanStudio.Firmware.Formats.Diff;
using UotanStudio.ViewModels.Editors.MultiColumnBrowser;
using Xunit;

namespace UotanStudio.Tests.ViewModels;

/// <summary>
/// File-comparison patch export tests: the left file is the patch source, the right file is the target,
/// and the save-picker-supplied path is the only output.
/// <para>文件对比补丁导出测试：左侧文件是补丁源，右侧文件是目标，只有保存对话框给出的路径会被写出。</para>
/// </summary>
public sealed class ComparePatchExportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ComparePatchExportTests", Guid.NewGuid().ToString("N"));

    public ComparePatchExportTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task ExportPatchAsync_TwoSidedFileComparison_ReconstructsRightFromLeft()
    {
        var original = Path.Combine(_root, "original.txt");
        var target = Path.Combine(_root, "target.txt");
        var patch = Path.Combine(_root, "change.bsdiff");
        var restored = Path.Combine(_root, "restored.txt");
        var cancellationToken = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(original, "alpha\nbravo\ncharlie\n", cancellationToken);
        await File.WriteAllTextAsync(target, "alpha\nBRAVO\ncharlie\ndelta\n", cancellationToken);
        var viewModel = new MultiColumnBrowserViewModel();
        try
        {
            await viewModel.OpenCompareFilesAsync(original, target);

            Assert.True(viewModel.CanExportPatch);
            await viewModel.ExportPatchAsync(patch);

            Assert.True(File.Exists(patch));
            var applied = await DeltaEngine.ApplyDeltaAsync(original, patch, restored, cancellationToken);
            Assert.True(applied.Success, applied.ErrorMessage);
            Assert.Equal(
                await File.ReadAllBytesAsync(target, cancellationToken),
                await File.ReadAllBytesAsync(restored, cancellationToken));
            Assert.False(viewModel.IsBusy);
            Assert.False(viewModel.HasError);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public async Task ExportPatchAsync_WithoutTwoSidedComparison_DoesNotWriteOutput()
    {
        var patch = Path.Combine(_root, "blocked.bsdiff");
        var viewModel = new MultiColumnBrowserViewModel();
        try
        {
            await viewModel.ExportPatchAsync(patch);

            Assert.False(viewModel.CanExportPatch);
            Assert.False(File.Exists(patch));
            Assert.True(viewModel.HasError);
            Assert.False(viewModel.IsBusy);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }
}