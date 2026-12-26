using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private async Task ExecuteWorkspaceAsync(INodeExecutionContext context)
    {
        var run = GetRun(context);
        var token = context.CancellationToken;
        if (TypeKey == "Workspace.Directory.Open")
        {
            WriteOutput("Workspace", run.OpenWorkspace(Text("Root")));
            return;
        }
        var workspace = ReadInput("Workspace") as PatchWorkspace
            ?? throw new InvalidDataException(TextLocalized("Node_Patch_MissingWorkspace"));
        run.CheckWorkspace(workspace);
        switch (TypeKey)
        {
            case "Workspace.File":
                await ExecuteWorkspaceFileAsync(run, workspace, token).ConfigureAwait(false);
                break;
            case "Workspace.Partition.Resolve":
                var mapped = PatchPartitionPath.Resolve(workspace, Text("Partition"), Text("Layout"), Text("Partition Path"));
                var resolved = workspace.Resolve(mapped);
                WriteOutput("Relative Path", mapped);
                WriteOutput("Path", resolved);
                WriteOutput("Exists", await run.ExistsAsync(resolved, token).ConfigureAwait(false));
                break;
            case "Workspace.Asset.Stage":
                await run.StageAssetAsync(RequireAsset(), workspace.Resolve(Text("Relative Path")),
                    Operation<PatchFileMode>(), token).ConfigureAwait(false);
                break;
            case "Workspace.Text.Stage":
                await run.StageTextAsync(workspace.Resolve(Text("Relative Path")), Text("Text"), Text("Encoding"),
                    Operation<PatchFileMode>(), token).ConfigureAwait(false);
                break;
        }
        WriteOutput("Workspace", workspace);
    }

    private static PatchRun GetRun(INodeExecutionContext context) => context.Patches
        ?? throw new InvalidOperationException("Patch file nodes require a workflow execution scope.");
}