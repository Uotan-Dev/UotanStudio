using Avalonia;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Templates;

/// <summary>
/// Builds importable templates from registered nodes and validates every declared edge before export.
/// <para>由已注册节点构建可导入模板，导出前校验每条声明的连线。</para>
/// </summary>
public static class WorkflowTemplateCatalog
{
    private const double HorizontalSpacing = 240;

    private static readonly IReadOnlyList<string> KeysList = Array.AsReadOnly(
        [.. WorkflowTemplates.All.Select(template => template.Key)]);

    /// <summary>
    /// Gets the four built-in template keys in catalog order; the returned list cannot be modified.
    /// <para>按目录顺序取得四个内置模板键；返回的列表不可修改。</para>
    /// </summary>
    /// <value>A read-only list of template keys. <para>模板键的只读列表。</para></value>
    public static IReadOnlyList<string> Keys => KeysList;

    /// <summary>
    /// Creates a template with typed data bindings and explicit execution dependencies.
    /// <para>创建带有强类型数据绑定与显式执行依赖的模板。</para>
    /// </summary>
    /// <param name="templateKey">Exact, case-sensitive template key. <para>区分大小写的模板键。</para></param>
    /// <returns>A validated <see cref="VisualPluginKind.WorkflowTemplate"/> package whose description is the template summary.
    /// <para>校验通过的工作流模板包，其说明取自模板摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="templateKey"/> is null, empty or not a built-in template key.
    /// <para><paramref name="templateKey"/> 为 null、空字符串或不是内置模板键。</para></exception>
    public static VisualPluginPackage CreatePackage(string templateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        if (!WorkflowTemplates.TryGet(templateKey, out var template) || template is null)
        {
            throw new ArgumentException($"Unknown workflow template key '{templateKey}'.", nameof(templateKey));
        }

        NodeFactoryRegistrar.RegisterAll();
        var graph = new TemplateGraph();
        switch (templateKey)
        {
            case "image-repack":
                graph.BuildImageWorkflow(templateKey);
                break;
            default:
                throw new InvalidOperationException($"Missing workflow graph for template '{templateKey}'.");
        }

        var issues = WorkflowGraphValidation.Validate(graph.Nodes, graph.Connections, requireEntryExit: true);
        if (issues.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, issues.Select(issue => issue.DisplayText)));
        }
        var package = VisualPluginPackageBuilder.Create(template.Name, template.Key,
            VisualPluginKind.WorkflowTemplate, graph.Nodes, graph.Connections, "UotanStudio");
        package.Manifest.Description = template.Summary;
        return package;
    }

    private sealed class TemplateGraph
    {
        private readonly IReadOnlyDictionary<string, NodeDescriptor> _descriptors =
            NodeFactoryRegistrar.Descriptors.ToDictionary(descriptor => descriptor.TypeKey, StringComparer.Ordinal);

        internal List<FlowNodeViewModel> Nodes { get; } = [];
        internal List<NodeConnectionViewModel> Connections { get; } = [];

        private FlowNodeViewModel Add(string typeKey, Point? location = null)
        {
            var node = _descriptors[typeKey].Factory();
            node.Location = location ?? new Point(Nodes.Count == 0 ? 0 : Nodes[^1].Location.X + HorizontalSpacing, 0);
            Nodes.Add(node);
            return node;
        }

        private void Connect(FlowNodeViewModel source, string output, FlowNodeViewModel target, string input)
        {
            var from = source.Output.Single(port => port.Title == output);
            var to = target.Input.Single(port => port.Title == input);
            Connections.Add(new NodeConnectionViewModel(from, to));
        }

        private void Then(FlowNodeViewModel source, FlowNodeViewModel target)
            => Connect(source, "Completed", target, "Flow");

        private static void Configure(FlowNodeViewModel node, string title, object? value)
            => node.Input.Single(port => port.Title == title).InitialValue = value;

        private FlowNodeViewModel OpenFile(FlowNodeViewModel source, string output)
        {
            var file = Add(FileObjectNodeViewModel.FileObjectTypeKey);
            Connect(source, output, file, "Path");
            return file;
        }

        private FlowNodeViewModel Hash(FlowNodeViewModel file)
        {
            var hash = Add("Validation.Data.Hash");
            Connect(file, "Artifact", hash, "Data");
            return hash;
        }

        private void Finish(FlowNodeViewModel previous) => Then(previous, Add(EndNodeViewModel.EndTypeKey));

        internal void BuildImageWorkflow(string key)
        {
            var start = Add(StartNodeViewModel.StartTypeKey);
            var image = Add("Resource.Project.Image", new Point(start.Location.X, 140));
            var open = Add("Container.Open");
            Connect(image, "Path", open, "Source");
            Then(start, open);
            var close = Add("Container.Close", new Point(open.Location.X + 320, open.Location.Y));
            Connect(open, "Output Dir", close, "Input Dir");
            Then(open, close);
            Finish(close);
        }

        private FlowNodeViewModel AddWizard(FlowNodeViewModel start)
        {
            var field = Add("UI.Field.Create");
            Configure(field, "Required", true);
            Configure(field, "Label", Services.LanguageService.Instance.GetString("Node_Safety_BootValue"));
            var form = Add("UI.Form.Create");
            var dialog = Add("UI.Dialog");
            Then(start, dialog);
            var result = Add("UI.Result.Read");
            Configure(result, "Field ID", field.Input.Single(port => port.Title == "Field ID").InitialValue);
            Connect(field, "Component", form, "Content");
            Connect(form, "Form", dialog, "Form");
            Connect(dialog, "Submitted", result, "Flow");
            Connect(dialog, "Cancelled", Add(EndNodeViewModel.EndTypeKey), "Flow");
            Connect(dialog, "TimedOut", Add(EndNodeViewModel.EndTypeKey), "Flow");
            Connect(dialog, "Values", result, "Values");
            return result;
        }
    }

    /// <summary>
    /// Attempts to create a workflow-template package without throwing; any failure is reported through
    /// <paramref name="error"/>.
    /// <para>尝试创建工作流模板包且不抛出异常；任何失败都经 <paramref name="error"/> 报告。</para>
    /// </summary>
    /// <param name="templateKey">Exact, case-sensitive template key. <para>区分大小写的模板键。</para></param>
    /// <param name="package">The created package on success, otherwise <see langword="null"/>.
    /// <para>成功时返回创建的包，否则为 <see langword="null"/>。</para></param>
    /// <param name="error">The failure message on failure, otherwise <see langword="null"/>.
    /// <para>失败时的错误信息，否则为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the package was created; otherwise <see langword="false"/>.
    /// <para>包创建成功时为 <see langword="true"/>，否则为 <see langword="false"/>。</para></returns>
    public static bool TryCreatePackage(string templateKey, out VisualPluginPackage? package, out string? error)
    {
        try
        {
            package = CreatePackage(templateKey);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            package = null;
            error = exception.Message;
            return false;
        }
    }
}