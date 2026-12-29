using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using UotanStudio.Pipeline.Projects;

namespace UotanStudio.Mcp.Tools;

internal static class ProjectToolFactory
{
    internal static McpServerTool CreateSolutionRead(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Solution file path (.uotan) inside the sandbox.")] string path,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => ProjectToolHandlers.ReadSolutionAsync(sandbox, path, token), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "solution_read",
                Description = "Read a .uotan solution file: solution name, node project reference, "
                    + "sub-projects and the raw extension state section (e.g. the delivery plan).",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateSolutionWrite(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Solution file path (.uotan) inside the sandbox.")] string path,
             [Description("Complete SolutionSnapshot JSON to write. Existing state not included in the JSON is lost.")] string snapshotJson,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => ProjectToolHandlers.WriteSolutionAsync(sandbox, path, snapshotJson, token), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "solution_write",
                Description = "Write a complete SolutionSnapshot JSON to a .uotan solution file. "
                    + "Read the existing solution first and modify it; this replaces the whole file.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = true
            });

    internal static McpServerTool CreateFirmwareProjectRead(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Firmware project file path (.uotanfw) inside the sandbox.")] string path,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => ProjectToolHandlers.ReadFirmwareProjectAsync(sandbox, path, token), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "firmware_project_read",
                Description = "Read a .uotanfw firmware project snapshot (images, groups, metadata).",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });
}

internal static class ProjectToolHandlers
{
    public static async Task<ToolResult> ReadSolutionAsync(
        PathSandbox sandbox, string path, CancellationToken cancellationToken)
    {
        var resolved = sandbox.Resolve(path, mustExist: true);
        var snapshot = await SolutionPersistenceService.LoadSolutionAsync(resolved, cancellationToken).ConfigureAwait(false);
        return snapshot is null
            ? new ToolResult(false, $"Not a valid solution file: {resolved}")
            : new ToolResult(true, $"Solution '{snapshot.SolutionName}'.",
                JsonSerializer.SerializeToElement(snapshot, McpJsonContext.Default.SolutionSnapshot));
    }

    public static async Task<ToolResult> WriteSolutionAsync(
        PathSandbox sandbox, string path, string snapshotJson, CancellationToken cancellationToken)
    {
        var resolved = sandbox.ResolveOutput(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotJson);
        var snapshot = JsonSerializer.Deserialize(snapshotJson, McpJsonContext.Default.SolutionSnapshot)
            ?? throw new InvalidDataException("Solution snapshot JSON could not be parsed.");
        var written = await SolutionPersistenceService.SaveSolutionAsync(resolved, snapshot, cancellationToken).ConfigureAwait(false);
        return written
            ? new ToolResult(true, $"Solution written: {resolved}", ToolJson.Data(new PathPayload(resolved)))
            : new ToolResult(false, $"Writing the solution failed: {resolved}");
    }

    public static async Task<ToolResult> ReadFirmwareProjectAsync(
        PathSandbox sandbox, string path, CancellationToken cancellationToken)
    {
        var resolved = sandbox.Resolve(path, mustExist: true);
        var snapshot = await SolutionPersistenceService.LoadFirmwareProjectAsync(resolved, cancellationToken).ConfigureAwait(false);
        return snapshot is null
            ? new ToolResult(false, $"Not a valid firmware project file: {resolved}")
            : new ToolResult(true, "Firmware project loaded.",
                JsonSerializer.SerializeToElement(snapshot, McpJsonContext.Default.FirmwareProjectSnapshot));
    }
}

[JsonSerializable(typeof(SolutionSnapshot))]
[JsonSerializable(typeof(FirmwareProjectSnapshot))]
internal sealed partial class McpJsonContext : JsonSerializerContext;