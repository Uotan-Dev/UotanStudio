using System.ComponentModel;
using ModelContextProtocol.Server;

namespace UotanStudio.Mcp.Tools;

/// <summary>
/// Builds the project actions that operate the host's open session instead of a solution file, so an agent
/// goes through the same operation gate, undo stack and save pipeline the desktop uses.
/// <para>构建操作宿主活动会话的工程动作，使代理经过与桌面相同的操作门、撤销栈与保存流水线，
/// 而不是直接改写解决方案文件。</para>
/// A host that exposes no session leaves every action reporting the gap; the snapshot actions in
/// <see cref="ProjectToolFactory"/> remain the offline-file alternative.
/// <para>未暴露会话的宿主会让每个动作如实报告缺口；<see cref="ProjectToolFactory"/> 中的快照动作仍是离线文件方案。</para>
/// </summary>
internal static class ProjectSessionToolFactory
{
    internal static McpServerTool CreateProjectStatus(PluginToolContext context) =>
        McpServerTool.Create(
            (CancellationToken cancellationToken) => ToolGuard.RunAsync(async token =>
            {
                if (context.Projects is not { } projects)
                {
                    return new ToolResult(false, NoSessionNotice);
                }

                var result = await projects.RunAsync((session, ct) =>
                {
                    var state = session.State;
                    return Task.FromResult(new ToolResult(true,
                        state.SolutionPath is null
                            ? "No project is open in the host."
                            : $"Project open: {state.SolutionPath}.",
                        ToolJson.Data(new ProjectSessionPayload(
                            state.SolutionPath,
                            state.RootDirectory,
                            state.ActiveSubProjectName,
                            [.. state.SubProjects.Select(sub => sub.Name)],
                            [.. projects.OpenWorkflowNames]))));
                }, token).ConfigureAwait(false);
                if (result.Success)
                {
                    McpUiReactions.Reveal(context, "project_status");
                }

                return result;
            }, cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "project_status",
                Description = "Report the project the desktop currently has open: solution path, data root, "
                    + "active sub-project, every sub-project name and the open workflow documents. Use this "
                    + "instead of solution_read when you want to act on the live session.",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateProjectOpen(PluginToolContext context) =>
        McpServerTool.Create(
            ([Description("Solution file path (.uotan) inside the sandbox.")] string path,
             CancellationToken cancellationToken) => ToolGuard.RunAsync(async token =>
            {
                if (context.Projects is not { } projects)
                {
                    return new ToolResult(false, NoSessionNotice);
                }

                var resolved = context.Sandbox.Resolve(path, mustExist: true);
                var outcome = await projects.RunAsync(async (session, ct) =>
                {
                    if (!await session.OpenProjectFromPathAsync(resolved, ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    var opened = session.State;
                    return new ProjectSessionPayload(
                        opened.SolutionPath,
                        opened.RootDirectory,
                        opened.ActiveSubProjectName,
                        [.. opened.SubProjects.Select(sub => sub.Name)],
                        [.. projects.OpenWorkflowNames]);
                }, token).ConfigureAwait(false);
                if (outcome is null)
                {
                    return new ToolResult(false,
                        $"The host refused to open {resolved}; read project_status for the failure the session reports.");
                }

                McpUiReactions.Reveal(context, "project_open");
                return new ToolResult(true, $"Opened project {resolved}.", ToolJson.Data(outcome));
            }, cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "project_open",
                Description = "Open a .uotan solution through the host's own project session, honouring its "
                    + "operation gate and change confirmation. Prefer this over writing a solution file.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateProjectSave(PluginToolContext context) =>
        McpServerTool.Create(
            ([Description("Also save the active document when one is open.")] bool? saveActiveDocument,
             CancellationToken cancellationToken) => ToolGuard.RunAsync(async token =>
            {
                if (context.Projects is not { } projects)
                {
                    return new ToolResult(false, NoSessionNotice);
                }

                var saved = await projects.RunAsync(
                    (session, ct) => session.SaveAsync(saveActiveDocument ?? true, ct), token).ConfigureAwait(false);
                if (!saved)
                {
                    return new ToolResult(false, "The host reported the save as failed.");
                }

                McpUiReactions.Notify(context, "project_save");
                return new ToolResult(true, "Project saved.");
            }, cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "project_save",
                Description = "Save the project the desktop has open, through the host's own save pipeline "
                    + "(staged metadata, atomic replace, undo-visible state).",
                ReadOnly = false,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateProjectSwitchSubProject(PluginToolContext context) =>
        McpServerTool.Create(
            ([Description("Sub-project name, as project_status reports it.")] string name,
             CancellationToken cancellationToken) => ToolGuard.RunAsync(async token =>
            {
                if (context.Projects is not { } projects)
                {
                    return new ToolResult(false, NoSessionNotice);
                }

                var switched = await projects.RunAsync(
                    (session, ct) => session.SwitchSubProjectAsync(name, persistCurrent: true, ct), token)
                    .ConfigureAwait(false);
                if (!switched)
                {
                    return new ToolResult(false,
                        $"The host refused to switch to sub-project '{name}'; it may be missing or the change was canceled.");
                }

                McpUiReactions.Reveal(context, "project_switch_subproject");
                return new ToolResult(true, $"Active sub-project is now {name}.");
            }, cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "project_switch_subproject",
                Description = "Make another sub-project the active one through the host session, persisting the "
                    + "current one first.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = false
            });

    private const string NoSessionNotice =
        "This host exposes no open project session, so live project actions are unavailable. "
        + "Use solution_read/solution_write to work on a solution file instead.";
}

/// <summary>
/// The project shape <c>project_status</c> reports: the live session's committed context.
/// <para><c>project_status</c> 报告的项目形态：活动会话已提交的上下文。</para>
/// </summary>
/// <param name="SolutionPath">Absolute solution path, or <see langword="null"/> when none is open.
/// <para>解决方案绝对路径；未打开时为 <see langword="null"/>。</para></param>
/// <param name="RootDirectory">Absolute data root, or <see langword="null"/>.
/// <para>数据根绝对路径；可为 <see langword="null"/>。</para></param>
/// <param name="ActiveSubProject">Active sub-project name, or <see langword="null"/> for no selection.
/// <para>活动子项目名；无选中项时为 <see langword="null"/>。</para></param>
/// <param name="SubProjects">Snapshot of every sub-project name. <para>全部子项目名的快照。</para></param>
/// <param name="OpenWorkflows">Workflow documents the host currently has open.
/// <para>宿主当前打开的流程文档。</para></param>
internal sealed record ProjectSessionPayload(
    string? SolutionPath,
    string? RootDirectory,
    string? ActiveSubProject,
    IReadOnlyList<string> SubProjects,
    IReadOnlyList<string> OpenWorkflows);