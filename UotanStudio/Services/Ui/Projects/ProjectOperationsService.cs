using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Composition;
using UotanStudio.Messages;
using UotanStudio.Pipeline.Delivery;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.Services.Workspace;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.ViewModels.Workspace;

namespace UotanStudio.Services.Ui.Projects;

/// <summary>Desktop compatibility facade over the independent project lifecycle library.
/// <para>包装独立项目生命周期库的桌面兼容门面。</para></summary>
public sealed class ProjectOperationsService
{
    private static readonly Lazy<ProjectOperationsService> LazyInstance = new(() => new());
    private static int _containerLookup;
    private readonly IProjectWorkspace _workspace;

    /// <summary>
    /// Gets the singleton project-operations facade: the container instance when <see cref="ServiceHub"/>
    /// is initialized, otherwise the lazy default used by tests and by code that runs before the
    /// composition root exists.
    /// <para>获取工程操作单例门面：<see cref="ServiceHub"/> 已初始化时返回容器实例，否则返回测试与组合根
    /// 建立前代码使用的惰性默认实例。</para>
    /// </summary>
    /// <value>The shared project-operations facade. <para>共享的工程操作门面。</para></value>
    public static ProjectOperationsService Instance
    {
        get
        {
            if (Interlocked.CompareExchange(ref _containerLookup, 1, 0) == 0)
            {
                try
                {
                    if (ServiceHub.TryGet<ProjectOperationsService>() is { } registered)
                    {
                        return registered;
                    }
                }
                finally
                {
                    Volatile.Write(ref _containerLookup, 0);
                }
            }

            return LazyInstance.Value;
        }
    }

    /// <summary>
    /// Gets the lazy default instance without resolving the container, so a registration factory can
    /// return it without re-entering <c>Instance</c> or the service provider.
    /// <para>获取不解析容器的惰性默认实例，使注册工厂返回它时不会重新进入 <c>Instance</c> 或服务提供程序。</para>
    /// </summary>
    /// <value>The shared default instance. <para>共享的默认实例。</para></value>
    internal static ProjectOperationsService Default => LazyInstance.Value;

    private readonly ProjectSession _session;
    private object? _workspaceOwner;
    internal bool IsWorkspaceAttached => _workspaceOwner is not null;

    /// <summary>Attaches the one desktop shell supported by the global firmware metadata context.
    /// <para>附着全局固件元数据上下文所支持的唯一桌面外壳。</para></summary>
    /// <param name="nodes">The node editor binding to attach.<para>要附着的节点编辑绑定。</para></param>
    /// <param name="workspace">The workspace binding to attach.<para>要附着的工作区绑定。</para></param>
    /// <returns>A token that detaches the shell when disposed.<para>释放时解除外壳附着的令牌。</para></returns>
    internal IDisposable AttachWorkspace(NodeEditorViewModel nodes, WorkspaceViewModel workspace)
    {
        if (_workspaceOwner is not null) throw new InvalidOperationException("A desktop shell already owns this project service.");
        var owner = new object();
        _workspaceOwner = owner;
        NodeEditorVM = nodes;
        WorkspaceVM = workspace;
        return new WorkspaceBinding(this, owner, nodes, workspace);
    }

    private sealed class WorkspaceBinding(ProjectOperationsService service, object owner,
        NodeEditorViewModel nodes, WorkspaceViewModel workspace) : IDisposable
    {
        public void Dispose()
        {
            if (!ReferenceEquals(service._workspaceOwner, owner)) return;
            if (ReferenceEquals(service.NodeEditorVM, nodes)) service.NodeEditorVM = null;
            if (ReferenceEquals(service.WorkspaceVM, workspace)) service.WorkspaceVM = null;
            service._workspaceOwner = null;
        }
    }

    static ProjectOperationsService()
    {
        ProjectDiagnostics.Message += (level, source, message) => LogService.Instance.Write(level switch
        {
            ProjectLogLevel.Warn => LogLevel.Warn,
            ProjectLogLevel.Error => LogLevel.Error,
            _ => LogLevel.Info
        }, source, message);
    }

