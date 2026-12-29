using ModelContextProtocol.Protocol;

namespace UotanStudio.Mcp.Tools;

internal static class ToolGuard
{
    /// <summary>
    /// Runs one tool body, mapping its envelope and any failure into a protocol result.
    /// <para>执行单个工具主体，把其结果信封与任何失败映射为协议结果。</para>
    /// </summary>
    /// <param name="body">Tool implementation receiving the request's cancellation token.
    /// <para>接收本次请求取消令牌的工具实现。</para></param>
    /// <param name="cancellationToken">Token bound by the MCP server from the in-flight request; cancelling it
    /// surfaces as a cancellation result rather than a failure.
    /// <para>由 MCP 服务器从进行中的请求绑定的令牌；取消后表现为取消结果而非失败。</para></param>
    /// <returns>The protocol result carrying the text envelope, the error flag, and structured data.
    /// <para>携带文本信封、错误标志与结构化数据的协议结果。</para></returns>
    internal static async Task<CallToolResult> RunAsync(
        Func<CancellationToken, Task<ToolResult>> body,
        CancellationToken cancellationToken)
    {
        ToolResult result;
        try
        {
            result = await body(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new ToolResult(false, "The operation was canceled by the client.");
        }
        catch (Exception ex)
        {
            result = ToolResult.FromException(ex);
        }

        return result.ToResult();
    }
}