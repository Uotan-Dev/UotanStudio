namespace UotanStudio.Mcp.Tools;

internal static class McpUiReactions
{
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

        }
    }
}