    internal ProjectOperationsService() : this(new ProjectWorkspaceCoordinator()) { }
    internal ProjectOperationsService(IProjectWorkspace workspace)
    {
        _workspace = workspace;
        _session = new(workspace, ProjectContextService.Instance.Core, OperationHistoryService.Instance.Core);
        _session.CaptureState = CaptureSolutionState;
        _session.Changed += OnSessionChanged;
        _session.SolutionReloaded += OnSolutionReloaded;
    }

    private const string PanelStateKey = "panels";
    private const string ExplorerStateKey = "explorer";
    /// <summary>Delegate slot that captures the delivery plan element before solution saves.
    /// <para>在解决方案保存前捕获交付计划元素的委托槽位。</para></summary>
    /// <value>The capture delegate, or <see langword="null"/> when unset.<para>捕获委托；未设置时为 <see langword="null"/>。</para></value>
    internal Func<JsonElement?>? CaptureDeliveryState { get; set; }
    /// <summary>Delivery plan element carried by the most recently opened/saved solution; null when absent.
    /// <para>最近打开或保存的解决方案所携带的交付计划元素；缺失时为 <see langword="null"/>。</para></summary>
    /// <value>The pending delivery plan element, or <see langword="null"/> when absent.<para>待处理的交付计划元素；缺失时为 <see langword="null"/>。</para></value>
    internal JsonElement? PendingDeliveryState => _session.SolutionState is { } state
        && state.TryGetValue(DeliveryPlanStore.StateKey, out var delivery) ? delivery : null;
    /// <summary>Persists the delivery plan and panel visibility by rewriting only the solution file.
    /// <para>仅重写解决方案文件即可持久化交付计划与工作区可见性。</para></summary>
    public Task PersistSolutionStateAsync() => _session.PersistSolutionStateAsync();

    /// <summary>Holds the project session gate while a patch graph reads and publishes project files.
    /// <para>在补丁图读取并发布项目文件期间持有项目会话门。</para></summary>
    /// <param name="operation">The gated asynchronous operation to run.<para>要受门控执行的异步操作。</para></param>
    /// <param name="cancellationToken">Token that cancels the wait and the operation.<para>用于取消等待与操作的令牌。</para></param>
    internal Task ExecuteFileOperationAsync(Func<Task> operation, CancellationToken cancellationToken)
        => _session.ExecuteFileOperationAsync(operation, cancellationToken);

    private Dictionary<string, JsonElement>? CaptureSolutionState()
    {
        Dictionary<string, JsonElement> state = [];
        if (CaptureDeliveryState?.Invoke() is { ValueKind: JsonValueKind.Object } delivery)
            state[DeliveryPlanStore.StateKey] = delivery;
        else if (_session.SolutionState is { } previous && previous.TryGetValue(DeliveryPlanStore.StateKey, out var kept))
            state[DeliveryPlanStore.StateKey] = kept;
        var panels = WorkspacePanelService.Instance.CaptureVisibility();
        state[PanelStateKey] = JsonSerializer.SerializeToElement(panels, AppSettingsJsonContext.Default.DictionaryStringBoolean);
        if (ProjectExplorer is { } explorer && explorer.CaptureExpandedPaths() is { } expanded)
        {
            state[ExplorerStateKey] = JsonSerializer.SerializeToElement(expanded, AppSettingsJsonContext.Default.ListString);
        }
        else if (_session.SolutionState is { } previousState
            && previousState.TryGetValue(ExplorerStateKey, out var keptExplorer))
        {
            state[ExplorerStateKey] = keptExplorer;
        }
        return state;
    }

    private ProjectExplorerViewModel? ProjectExplorer
        => (_workspace as ProjectWorkspaceCoordinator)?.Workspace?.ProjectExplorer;

    private Dictionary<string, JsonElement>? _restoredState;
    private int _solutionReloadGeneration;
    internal int SolutionReloadGeneration => _solutionReloadGeneration;
    private void OnSolutionReloaded() => _solutionReloadGeneration++;

