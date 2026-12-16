using System.IO.Compression;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Models;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Editors;
using Xunit;

namespace UotanStudio.Tests.ViewModels;

/// <summary>
/// DexEditorViewModel decompile-command tests: command registration and cancellation, localized failure text,
/// plain-file and container-entry output naming, and the open-document request the command sends.
/// <para>DexEditorViewModel 反编译命令测试：命令注册与取消、本地化失败文案、单文件与容器条目输出命名，
/// 以及命令发出的打开文档请求。</para>
/// </summary>
public sealed class DexEditorViewModelDecompileTests : IDisposable
{
    private readonly string _root;

    public DexEditorViewModelDecompileTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "DexEditorViewModelDecompileTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Constructor_RegistersDecompileCommand()
    {
        var viewModel = new DexEditorViewModel();

        Assert.NotNull(viewModel.DecompileCommand);
        viewModel.DecompileCommand.Cancel();
    }

    [Fact]
    public async Task DecompileAsync_CancelledToken_DoesNotWriteOrReportFailure()
    {
        var input = Path.Combine(_root, "cancelled.dex");
        CreateDex("Lcom/example/Alpha;").Write(input);
        var viewModel = new DexEditorViewModel { FilePath = input };
        using var source = new CancellationTokenSource();
        source.Cancel();

        await viewModel.DecompileAsync(source.Token);

        Assert.Empty(viewModel.CompileError);
        Assert.False(viewModel.IsBusy);
        Assert.False(File.Exists(Path.Combine(_root, "cancelled.java")));
    }

    [Fact]
    public async Task DecompileCommand_MissingInput_ShowsLocalizedFailureOnly()
    {
        var viewModel = new DexEditorViewModel { FilePath = Path.Combine(_root, "missing.dex") };

        await viewModel.DecompileCommand.ExecuteAsync(null);

        var localized = LanguageService.Instance.GetString("UserError_DecompileFailed");
        Assert.False(string.IsNullOrEmpty(localized));
        Assert.NotEqual("UserError_DecompileFailed", localized);
        Assert.Equal(localized, viewModel.CompileError);
        Assert.DoesNotContain("DEX file not found", viewModel.CompileError);
    }

    [Fact]
    public void DecompileLabels_ResolveToBundledText()
    {
        Assert.NotEqual("Dock_Dex_Decompile", LanguageService.Instance.GetString("Dock_Dex_Decompile"));
        Assert.NotEqual("UserError_DecompileFailed", LanguageService.Instance.GetString("UserError_DecompileFailed"));
    }

    [Fact]
    public async Task DecompileCommand_UnwritableOutput_ShowsLocalizedFailure()
    {
        var input = Path.Combine(_root, "blocked.dex");
        CreateDex("Lcom/example/Blocked;").Write(input);
        Directory.CreateDirectory(Path.Combine(_root, "blocked.java"));
        var viewModel = new DexEditorViewModel { FilePath = input };

        await viewModel.DecompileCommand.ExecuteAsync(null);

        Assert.Equal(LanguageService.Instance.GetString("UserError_DecompileFailed"), viewModel.CompileError);
        Assert.DoesNotContain("Exception", viewModel.CompileError);
        Assert.True(Directory.Exists(Path.Combine(_root, "blocked.java")));
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task DecompileCommand_PlainDex_WritesJavaFileAndRequestsDocumentOpen()
    {
        var input = Path.Combine(_root, "command.dex");
        CreateDex("Lcom/example/Ready;").Write(input);
        var viewModel = new DexEditorViewModel { FilePath = input };
        var recipient = new object();
        OpenDocumentRequestMessage? opened = null;
        WeakReferenceMessenger.Default.Register<object, OpenDocumentRequestMessage>(
            recipient, (_, message) => opened = message);
        try
        {
            await viewModel.DecompileCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<OpenDocumentRequestMessage>(recipient);
        }

        var output = Path.Combine(_root, "command.java");
        Assert.True(File.Exists(output), viewModel.CompileError);
        Assert.Empty(viewModel.CompileError);
        Assert.NotNull(opened);
        Assert.Equal(output, opened!.Path);
        Assert.Contains("class Ready", await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken));
        Assert.Equal(EditorOpenMode.Text, DocumentFormatPolicy.ResolveMode(output));
        Assert.Equal("java", SyntaxLanguageRegistry.GetLanguageId(output));
    }

    [Fact]
    public async Task DecompileCommand_ContainerEntry_WritesEntryQualifiedJavaFile()
    {
        var jar = Path.Combine(_root, "bundle.jar");
        WriteContainer(
            jar,
            ("classes.dex", CreateDex("Lcom/example/First;").ToArray()),
            ("classes2.dex", CreateDex("Lcom/example/Second;").ToArray()));
        var viewModel = new DexEditorViewModel { FilePath = jar, SelectedEntry = "classes2.dex" };

        await viewModel.DecompileCommand.ExecuteAsync(null);

        var output = Path.Combine(_root, "bundle-classes2.java");
        Assert.True(File.Exists(output), viewModel.CompileError);
        Assert.Contains("class Second", await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken));
    }

    private static DexFile CreateDex(params string[] classDescriptors)
    {
        var dex = new DexFile("035");
        dex.Strings.Add("Ljava/lang/Object;");
        dex.Types.Add("Ljava/lang/Object;");
        foreach (var descriptor in classDescriptors)
        {
            dex.Strings.Add(descriptor);
            var typeIndex = dex.Types.Count;
            dex.Types.Add(descriptor);
            dex.Classes.Add(new ClassDefinition
            {
                TypeIndex = typeIndex,
                AccessFlags = AccessFlags.Public,
                SuperclassIndex = 0
            });
        }

        return dex;
    }

    private static void WriteContainer(string path, params (string Name, byte[] Content)[] entries)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var output = entry.Open();
            output.Write(content);
        }
    }
}