using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Output node view model, providing result saving capabilities.
/// <para>输出节点视图模型，提供结果保存功能。</para>
/// </summary>
public partial class OutputNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates an output node with the specified title.
    /// <para>创建具有指定标题的输出节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public OutputNodeViewModel(string title) : base(title, NodeCategory.Output)
    {
    }

    /// <summary>Dispatches the output logic by the node type key (TypeKey): File.Artifact.Publish writes a file.
    /// <para>按节点类型键（TypeKey）分发对应的输出逻辑：File.Artifact.Publish 保存文件。</para></summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution.<para>表示异步执行的任务。</para></returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        return TypeKey == "File.Artifact.Publish"
            ? ExecuteSaveAsync(context)
            : base.ExecuteAsync(context);
    }
}