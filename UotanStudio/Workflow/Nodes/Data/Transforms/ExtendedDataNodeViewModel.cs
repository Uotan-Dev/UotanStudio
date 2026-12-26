using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Extended data processing node view model, providing concat, slice, encrypt, compress, and byte-order conversion capabilities.
/// <para>扩展数据处理节点视图模型，提供拼接、切片、加密、压缩与字节序转换功能。</para>
/// </summary>
public partial class ExtendedDataNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates an extended data processing node with the specified title.
    /// <para>创建具有指定标题的扩展数据处理节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public ExtendedDataNodeViewModel(string title) : base(title, NodeCategory.Data)
    {
    }

    /// <summary>
    /// Dispatches extended data-processing logic by the node type key (TypeKey): Data.Bytes.Concat concatenates, Data.Bytes.Slice extracts
    /// a range, Data.Cipher.Encrypt encrypts, Data.Compression.Compress compresses, and Data.Bytes.Swap converts byte order.
    /// <para>按节点类型键（TypeKey）分发对应的扩展数据处理逻辑：Data.Bytes.Concat 拼接、Data.Bytes.Slice 切片、Data.Cipher.Encrypt 加密、
    /// Data.Compression.Compress 压缩、Data.Bytes.Swap 字节序转换。</para>
    /// </summary>
    /// <param name="context">
    /// The execution context.
    /// <para>执行上下文。</para>
    /// </param>
    /// <returns>
    /// A task representing the asynchronous execution.
    /// <para>表示异步执行的任务。</para>
    /// </returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        switch (TypeKey)
        {
            case "Data.Bytes.Concat":
                ExecuteConcat(context);
                break;
            case "Data.Bytes.Slice":
                ExecuteSlice(context);
                break;
            case "Data.Cipher.Encrypt":
                ExecuteEncrypt(context);
                break;
            case "Data.Compression.Compress":
                ExecuteCompress(context);
                break;
            case "Data.Bytes.Swap":
                ExecuteByteSwap(context);
                break;
            default:
                return base.ExecuteAsync(context);
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}