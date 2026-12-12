using UotanStudio.Mcp.Tools;

namespace UotanStudio.Mcp;

/// <summary>
/// The audit sink a server uses when its host injects none, so tool traffic is traced by default
/// instead of being silently unobserved.
/// <para>宿主未注入时服务器使用的审计接收端，使工具流量默认被追踪，而不是静默不被观察。</para>
/// It writes one line per call through the supplied writer; a transport built with an explicit sink
/// still replaces it. Implementations never throw, because a logging failure must not change a result.
/// <para>它经给定写入器为每次调用写一行；显式传入接收端的传输仍会替换它。实现绝不抛出，因为记录失败
/// 不得改变调用结果。</para>
/// </summary>
/// <param name="write">Receives one formatted line per call. <para>每次调用接收一行文本。</para></param>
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