using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Workflow.Templates;
using WorkflowTemplateData = UotanStudio.Workflow.Templates.WorkflowTemplates;

namespace UotanStudio.ViewModels.Nodes;

/// <summary>
/// A built-in workflow template offered as a one-click import action in the node editor toolbox.
/// <para>节点编辑器工具箱中提供的一键导入内置工作流模板条目。</para>
/// </summary>
public sealed class WorkflowTemplateItem
{
    /// <summary>
    /// Gets the display name supplied by the workflow template catalog.
    /// <para>获取工作流模板目录提供的显示名称。</para>
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the one-sentence description supplied by the workflow template catalog.
    /// <para>获取工作流模板目录提供的一句话说明。</para>
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// Gets the command that imports the corresponding template into the current canvas.
    /// <para>获取把对应模板导入当前画布的命令。</para>
    /// </summary>
    public IRelayCommand CreateCommand { get; }

    /// <summary>
    /// Creates a toolbox entry from the catalog's display text and import action.
    /// <para>根据目录提供的显示文本与导入动作创建工具箱条目。</para>
    /// </summary>
    /// <param name="name">Template display name. <para>模板显示名称。</para></param>
    /// <param name="summary">Template description. <para>模板说明。</para></param>
    /// <param name="createCommand">Command run when the entry is activated. <para>条目被激活时执行的命令。</para></param>
    public WorkflowTemplateItem(string name, string summary, IRelayCommand createCommand)
    {
        Name = name;
        Summary = summary;
        CreateCommand = createCommand;
    }
}

public partial class NodeEditorViewModel
{
    private ObservableCollection<WorkflowTemplateItem>? _workflowTemplates;

    /// <summary>
    /// Gets the built-in workflow templates shown in the toolbox. The collection is filled on first read so the entry
    /// stays available without changing the main constructor.
    /// <para>获取工具箱中显示的内置工作流模板。集合在首次读取时填充，因此无需改动主构造函数即可提供入口。</para>
    /// </summary>
    public ObservableCollection<WorkflowTemplateItem> WorkflowTemplates
    {
        get
        {
            if (_workflowTemplates is null)
            {
                _workflowTemplates = [];
                InitializeWorkflowTemplates();
            }

            return _workflowTemplates;
        }
    }

    private void InitializeWorkflowTemplates()
    {
        foreach (var key in WorkflowTemplateCatalog.Keys)
        {
            if (!WorkflowTemplateData.TryGet(key, out var template) || template is null)
            {
                continue;
            }

            WorkflowTemplates.Add(new WorkflowTemplateItem(template.Name, template.Summary,
                new RelayCommand(() =>
                {
                    if (Nodes.Any(node => node is Workflow.Nodes.StartNodeViewModel))
                    {
                        ExecutionStatus = Services.LanguageService.Instance.GetString("Node_Safety_TemplateEntry");
                        IsExecutionLogExpanded = true;
                        AppendExecutionLog(ExecutionStatus);
                        return;
                    }
                    ImportTemplate(WorkflowTemplateCatalog.CreatePackage(key));
                })));
        }
    }
}