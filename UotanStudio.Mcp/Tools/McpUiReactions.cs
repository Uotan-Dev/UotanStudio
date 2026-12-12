namespace UotanStudio.Mcp.Tools;

/// <summary>
/// Emits the UI reactions an MCP action asks the desktop shell to perform, so a tool call that changes
/// state is reflected by the panel or document that owns that state instead of happening invisibly.
/// <para>发射 MCP 动作请求桌面外壳执行的界面响应，使改变状态的工具调用由持有该状态的面板或文档体现，
/// 而不是在不可见的情况下发生。</para>
/// A reaction is an observation, never part of the result: a headless host supplies no bridge, and a
/// bridge that still fails is ignored, so no reaction can change a tool result or block the calling tool.
/// <para>响应只是观察，绝不参与结果：无头宿主不提供桥，桥本身若仍失败也会被忽略，因此任何响应都无法改变
/// 工具结果，也不会阻塞调用中的工具。</para>
/// </summary>
internal static class McpUiReactions
{
    /// <summary>The workspace panel key that owns project state. <para>持有项目状态的工作区面板键。</para></summary>
    internal const string ProjectExplorerPanel = "ProjectExplorer";

    private const string NavigateKind = "navigate";
    private const string NotifyKind = "notify";
    private const string OpenDocumentKind = "open-document";
    private const string ProgressKind = "progress";

    /// <summary>
    /// Brings the project explorer to the front, because that panel owns the project state the action changed.
    /// <para>把项目资源管理器切到前台，因为该面板持有动作改变的项目状态。</para>
    /// </summary>
    /// <param name="context">Host context carrying the optional UI bridge. <para>携带可选界面桥的宿主上下文。</para></param>
    /// <param name="action">The MCP action that changed the project. <para>改变项目的 MCP 动作。</para></param>
    internal static void Reveal(PluginToolContext context, string action) =>
        Emit(context, NavigateKind, ProjectExplorerPanel, action);

    /// <summary>
    /// Reports a finished action as a notification whose title is the action name.
    /// <para>把已完成的动作上报为通知，标题即动作名。</para>
    /// </summary>
    /// <param name="context">Host context carrying the optional UI bridge. <para>携带可选界面桥的宿主上下文。</para></param>
    /// <param name="action">The MCP action name, used as the notification title. <para>MCP 动作名，用作通知标题。</para></param>
    /// <param name="detail">Optional secondary text, such as the result summary. <para>可选的补充文本，例如结果摘要。</para></param>
    internal static void Notify(PluginToolContext context, string action, string? detail = null) =>
        Emit(context, NotifyKind, action, detail);

    /// <summary>
    /// Asks the shell to reveal a document the action produced; <paramref name="path"/> is already resolved
    /// inside the sandbox.
    /// <para>请求外壳展示动作产生的文档；<paramref name="path"/> 已解析到沙箱内。</para>
    /// </summary>
    /// <param name="context">Host context carrying the optional UI bridge. <para>携带可选界面桥的宿主上下文。</para></param>
    /// <param name="action">The MCP action that produced the document. <para>产生该文档的 MCP 动作。</para></param>
    /// <param name="path">Absolute path of the produced document. <para>所产生文档的绝对路径。</para></param>
    internal static void OpenDocument(PluginToolContext context, string action, string path) =>
        Emit(context, OpenDocumentKind, path, action);

    /// <summary>
    /// Reports the in-flight stage of a long action. <para>上报长耗时动作正在进行的阶段。</para>
    /// </summary>
    /// <param name="context">Host context carrying the optional UI bridge. <para>携带可选界面桥的宿主上下文。</para></param>
    /// <param name="action">The MCP action being run. <para>正在运行的 MCP 动作。</para></param>
    /// <param name="detail">Optional stage text. <para>可选的阶段文本。</para></param>
    internal static void Progress(PluginToolContext context, string action, string? detail = null) =>
        Emit(context, ProgressKind, action, detail);

    private static void Emit(PluginToolContext context, string kind, string? target, string? detail)
    {
        if (context.Ui is not { } ui)
        {
            return;
        }

        try
        {
            ui.Notify(new McpUiRequest(kind, target, detail));
        }
        catch (Exception)
        {
            // A reaction is an observation: a failing bridge must never change the tool result.
        }
    }
}