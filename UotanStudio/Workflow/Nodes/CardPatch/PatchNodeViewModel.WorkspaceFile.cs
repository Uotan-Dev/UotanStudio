using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    /// <summary>
    /// Dispatches the unified workspace file node by its Operation input, covering path resolution, existence checks,
    /// lookup, external import and deletion inside one confined workspace.
    /// <para>按 Operation 输入分派统一工作区文件节点，在同一个受限工作区内覆盖路径解析、存在性检查、查找、外部导入与删除。</para>
    /// </summary>
    private async Task ExecuteWorkspaceFileNode(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        var run = GetRun(context);
        var workspace = ReadInput("Workspace") as PatchWorkspace
            ?? throw new InvalidDataException(TextLocalized("Node_Patch_MissingWorkspace"));
        run.CheckWorkspace(workspace);
        var operation = Text("Operation").Trim();
        var relativePath = Text("Relative Path");
        switch (operation)
        {
            case "Open":
                var resolved = ResolveWorkspacePath(workspace, relativePath);
                WriteOutput("Path", resolved);
                WriteOutput("Relative Path", relativePath.Replace('\\', '/'));
                WriteOutput("Exists", await run.ExistsAsync(resolved, token).ConfigureAwait(false));
                break;
            case "Exists":
                WriteOutput("Exists", await run.ExistsAsync(ResolveWorkspacePath(workspace, relativePath), token).ConfigureAwait(false));
                break;
            case "Find":
                var files = await run.FindAsync(workspace.Root, Text("Pattern"), Count(), token).ConfigureAwait(false);
                var relative = files.Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/')).ToArray();
                WriteOutput("Files", files);
                WriteOutput("Path", files.Count == 1 ? files[0] : null);
                WriteOutput("Relative Paths", relative);
                WriteOutput("Relative Path", relative.Length == 1 ? relative[0] : null);
                WriteOutput("Count", files.Count);
                break;
            case "Import":
                await run.StageCopyAsync(Text("Source"), ResolveWorkspacePath(workspace, relativePath),
                    Operation<PatchFileMode>("File Mode"), Text("Expected Hash"), token).ConfigureAwait(false);
                break;
            case "Delete":
                await run.StageDeleteAsync(ResolveWorkspacePath(workspace, relativePath), Text("Expected Hash"), token).ConfigureAwait(false);
                break;
            default:
                throw new InvalidDataException($"Unsupported workspace file operation '{operation}'.");
        }
        WriteOutput("Workspace", workspace);
    }

    /// <summary>
    /// Resolves the addressed workspace file, rejecting an empty address before it can collapse onto the workspace root.
    /// <para>解析被寻址的工作区文件；空地址会塌陷到工作区根，因此在解析前直接拒绝。</para>
    /// </summary>
    /// <param name="workspace">The confined workspace owning the file. <para>拥有该文件的受限工作区。</para></param>
    /// <param name="relativePath">The workspace-relative address. <para>工作区相对地址。</para></param>
    /// <returns>The full confined path. <para>完整受限路径。</para></returns>
    private static string ResolveWorkspacePath(PatchWorkspace workspace, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidDataException(TextLocalized("Node_Patch_MissingRelativePath"));
        }
        return workspace.Resolve(relativePath);
    }

    private static string TextLocalized(string key) => Services.LanguageService.Instance.GetString(key);
}