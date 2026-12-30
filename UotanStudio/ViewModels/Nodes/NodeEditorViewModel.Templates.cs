using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.VisualPlugins;

namespace UotanStudio.ViewModels.Nodes;

/// <summary>
/// A workflow template offered as a one-click insertion action in the node editor toolbox.
/// <para>节点编辑器工具箱中提供的一键插入工作流模板条目。</para>
/// </summary>
public sealed class WorkflowTemplateItem
{
    /// <summary>
    /// Gets the display name of the template.
    /// <para>获取模板的显示名称。</para>
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the one-sentence description of the template.
    /// <para>获取模板的一句话说明。</para>
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// Gets the version of the template.
    /// <para>获取模板的版本号。</para>
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Gets the command that inserts the template into the current canvas.
    /// <para>获取把模板插入当前画布的命令。</para>
    /// </summary>
    public IRelayCommand CreateCommand { get; }

    /// <summary>
    /// Creates a toolbox entry from the template's display text and insertion action.
    /// <para>根据模板的显示文本与插入动作创建工具箱条目。</para>
    /// </summary>
    /// <param name="name">Template display name. <para>模板显示名称。</para></param>
    /// <param name="summary">Template description. <para>模板说明。</para></param>
    /// <param name="createCommand">Command run when the entry is activated. <para>条目被激活时执行的命令。</para></param>
    /// <param name="version">Template version. <para>模板版本号。</para></param>
    public WorkflowTemplateItem(string name, string summary, IRelayCommand createCommand, string version = "")
    {
        Name = name;
        Summary = summary;
        Version = version;
        CreateCommand = createCommand;
    }
}

public partial class NodeEditorViewModel
{
    private ObservableCollection<WorkflowTemplateItem>? _workflowTemplates;
    private VisualPluginManager? _visualPluginManager;
    private VisualPluginManager? _workflowTemplateManager;

    /// <summary>
    /// Gets whether the workflow template section in the toolbox is expanded.
    /// <para>获取工具箱中的工作流模板区域是否展开。</para>
    /// </summary>
    public bool AreWorkflowTemplatesExpanded
    {
        get => field;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Gets the workflow templates shown in the toolbox: installed and available workflow-template packages only.
    /// The collection is filled on first read and refreshed when the template library changes.
    /// <para>获取工具箱中显示的工作流模板：仅包含已安装且可用的工作流模板包。集合在首次读取时填充，并在模板库变化时刷新。</para>
    /// </summary>
    public ObservableCollection<WorkflowTemplateItem> WorkflowTemplates
    {
        get
        {
            if (_workflowTemplates is null)
            {
                _workflowTemplates = [];
                _workflowTemplateManager = _visualPluginManager ?? VisualPluginManager.Instance;
                _workflowTemplateManager.Changed += OnWorkflowPluginLibraryChanged;
                RefreshWorkflowTemplates();
            }

            return _workflowTemplates;
        }
    }

    /// <summary>
    /// Imports a workflow-template package file into the template library and refreshes the toolbox entries.
    /// <para>把工作流模板包文件导入模板库，并刷新工具箱条目。</para>
    /// </summary>
    /// <param name="path">Package file path to import. <para>要导入的包文件路径。</para></param>
    /// <param name="cancellationToken">Token cancelling the import. <para>取消导入的令牌。</para></param>
    /// <returns>The registration describing the imported template. <para>描述已导入模板的注册信息。</para></returns>
    /// <exception cref="InvalidDataException">The installed package is unavailable or is not a workflow template.
    /// <para>已安装的包不可用或不是工作流模板。</para></exception>
    public async Task<VisualPluginRegistration> ImportTemplateToLibraryAsync(string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var manager = _visualPluginManager ??= VisualPluginManager.Instance;
        var registration = await manager.InstallAsync(path, cancellationToken).ConfigureAwait(true);
        if (!registration.IsTemplate)
        {
            throw new InvalidDataException("Only workflow-template packages can be imported into the workflow template list.");
        }
        if (!registration.IsAvailable)
        {
            throw new InvalidDataException(registration.ErrorText);
        }
        RefreshWorkflowTemplates();
        AreWorkflowTemplatesExpanded = true;
        return registration;
    }

    private void OnWorkflowPluginLibraryChanged(object? sender, EventArgs e)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            RefreshWorkflowTemplates();
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(RefreshWorkflowTemplates);
        }
    }

    private void RefreshWorkflowTemplates()
    {
        if (_workflowTemplates is null)
        {
            return;
        }

        _workflowTemplates.Clear();
        if (_workflowTemplateManager is null)
        {
            return;
        }
        foreach (var registration in _workflowTemplateManager.Registrations.Where(item =>
                     item.IsTemplate && item.IsAvailable))
        {
            var package = registration.Package;
            _workflowTemplates.Add(CreateWorkflowTemplateItem(registration.Name, registration.Description,
                registration.Version, () => package));
        }
    }

    private WorkflowTemplateItem CreateWorkflowTemplateItem(string name, string summary, string version,
        Func<VisualPluginPackage> packageFactory)
    {
        return new WorkflowTemplateItem(name, summary, new RelayCommand(() =>
        {
            if (Nodes.Any(node => node is Workflow.Nodes.StartNodeViewModel))
            {
                ExecutionStatus = LanguageService.Instance.GetString("Node_Safety_TemplateEntry");
                IsExecutionLogExpanded = true;
                AppendExecutionLog(ExecutionStatus);
                return;
            }
            try
            {
                ImportTemplate(packageFactory());
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                ExecutionStatus = LanguageService.Instance.GetString("Node_OperationFailed", ex.Message);
            }
        }), version);
    }

    private void DisposeWorkflowTemplates()
    {
        if (_workflowTemplateManager is not null)
        {
            _workflowTemplateManager.Changed -= OnWorkflowPluginLibraryChanged;
            _workflowTemplateManager = null;
        }
    }
}