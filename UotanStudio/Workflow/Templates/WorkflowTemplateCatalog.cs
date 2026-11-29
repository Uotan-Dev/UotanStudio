using Avalonia;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Templates;

/// <summary>
/// Builds importable visual-plugin packages from the built-in <see cref="WorkflowTemplate"/> entries. Each template
/// maps to an ordered list of registered node type keys; a key missing from the current node catalog is skipped so a
/// trimmed or plugin-reduced host still creates a usable package.
/// <para>由内置 <see cref="WorkflowTemplate"/> 条目构建可导入的可视化插件包。每个模板映射到一组有序的已注册节点类型键；
/// 当前节点目录中缺失的键会被跳过，使精简或插件裁剪后的宿主仍能创建可用的包。</para>
/// </summary>
public static class WorkflowTemplateCatalog
{
    private const double HorizontalSpacing = 320;

    private const string CompletedPortTitle = "Completed";

    private const string FlowPortTitle = "Flow";

    private static readonly IReadOnlyList<string> KeysList = Array.AsReadOnly(
        [.. WorkflowTemplates.All.Select(template => template.Key)]);

    private static readonly IReadOnlyDictionary<string, string[]> TypeKeysByTemplate =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["image-repack"] =
            [
                "Resource.Project.Image",
                "Firmware.Container.Unpack",
                "Firmware.Container.Pack",
                "File.Artifact.Publish"
            ],
            ["boot-cmdline"] =
            [
                "Resource.Project.Image",
                "Firmware.Container.Unpack",
                "Boot.CommandLine.Edit",
                "Firmware.Container.Pack",
                "Validation.Signature.Verify",
                "File.Artifact.Publish"
            ],
            ["config-edit"] =
            [
                "Resource.Project.Image",
                "Firmware.Container.Unpack",
                "Config.Edit",
                "Firmware.Container.Pack",
                "Validation.Data.Hash",
                "File.Artifact.Publish"
            ],
            ["partition-backup"] =
            [
                "Device.Target.Select",
                "Device.Partition.Read",
                "Validation.Data.Hash",
                "File.Artifact.Publish"
            ],
            ["safe-flash"] =
            [
                "Device.Target.Select",
                "Device.Table.Read",
                "Validation.Data.Hash",
                "Device.Partition.Flash",
                "Device.Power.Reboot"
            ],
            ["ota-extract"] =
            [
                "Network.File.Download",
                "Validation.Data.Hash",
                "Firmware.Container.Unpack",
                "File.Artifact.Publish"
            ],
            ["wizard-boot-patch"] =
            [
                "UI.Form.Create",
                "UI.Field.Create",
                "UI.Dialog",
                "Resource.Project.Image",
                "Firmware.Container.Unpack",
                "Config.Edit",
                "Firmware.Container.Pack",
                "Validation.Signature.Verify",
                "UI.Result.Read"
            ]
        };

    /// <summary>
    /// Gets the seven built-in template keys in catalog order; the returned list cannot be modified.
    /// <para>按目录顺序取得七个内置模板键；返回的列表不可修改。</para>
    /// </summary>
    /// <value>A read-only list of template keys. <para>模板键的只读列表。</para></value>
    public static IReadOnlyList<string> Keys => KeysList;

    /// <summary>
    /// Creates a workflow-template package for one built-in key. Registers all node factories first, instantiates the
    /// template's type keys in order at horizontally increasing positions, and connects adjacent nodes only when the
    /// upstream node exposes a <c>Completed</c> flow output and the downstream node a <c>Flow</c> flow input.
    /// <para>按内置键创建工作流模板包。先注册全部节点工厂，再按模板的类型键顺序在水平递增的位置创建节点；仅当上游节点有
    /// <c>Completed</c> 流输出且下游节点有 <c>Flow</c> 流输入时才连接相邻节点。</para>
    /// </summary>
    /// <param name="templateKey">Exact, case-sensitive template key. <para>区分大小写的模板键。</para></param>
    /// <returns>A validated <see cref="VisualPluginKind.WorkflowTemplate"/> package whose description is the template summary.
    /// <para>校验通过的工作流模板包，其说明取自模板摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="templateKey"/> is null, empty or not a built-in template key.
    /// <para><paramref name="templateKey"/> 为 null、空字符串或不是内置模板键。</para></exception>
    public static VisualPluginPackage CreatePackage(string templateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        if (!WorkflowTemplates.TryGet(templateKey, out var template) || template is null
            || !TypeKeysByTemplate.TryGetValue(templateKey, out var typeKeys))
        {
            throw new ArgumentException($"Unknown workflow template key '{templateKey}'.", nameof(templateKey));
        }

        NodeFactoryRegistrar.RegisterAll();
        var factories = new Dictionary<string, Func<FlowNodeViewModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in NodeFactoryRegistrar.Descriptors)
        {
            factories.TryAdd(descriptor.TypeKey, descriptor.Factory);
        }

        List<FlowNodeViewModel> nodes = [];
        List<NodeConnectionViewModel> connections = [];
        foreach (var typeKey in typeKeys)
        {
            if (!factories.TryGetValue(typeKey, out var factory))
            {
                continue;
            }

            var node = factory();
            node.Location = new Point(nodes.Count * HorizontalSpacing, 0);
            if (nodes.Count > 0)
            {
                var previous = nodes[^1];
                var source = previous.Output.FirstOrDefault(port => string.Equals(port.Title, CompletedPortTitle, StringComparison.Ordinal)
                    && port.PortType == NodePortType.Flow);
                var target = node.Input.FirstOrDefault(port => string.Equals(port.Title, FlowPortTitle, StringComparison.Ordinal)
                    && port.PortType == NodePortType.Flow);
                if (source is not null && target is not null)
                {
                    connections.Add(new NodeConnectionViewModel(source, target));
                }
            }

            nodes.Add(node);
        }

        var package = VisualPluginPackageBuilder.Create(template.Name, template.Key,
            VisualPluginKind.WorkflowTemplate, nodes, connections, "UotanStudio");
        package.Manifest.Description = template.Summary;
        return package;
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