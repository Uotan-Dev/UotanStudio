using Avalonia.Threading;
using UotanStudio.Composition;
using UotanStudio.Mcp.Tools;
using UotanStudio.Services.Workspace;
using UotanStudio.ViewModels.Workspace;

namespace UotanStudio.Services.Ui.Mcp;

/// <summary>
/// Reflects MCP tool calls in the desktop shell, so a call that changes state is visible in the panel or
/// document that owns that state instead of happening invisibly.
/// <para>把 MCP 工具调用反映到桌面外壳，使改变状态的调用由持有该状态的面板或文档体现，而不是在不可见的情况下发生。</para>
/// Every reaction is marshalled to the UI thread with <see cref="Dispatcher.UIThread.Post(Action)"/> and never
/// blocks the calling tool; a reaction that cannot be delivered is logged and ignored, because a UI hiccup must
/// never change a tool result.
/// <para>每个响应都经 <see cref="Dispatcher.UIThread.Post(Action)"/> 编组到 UI 线程，绝不阻塞调用中的工具；
/// 无法投递的响应只记日志并忽略，因为界面抖动绝不得改变工具结果。</para>
/// </summary>
public sealed class DesktopMcpUiBridge : IMcpUiBridge
{
    /// <summary>
    /// Builds the bridge over the shell services this process already owns.
    /// <para>基于本进程已持有的外壳服务构建该桥。</para>
    /// </summary>
    public DesktopMcpUiBridge()
    {
    }

    /// <summary>
    /// Reports one reaction, marshalling it onto the UI thread.
    /// <para>上报一次响应，并把它编组到 UI 线程。</para>
    /// </summary>
    /// <param name="request">The reaction to perform. <para>要执行的响应。</para></param>
    public void Notify(McpUiRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            Dispatcher.UIThread.Post(() => Apply(request));
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "McpUi",
                "Dropping an MCP UI reaction: " + ex.Message);
        }
    }

    private static void Apply(McpUiRequest request)
    {
        try
        {
            var detail = string.IsNullOrEmpty(request.Detail)
                ? string.Empty
                : " (" + request.Detail + ")";
            var target = request.Target ?? string.Empty;
            switch (request.Kind)
            {
                case "open-document":
                    OpenDocument(target);
                    break;
                case "navigate":
                    Reveal(target);
                    LogService.Instance.Write(LogLevel.Debug, "McpUi",
                        "MCP asked the shell to reveal " + target + detail + ".");
                    break;
                case "progress":
                case "notify":
                default:
                    LogService.Instance.Write(LogLevel.Info, "McpUi",
                        target + detail);
                    break;
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "McpUi",
                "An MCP UI reaction failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Opens one document in the workspace, so a tool that wrote a file leaves it visible to the user
    /// instead of only existing on disk.
    /// <para>在工作区打开一个文档，使写文件的工具把结果呈现在用户面前，而不是只落在磁盘上。</para>
    /// </summary>
    /// <param name="path">Absolute path inside the sandbox to open. <para>要打开的沙箱内绝对路径。</para></param>
    private static void OpenDocument(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (ServiceHub.TryGet<WorkspaceViewModel>() is not { } workspace)
            {
                LogService.Instance.Write(LogLevel.Debug, "McpUi",
                    "No workspace is attached, so " + path + " stays closed.");
                return;
            }

            _ = workspace.OpenDocumentAsync(path);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "McpUi",
                "Opening " + path + " from an MCP call failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Brings a workspace panel to the front by its panel key, so the caller sees the surface a tool touched.
    /// <para>按面板键把工作区面板切到前台，使调用方看到工具所触及的表面。</para>
    /// </summary>
    /// <param name="panelKey">The workspace panel key, such as <c>ProjectExplorer</c>.
    /// <para>工作区面板键，例如 <c>ProjectExplorer</c>。</para></param>
    private static void Reveal(string panelKey)
    {
        if (string.IsNullOrWhiteSpace(panelKey))
        {
            return;
        }

        try
        {
            var panels = WorkspacePanelService.Instance;
            panels.Show(panelKey);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Debug, "McpUi",
                "Panel " + panelKey + " is not available in this shell: " + ex.Message);
        }
    }
}