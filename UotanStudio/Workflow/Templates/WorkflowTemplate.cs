namespace UotanStudio.Workflow.Templates;

/// <summary>
/// Immutable description of a reusable node-flow template: a stable key, display text, category, ordered node steps
/// and their risk notes. This is pure data, so hosts, tests and tools can read it without any UI, file or resource
/// dependency.
/// <para>可复用节点流模板的不可变描述：稳定键、显示文本、分类、有序节点步骤及对应风险提示。这是纯数据，宿主、测试与工具无需依赖 UI、
/// 文件或资源即可读取。</para>
/// </summary>
/// <param name="Key">Stable lookup identifier, kept in lowercase kebab-case. <para>用于查找的稳定标识，保持小写短横线格式。</para></param>
/// <param name="Name">Short display name. <para>简短显示名称。</para></param>
/// <param name="Summary">One-sentence description of the flow's result. <para>一句话描述该流程的产物。</para></param>
/// <param name="Category">Grouping label shown when templates are listed. <para>模板列表中显示的分组标签。</para></param>
/// <param name="Steps">Ordered node steps, each an intuitive Chinese short phrase. <para>有序节点步骤，每步为直观中文短句。</para></param>
/// <param name="RiskNotes">Risks the user must acknowledge before running the flow. <para>运行流程前用户必须知悉的风险提示。</para></param>
public sealed record WorkflowTemplate(
    string Key,
    string Name,
    string Summary,
    string Category,
    IReadOnlyList<string> Steps,
    IReadOnlyList<string> RiskNotes);