namespace UotanStudio.Mcp.Tools;

/// <summary>
/// One UI reaction an MCP action asks the desktop to perform.
/// <para>MCP 动作请求桌面执行的一次界面响应。</para>
/// </summary>
/// <param name="Kind">Reaction kind: <c>open-document</c>, <c>navigate</c>, <c>notify</c> or <c>progress</c>.
/// <para>响应类型：<c>open-document</c>、<c>navigate</c>、<c>notify</c> 或 <c>progress</c>。</para></param>
/// <param name="Target">Sandbox-resolved path, panel name or notification title, depending on <paramref name="Kind"/>.
/// <para>按 <paramref name="Kind"/> 取沙箱内路径、面板名或通知标题。</para></param>
/// <param name="Detail">Optional secondary text, such as an activity description.
/// <para>可选的补充文本，例如活动描述。</para></param>
public sealed record McpUiRequest(string Kind, string? Target, string? Detail);

/// <summary>
/// Turns an MCP action into a visible reaction in the desktop shell, so a tool call that changes state
/// is reflected by the panel or document that owns that state instead of happening invisibly.
/// <para>把 MCP 动作转为桌面外壳中的可见响应，使改变状态的工具调用由持有该状态的面板或文档体现，
/// 而不是在不可见的情况下发生。</para>
/// The desktop host supplies an implementation marshalling to the UI thread; a headless host supplies
/// none, and requests are then dropped without changing any result.
/// <para>桌面宿主提供编组到 UI 线程的实现；无头宿主不提供，此时请求被丢弃且不改变任何结果。</para>
/// </summary>
public interface IMcpUiBridge
{
    /// <summary>
    /// Reports one reaction. Implementations must not throw and must not block the calling tool.
    /// <para>上报一次界面响应。实现不得抛出异常，也不得阻塞调用中的工具。</para>
    /// </summary>
    /// <param name="request">The reaction to perform. <para>要执行的响应。</para></param>
    void Notify(McpUiRequest request);
}