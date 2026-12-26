using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Runs an operation on an existing firmware image and reports failures to the workflow log.
/// <para>在现有固件镜像上执行操作，并将失败原因写入工作流日志。</para></summary>
public abstract class FirmwareNodeViewModel : FlowNodeViewModel
{
    private readonly string _operationKey;

    private protected FirmwareNodeViewModel(string title, string operationKey) : base(title, NodeCategory.Firmware)
    {
        _operationKey = operationKey;
        TypeKey = operationKey;
    }

    /// <inheritdoc/>
    public sealed override async Task ExecuteAsync(INodeExecutionContext context)
    {
        if (TypeKey != "Validation.Signature.Verify")
        {
            WorkflowEffects.RequireNonPreview(context);
        }
        try
        {
            if (TypeKey != _operationKey)
            {
                await base.ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            await ExecuteImageAsync(context).ConfigureAwait(false);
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

    private protected abstract Task ExecuteImageAsync(INodeExecutionContext context);

    internal static byte[] RequireByteValue(object? value, string title) => value switch
    {
        byte[] { Length: > 0 and <= NodeDataUtil.MaxInMemoryBytes } bytes => bytes,
        byte[] => throw new InvalidDataException($"{title} must be a nonempty byte value within the node size limit."),
        _ => throw new InvalidOperationException($"{title} requires direct bytes. File paths, artifacts and streams are not supported.")
    };
}