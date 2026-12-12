using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Firmware operation node view model, providing container unpack, repack, signature verification and boot command-line editing.
/// <para>固件操作节点视图模型，提供容器解包、回打包、签名校验与 boot 命令行编辑功能。</para>
/// </summary>
public partial class FirmwareNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a firmware operation node with the specified title.
    /// <para>创建具有指定标题的固件操作节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public FirmwareNodeViewModel(string title) : base(title, NodeCategory.Firmware)
    {
    }

    /// <summary>Dispatches firmware logic by the node type key (TypeKey): Boot.CommandLine.Edit rewrites a boot header command line and Validation.Signature.Verify verifies an AVB signature; container unpacking and repacking live on the consolidated Container nodes.
    /// <para>按节点类型键（TypeKey）分发对应的固件逻辑：Boot.CommandLine.Edit 改写 boot 头部命令行，Validation.Signature.Verify 校验 AVB 签名；容器解包与回打包由收敛后的 Container 节点承担。</para></summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution.<para>表示异步执行的任务。</para></returns>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        try
        {
            switch (TypeKey)
            {
                case "Boot.CommandLine.Edit":
                    await ExecuteCmdlineEditAsync(context).ConfigureAwait(false);
                    break;
                case "Validation.Signature.Verify":
                    await ExecuteVerifyAsync(context).ConfigureAwait(false);
                    break;
                default:
                    await base.ExecuteAsync(context).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            context.Log.Write(LogLevel.Error, Title, $"Firmware node failed: {ex.Message}  固件节点执行失败。");
            throw;
        }
    }

    private static string? PathText(object? value) => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
}