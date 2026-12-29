using UotanStudio.Mcp.Tools;

namespace UotanStudio.Mcp;

internal sealed class DelegateMcpToolCallAudit(Action<string, bool> write) : IMcpToolCallAudit
{
    private readonly Action<string, bool> _write = write;

    /// <inheritdoc/>
    public void RecordToolCall(McpToolCallRecord record)
    {
        try
        {
            var response = record.ResponseTruncated ? record.Response + " …[truncated]" : record.Response;
            _write(
                $"{record.ToolName} request={record.Arguments} response={response} "
                + $"-> {(record.Success ? "ok" : "failed")} in {record.Duration.TotalMilliseconds:F0} ms: {record.Summary}",
                record.Success);
        }
        catch (Exception)
        {
        }
    }
}