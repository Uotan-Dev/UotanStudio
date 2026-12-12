using System.Globalization;

using Avalonia;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Behaviour-preserving dispatch base for the consolidated data nodes. A merged node builds its ports from
/// <see cref="DataNodePorts"/> and, when executed, runs the original node that owned the selected operation: the
/// delegate reads the same input titles and writes the same output titles, so the merged node exposes historical
/// behaviour behind one type key instead of re-implementing it.
/// <para>收敛后数据节点的行为保持型分派基类。合并节点从 <see cref="DataNodePorts"/> 构建端口，执行时运行原本拥有该操作的节点：
/// 被委托节点读取同样的输入标题、写出同样的输出标题，因此合并节点在一个类型键之后保留既有行为，而不是重新实现它。</para>
/// </summary>
public abstract class ConsolidatedDataNodeViewModel : FlowNodeViewModel
{
    /// <summary>Creates a consolidated data node with the given title and type key.
    /// <para>创建具有给定标题与类型键的收敛数据节点。</para></summary>
    /// <param name="title">Fallback display title.<para>回退显示标题。</para></param>
    /// <param name="typeKey">Stable consolidated type key.<para>稳定的收敛类型键。</para></param>
    protected ConsolidatedDataNodeViewModel(string title, string typeKey) : base(title, NodeCategory.Data)
    {
        TypeKey = typeKey;
        Location = new Point(100, 100);
    }

    /// <summary>Runs the delegate node once and copies its outputs onto this node.
    /// <para>运行一次被委托节点并把它的输出复制到本节点。</para></summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <param name="delegateNode">The original node owning the selected operation.<para>拥有所选操作的原始节点。</para></param>
    /// <returns>A task representing the delegated execution.<para>表示委托执行的任务。</para></returns>
    protected async Task RunDelegateAsync(INodeExecutionContext context, FlowNodeViewModel delegateNode)
    {
        foreach (var target in delegateNode.Input)
        {
            if (Input.FirstOrDefault(port => port.Title == target.Title) is { } source)
            {
                var value = ReadInput(source.Title);
                target.InitialValue = value ?? target.InitialValue;
                target.Data = value;
            }
        }
        await delegateNode.ExecuteAsync(context).ConfigureAwait(false);
        foreach (var produced in delegateNode.Output)
        {
            if (Output.Any(port => port.Title == produced.Title))
            {
                WriteOutput(produced.Title, produced.Data);
            }
        }
    }

    /// <summary>Reads a text input trimmed for selector dispatch.<para>读取用于选择器分派的文本输入。</para></summary>
    /// <param name="title">Port title.<para>端口标题。</para></param>
    /// <param name="fallback">Value used when the input is blank.<para>输入为空白时使用的取值。</para></param>
    /// <returns>The trimmed selector value.<para>去除首尾空白的选择器取值。</para></returns>
    protected string Selector(string title, string fallback)
    {
        var text = Convert.ToString(ReadInput(title), CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
    }

    /// <summary>Clears every output so a run never reports a stale value from another operation.
    /// <para>清空全部输出，使一次运行不会报告来自其他操作的陈旧取值。</para></summary>
    protected void ClearOutputs()
    {
        foreach (var port in Output)
        {
            port.Data = port.PortType == NodePortType.Flow ? false : null;
        }
    }
}