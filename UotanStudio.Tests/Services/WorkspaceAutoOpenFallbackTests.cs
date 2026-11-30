using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Services;
using UotanStudio.Services.Workspace;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Editors;
using UotanStudio.ViewModels.Settings;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.Views.Workspace;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>Checks that automatic document opening degrades to the hex view when the specialized editor fails. <para>检查自动打开在专用编辑器失败时回退到十六进制视图。</para></summary>
[Collection("Workspace panel state")]
public sealed class WorkspaceAutoOpenFallbackTests : IDisposable
{
    public WorkspaceAutoOpenFallbackTests() => WorkspacePanelService.Instance.ResetForTests();

    public void Dispose()
    {
        WorkspacePanelService.Instance.ResetForTests();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task OpenDocumentAsync_AutoApkParseFailure_LogsAndFallsBackToHex()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = WriteBrokenApk(root);
            var (workspace, documentDock) = CreateWorkspace();

            await workspace.OpenDocumentAsync(path, EditorOpenMode.Auto);

            var hex = Assert.IsType<HexEditorViewModel>(Assert.Single(documentDock.VisibleDockables!));
            Assert.Equal(path, hex.FilePath);
            Assert.DoesNotContain(documentDock.VisibleDockables!, dockable => dockable is APPEditorViewModel);
            Assert.Contains(LogService.Instance.Entries, entry =>
                entry.Message.Contains(path, StringComparison.Ordinal)
                && entry.Message.Contains("falling back to the hex editor", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task OpenDocumentAsync_ExplicitApkParseFailure_KeepsTheSpecializedEditor()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = WriteBrokenApk(root);
            var (workspace, documentDock) = CreateWorkspace();

            await workspace.OpenDocumentAsync(path, EditorOpenMode.APP);

            Assert.IsType<APPEditorViewModel>(Assert.Single(documentDock.VisibleDockables!));
            Assert.DoesNotContain(documentDock.VisibleDockables!, dockable => dockable is HexEditorViewModel);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "uotan-auto-fallback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string WriteBrokenApk(string root)
    {
        var path = Path.Combine(root, "broken.apk");
        File.WriteAllBytes(path, "this is not a zip container"u8.ToArray());
        return path;
    }

    private static (WorkspaceViewModel Workspace, DocumentDock DocumentDock) CreateWorkspace()
    {
        var factory = new HeadlessWorkspaceDockFactory();
        var documentDock = new DocumentDock
        {
            Id = "DocumentsPane",
            VisibleDockables = factory.CreateList<IDockable>()
        };
        var mainLayout = new ProportionalDock
        {
            Id = "WorkspaceMainLayout",
            Orientation = Orientation.Horizontal,
            VisibleDockables = factory.CreateList<IDockable>(documentDock)
        };
        var root = factory.CreateRootDock();
        root.Id = "Root";
        root.ActiveDockable = mainLayout;
        root.DefaultDockable = mainLayout;
        root.VisibleDockables = factory.CreateList<IDockable>(mainLayout);
        factory.InitLayout(root);

        var workspace = new WorkspaceViewModel(factory) { Layout = root };
        return (workspace, documentDock);
    }

    private sealed class HeadlessWorkspaceDockFactory() : WorkspaceDockFactory(new AiSettingsViewModel())
    {
        protected override IHostWindow CreateHostWindow() => null!;
    }
}