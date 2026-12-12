using UotanStudio.Mcp.Tools;

namespace UotanStudio.Services.Mcp;

/// <summary>
/// Writes every MCP tool call served inside this process into the unified log, carrying the incoming
/// request payload and the outgoing response payload as structured fields so the log window, exports and
/// the session file show the same trace.
/// <para>把本进程内处理的每次 MCP 工具调用写入统一日志，把入报文与出报文作为结构化字段携带，
/// 使日志窗口、导出与会话文件展示同一份追踪。</para>
/// Failures are raised one level above successes so a refused or faulted call stands out while read-only
/// traffic stays readable. Payloads are recorded verbatim, including pairing passwords and key paths a
/// client passes in; anything that can read the global log can read those values.
/// <para>失败级别高于成功，使被拒绝或出错的调用一眼可见，只读流量仍保持可读。负载按原样记录，
/// 包含客户端传入的配对密码与密钥路径；能读取全局日志者即能读到这些值。</para>
/// </summary>
public sealed class McpToolCallLog : IMcpToolCallAudit
{
    /// <summary>
    /// The shared instance; the log service is a process singleton, so one sink serves every transport.
    /// <para>共享实例；统一日志服务是进程单例，一个接收端即可服务各传输。</para>
    /// </summary>
    /// <value>The instance wired into the companion stdio server and the embedded HTTP listener.
    /// <para>装配到伴随式 stdio 服务器与内嵌 HTTP 监听的实例。</para></value>
    public static McpToolCallLog Instance { get; } = new();

    private const string Source = "McpTool";

    /// <summary>Largest response body echoed into the log, mirroring the server's own recording limit.
    /// <para>回显到日志的响应正文上限，与服务器自身的记录上限一致。</para></summary>
    private const int ResponseLimitBytes = 8 * 1024;

    private McpToolCallLog()
    {
    }

    /// <summary>
    /// Appends one tool call to the unified log, at warning level when the tool reported failure; the
    /// request and response payloads travel as structured fields rather than being concatenated into prose.
    /// <para>向统一日志追加一条工具调用，工具报告失败时使用警告级别；入报文与出报文以结构化字段传递，
    /// 而不是拼进正文。</para>
    /// </summary>
    /// <param name="record">The observed call, whose payloads are logged verbatim.
    /// <para>被观察到的调用，其负载按原样写入日志。</para></param>
    public void RecordToolCall(McpToolCallRecord record)
    {
        try
        {
            var response = record.ResponseTruncated
                ? record.Response + " ...truncated at " + ResponseLimitBytes + " bytes"
                : record.Response;
            var fields = new[]
            {
                new LogField("tool", record.ToolName),
                new LogField("request", record.Arguments),
                new LogField("response", response),
                new LogField("duration_ms", record.Duration.TotalMilliseconds.ToString("F0")),
            };

            var message = record.Success
                ? record.ToolName + " ok: " + record.Summary
                : record.ToolName + " failed: " + record.Summary;
            LogService.Instance.Write(
                record.Success ? LogLevel.Info : LogLevel.Warn,
                Source,
                message,
                "mcp",
                fields);
        }
        catch (Exception)
        {
        }
    }
}