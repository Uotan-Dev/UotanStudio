using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Data processing node view model, providing file reading, format conversion, checksum, and comparison capabilities.
/// <para>数据处理节点视图模型，提供文件读取、格式转换、校验和与比较功能。</para>
/// </summary>
public partial class DataNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a data processing node with the specified title.
    /// <para>创建具有指定标题的数据处理节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public DataNodeViewModel(string title) : base(title, NodeCategory.Data)
    {
    }

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        switch (TypeKey)
        {
            case "File.Binary.Read":
                ExecuteReadFile(context);
                break;
            case "Data.Value.Encode":
                ExecuteEncode(context);
                break;
            case "Data.Value.Convert":
                ExecuteConvert(context);
                break;
            case "Validation.Data.Hash":
                await ExecuteChecksumAsync(context).ConfigureAwait(false);
                break;
            case "Data.Value.Compare":
                await ExecuteCompareAsync(context).ConfigureAwait(false);
                break;
            default:
                await base.ExecuteAsync(context).ConfigureAwait(false);
                return;
        }

        token.ThrowIfCancellationRequested();
    }
}