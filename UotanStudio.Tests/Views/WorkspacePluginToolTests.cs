using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Tests.Workflow;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Views;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class WorkspacePluginToolTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly List<LogEntry> _entries = [];
    private readonly Action _unsubscribe;
    private readonly string _pluginsDirectory;

    public WorkspacePluginToolTests()
    {
        NodeFactoryRegistrar.RegisterAll();
        _pluginsDirectory = Path.Combine(_directory.FullName, "plugins");
        _unsubscribe = LogService.Instance.Subscribe((_, entry) =>
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        });
    }

    public void Dispose()
    {
        _unsubscribe();
        _directory.Delete(recursive: true);
    }

    private VisualPluginManager CreateManager() =>
        new(_pluginsDirectory, new PublisherTrustStore(Path.Combine(_directory.FullName, "trust.json")));

    private static FlowNodeViewModel CreateNode(string typeKey) =>
        NodeFactoryRegistrar.Descriptors.Single(descriptor => descriptor.TypeKey == typeKey).Factory();

    private static NodeConnectionViewModel Flow(FlowNodeViewModel source, FlowNodeViewModel target) =>
        new(source.Output.First(port => port.Title == "Completed"),
            target.Input.First(port => port.PortType == NodePortType.Flow));

    private static VisualPluginPackage CreateTemplatePackage(string name, string id, string? outputPath = null)
    {
        List<FlowNodeViewModel> nodes = [CreateNode("Flow.Start")];
        List<NodeConnectionViewModel> connections = [];
        if (outputPath is not null)
        {
            var publish = CreateNode("File.Text.Publish");
            publish.Input.Single(port => port.Title == "Output Path").InitialValue = outputPath;
            publish.Input.Single(port => port.Title == "Text").InitialValue = "A";
            connections.Add(Flow(nodes[^1], publish));
            nodes.Add(publish);
        }

        var end = CreateNode("Flow.End");
        connections.Add(Flow(nodes[^1], end));
        nodes.Add(end);
        return VisualPluginPackageBuilder.Create(name, id, VisualPluginKind.WorkflowTemplate, nodes, connections,
            "tests", portable: false, description: "Test flow", version: "1.0.0");
    }

    private LogEntry[] EntriesContaining(string fragment)
    {
        lock (_entries)
        {
            return [.. _entries.Where(entry => entry.Message.Contains(fragment, StringComparison.Ordinal))];
        }
    }

    [Fact]
    public async Task Constructor_InstalledTemplatePackage_RegistersEntryWithoutBuiltIns()
    {
        var manager = CreateManager();
        using (var empty = new PluginToolViewModel(manager))
        {
            Assert.Empty(empty.Plugins);
        }

        var package = CreateTemplatePackage("Installed Flow", "test.installed");
        var installed = await manager.InstallPackageAsync(package, TestContext.Current.CancellationToken);
        using var tool = new PluginToolViewModel(manager);

        var entry = Assert.Single(tool.Plugins);
        Assert.Equal(installed.Id, entry.Id);
        Assert.Equal(installed.Name, entry.Name);
        Assert.Same(entry, tool.SelectedPlugin);
    }

    [Fact]
    public async Task Refresh_ExternalPackageFiles_RegistersAndRemovesEntries()
    {
        var manager = CreateManager();
        using var tool = new PluginToolViewModel(manager);
        Assert.Empty(tool.Plugins);
        var path = Path.Combine(_pluginsDirectory, "test.external.uotanplugin.json");
        await VisualPluginFile.SaveAsync(path, CreateTemplatePackage("External Flow", "test.external"),
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_pluginsDirectory, "broken.uotanplugin.json"), "{ not json",
            TestContext.Current.CancellationToken);

        tool.Refresh();

        var entry = Assert.Single(tool.Plugins);
        Assert.Equal("test.external", entry.Id);
        File.Delete(path);
        tool.Refresh();
        Assert.Empty(tool.Plugins);
    }

    [Fact]
    public async Task Start_InstalledTemplate_ExecutesFlowDirectlyAndWritesOutput()
    {
        var manager = CreateManager();
        var outputPath = Path.Combine(_directory.FullName, "written.bin");
        await manager.InstallPackageAsync(CreateTemplatePackage("Write Flow", "test.write-flow", outputPath),
            TestContext.Current.CancellationToken);
        List<string> dialogs = [];
        using var tool = new PluginToolViewModel(manager, null,
            message =>
            {
                dialogs.Add(message);
                return Task.CompletedTask;
            },
            LogService.Instance, null, () => null);
        var entry = Assert.Single(tool.Plugins);

        await tool.StartPluginCommand.ExecuteAsync(entry);

        Assert.True(dialogs.Count == 0, string.Join(" | ", EntriesContaining("Plugin_FlowFailed").Select(entry => entry.Message)));
        Assert.Equal("A", await File.ReadAllTextAsync(outputPath, TestContext.Current.CancellationToken));
        Assert.False(tool.IsRunning);
        Assert.Equal(LanguageService.Instance.GetString("Plugin_FlowCompleted", entry.Name), tool.Status);
    }

    [Fact]
    public async Task Start_ThrowingFlow_ReportsErrorDialogAndGlobalLog()
    {
        var manager = CreateManager();
        await manager.InstallPackageAsync(CreateTemplatePackage("Broken Flow", "test.broken"),
            TestContext.Current.CancellationToken);
        List<string> dialogs = [];
        using var tool = new PluginToolViewModel(manager,
            (_, _) => throw new InvalidOperationException("boom"),
            message =>
            {
                dialogs.Add(message);
                return Task.CompletedTask;
            },
            LogService.Instance, null, () => null);
        var entry = Assert.Single(tool.Plugins);

        await tool.StartPluginCommand.ExecuteAsync(entry);

        Assert.Equal(LanguageService.Instance.GetString("Plugin_FlowFailed", entry.Name), Assert.Single(dialogs));
        Assert.Equal(LanguageService.Instance.GetString("Plugin_FlowFailed", entry.Name), tool.Status);
        Assert.Contains(EntriesContaining("boom"), entryLog => entryLog.Level == LogLevel.Error);
        Assert.False(tool.IsRunning);
    }

    [Fact]
    public async Task Start_FailedResult_ReportsErrorDialogAndGlobalLog()
    {
        var manager = CreateManager();
        await manager.InstallPackageAsync(CreateTemplatePackage("Failing Flow", "test.failing"),
            TestContext.Current.CancellationToken);
        List<string> dialogs = [];
        using var tool = new PluginToolViewModel(manager,
            (_, _) => Task.FromResult(ExecutionResult.Failed("engine exploded")),
            message =>
            {
                dialogs.Add(message);
                return Task.CompletedTask;
            },
            LogService.Instance, null, () => null);
        var entry = Assert.Single(tool.Plugins);

        await tool.StartPluginCommand.ExecuteAsync(entry);

        Assert.Equal(LanguageService.Instance.GetString("Plugin_FlowFailed", entry.Name), Assert.Single(dialogs));
        Assert.Equal(LanguageService.Instance.GetString("Plugin_FlowFailed", entry.Name), tool.Status);
        Assert.Contains(EntriesContaining("engine exploded"), entryLog => entryLog.Level == LogLevel.Error);
        Assert.False(tool.IsRunning);
    }
}