    private void OnSessionChanged()
    {
        var stateChanged = !ReferenceEquals(_restoredState, _session.SolutionState);
        if (stateChanged)
        {
            _restoredState = _session.SolutionState;
            if (_session.SolutionState is { } state && state.TryGetValue(PanelStateKey, out var panels)
                && panels.Deserialize(AppSettingsJsonContext.Default.DictionaryStringBoolean) is { Count: > 0 } visibility)
                WorkspacePanelService.Instance.RestoreVisibility(visibility);
        }
        WeakReferenceMessenger.Default.Send(new ProjectContextChangedMessage());
        if (stateChanged)
        {
            RestoreExplorerExpansion();
        }
    }

    /// <summary>
    /// Re-expands the explorer directories stored with the solution after the project-context-changed message
    /// rebuilt the tree, so a save that follows the restore observes the restored shape instead of a collapsed
    /// tree. Failures are logged by the view model and never break the session notification.
    /// <para>在工程上下文变更消息重建树之后，重新展开随解决方案保存的资源管理器目录，使还原之后的保存能观察到
    /// 还原后的形态而不是全折叠的树。失败由视图模型记录日志，绝不打断会话通知。</para>
    /// </summary>
    private void RestoreExplorerExpansion()
    {
        if (_session.SolutionState is not { } restored
            || !restored.TryGetValue(ExplorerStateKey, out var explorer)
            || explorer.Deserialize(AppSettingsJsonContext.Default.ListString) is not { } expanded
            || ProjectExplorer is not { } model)
        {
            return;
        }

        _ = RestoreExplorerExpansionAsync(model, expanded);
    }

