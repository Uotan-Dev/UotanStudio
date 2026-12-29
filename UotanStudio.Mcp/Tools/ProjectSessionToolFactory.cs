using System.ComponentModel;
using ModelContextProtocol.Server;

namespace UotanStudio.Mcp.Tools;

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

internal sealed record ProjectSessionPayload(
    string? SolutionPath,
    string? RootDirectory,
    string? ActiveSubProject,
    IReadOnlyList<string> SubProjects,
    IReadOnlyList<string> OpenWorkflows);