    private async Task RestoreExplorerExpansionAsync(
        ProjectExplorerViewModel model, IReadOnlyList<string> expanded)
    {
        try
        {
            await model.RestoreExpandedPathsAsync(expanded);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Warn, "Explorer",
                $"Restoring the explorer expansion failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private ProjectWorkspaceCoordinator DesktopWorkspace => _workspace as ProjectWorkspaceCoordinator
        ?? throw new InvalidOperationException("This project service uses an explicitly supplied workspace adapter.");
    public NodeEditorViewModel? NodeEditorVM { get => DesktopWorkspace.NodeEditor; set => DesktopWorkspace.NodeEditor = value; }
    public WorkspaceViewModel? WorkspaceVM { get => DesktopWorkspace.Workspace; set => DesktopWorkspace.Workspace = value; }
    public string? CurrentProjectPath { get => _session.CurrentProjectPath; set => _session.CurrentProjectPath = value; }
    internal bool IsBusy => _session.IsBusy;
    internal bool IsImageOperationRunning => DesktopWorkspace.IsImageOperationRunning;
    internal Func<Task<bool>>? BeforeProjectChangeAsync { get => _session.BeforeProjectChangeAsync; set => _session.BeforeProjectChangeAsync = value; }
    internal Task WaitForIdleAsync() => _session.WaitForIdleAsync();
    internal async Task AutoSaveAsync(bool persistProject = true, bool persistPageState = true)
    {
        if (IsBusy)
        {
            return;
        }
        await _session.AutoSaveAsync(persistProject, persistPageState);
        AttachedNodeEditor?.MarkAllSaved();
    }
    public Task CreateNewSolutionAsync(string path, CancellationToken cancellationToken = default)
        => _session.CreateNewSolutionAsync(path, cancellationToken);
    public Task<bool> OpenProjectFromPathAsync(string path) => _session.OpenProjectFromPathAsync(path);
    internal ProjectOpenFailure OpenFailure => _session.OpenFailure;
    internal int? OpenFailureStoredVersion => _session.OpenFailureStoredVersion;
    internal string? OpenFailurePath => _session.OpenFailurePath;
    public async Task<bool> SaveAsync(bool saveActiveDocument = true)
    {
        var saved = await _session.SaveAsync(saveActiveDocument);
        if (saved)
        {
            AttachedNodeEditor?.MarkAllSaved();
        }
        return saved;
    }

    private NodeEditorViewModel? AttachedNodeEditor
        => _workspace is ProjectWorkspaceCoordinator coordinator ? coordinator.NodeEditor : null;
    /// <summary>Saves the project under a new path and clears every node-editor dirty flag after the save succeeds.
    /// <para>把工程另存为新路径，并在保存成功后清除节点编辑器的全部脏标记。</para></summary>
    /// <param name="path">Destination solution file path; the session switches to it only after publication succeeds.
    /// <para>目标解决方案文件路径；仅在发布成功后才会切换到该路径。</para></param>
    /// <returns>A task that completes after the copy is published and the session root switched.
    /// <para>副本发布并切换会话根目录后完成的任务。</para></returns>
    public async Task SaveAsAsync(string path)
    {
        await _session.SaveAsAsync(path);
        AttachedNodeEditor?.MarkAllSaved();
    }
    public Task ImportFilesAsync(string[] paths) => _session.ImportFilesAsync(paths);
    public Task AddSubProjectAsync(string fwPath) => _session.AddSubProjectAsync(fwPath);
    public Task ImportSubProjectAsync(string dirPath) => _session.ImportSubProjectAsync(dirPath);
    public Task SaveActiveDocumentAsync() => _session.SaveActiveDocumentAsync();
    public Task PersistToAsync(string path) => _session.PersistToAsync(path);
    internal Task PersistToAsync(string path, bool persistPageState) => _session.PersistToAsync(path, persistPageState);
    public Task<bool> SwitchSubProjectAsync(string name) => _session.SwitchSubProjectAsync(name, persistCurrent: false);
    public Task<bool> CloseAsync() => _session.CloseAsync();
    internal Task<bool> CloseAfterSaveAsync() => _session.CloseAsync(confirmChange: false);
    public ProjectSessionState State => _session.State;
    public Task<bool> RenameSubProjectAsync(string name, string newName, CancellationToken cancellationToken = default)
        => _session.RenameSubProjectAsync(name, newName, cancellationToken);
    public Task<bool> RemoveSubProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.RemoveSubProjectAsync(name, cancellationToken);
    public Task<bool> CreateNodeProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.CreateNodeProjectAsync(name, cancellationToken);
    public Task<bool> OpenNodeProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.OpenNodeProjectAsync(name, cancellationToken);
    public Task<bool> CloseNodeProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.CloseNodeProjectAsync(name, cancellationToken);
    public Task<bool> RemoveNodeProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.RemoveNodeProjectAsync(name, cancellationToken);
    public Task<bool> SetActiveNodeProjectAsync(string name, CancellationToken cancellationToken = default)
        => _session.SetActiveNodeProjectAsync(name, cancellationToken);
    public Task ExportPackageAsync(string output, CancellationToken cancellationToken = default)
        => _session.ExportPackageAsync(output, cancellationToken);
    public Task<bool> ImportPackageAsync(string archive, string destination, CancellationToken cancellationToken = default)
        => _session.ImportPackageAsync(archive, destination, cancellationToken);
    public Task<bool> UndoAsync(CancellationToken cancellationToken = default) => _session.UndoAsync(cancellationToken);
    public Task<bool> RedoAsync(CancellationToken cancellationToken = default) => _session.RedoAsync(cancellationToken);
    internal bool CanUndo => _session.History.CanUndo;
    internal bool CanRedo => _session.History.CanRedo;
    public Task ExportAsync(string output, CancellationToken cancellationToken = default) => _session.ExportAsync(output, cancellationToken);

    /// <summary>
    /// Gets the live session this facade wraps, so an in-process adapter (such as the embedded MCP
    /// server) can borrow it under the same operation gate instead of re-parsing the solution file.
    /// <para>获取本门面包裹的活动会话，使进程内的适配层（例如内嵌 MCP 服务器）能在同一操作门下借用它，
    /// 而不必重新解析解决方案文件。</para>
    /// </summary>
    /// <value>The single session bound to this facade. <para>绑定到本门面的唯一会话。</para></value>
    internal ProjectSession Session => _session;
}