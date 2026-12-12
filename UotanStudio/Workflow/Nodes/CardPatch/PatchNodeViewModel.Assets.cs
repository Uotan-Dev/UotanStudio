using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private const long AssetReadByteLimit = 64L * 1024 * 1024;

    /// <summary>
    /// Dispatches the resource asset node by its Operation input: <c>Open</c> resolves an asset identity from the
    /// package, <c>Read</c> reports the verified bytes and <c>ReadText</c> the decoded configuration text. The legacy
    /// text-read and asset-staging TypeKeys keep their original behavior.
    /// <para>按 Operation 输入分派资源资产节点：<c>Open</c> 从包内解析资产身份，<c>Read</c> 报告已校验的字节，
    /// <c>ReadText</c> 报告解码后的配置文本。旧的文本读取与资源暂存 TypeKey 保持原有行为。</para>
    /// </summary>
    private async Task ExecuteAssetNodeAsync(INodeExecutionContext context)
    {
        if (TypeKey == "Resource.Asset")
        {
            await ExecuteAssetOperationAsync(context).ConfigureAwait(false);
            return;
        }
        var asset = RequireAsset();
        if (TypeKey == "Resource.Asset.ReadText")
        {
            await WriteAssetTextAsync(asset, context.CancellationToken).ConfigureAwait(false);
            return;
        }
        var run = GetRun(context);
        var workspace = ReadInput("Workspace") as PatchWorkspace
            ?? throw new InvalidDataException(LanguageService.Instance.GetString("Node_Patch_MissingWorkspace"));
        run.CheckWorkspace(workspace);
        await run.StageAssetAsync(asset, workspace.Resolve(Text("Relative Path")), Operation<PatchFileMode>(),
            context.CancellationToken).ConfigureAwait(false);
        WriteOutput("Workspace", workspace);
    }

    private async Task ExecuteAssetOperationAsync(INodeExecutionContext context)
    {
        var operation = Text("Operation").Trim();
        if (operation.Length == 0 || string.Equals(operation, "Open", StringComparison.OrdinalIgnoreCase))
        {
            var package = context.Package
                ?? throw new InvalidDataException(LanguageService.Instance.GetString("Node_Patch_MissingPackage"));
            var resource = PatchAsset.Resolve(package, Text("Asset ID"));
            WriteOutput("Asset", resource);
            WriteOutput("Name", resource.Name);
            WriteOutput("Length", resource.Length);
            WriteOutput("Hash", resource.Sha256);
            return;
        }
        var asset = RequireAsset();
        if (string.Equals(operation, "ReadText", StringComparison.OrdinalIgnoreCase))
        {
            await WriteAssetTextAsync(asset, context.CancellationToken).ConfigureAwait(false);
            return;
        }
        if (!string.Equals(operation, "Read", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unsupported asset operation '{operation}'.");
        }
        if (asset.Length > AssetReadByteLimit)
        {
            throw new InvalidDataException("Resource exceeds the byte read limit.");
        }
        using var buffer = new MemoryStream((int)asset.Length);
        await asset.CopyToAsync(buffer, context.CancellationToken).ConfigureAwait(false);
        WriteOutput("Data", buffer.ToArray());
        WriteOutput("Hash", asset.Sha256);
    }

    private PatchAsset RequireAsset()
        => ReadInput("Asset") as PatchAsset
            ?? throw new InvalidDataException(LanguageService.Instance.GetString("Node_Patch_MissingAsset"));

    private async Task WriteAssetTextAsync(PatchAsset asset, CancellationToken token)
    {
        var document = await asset.ReadTextAsync(token).ConfigureAwait(false);
        WriteOutput("Text", document.Text);
        WriteOutput("Encoding", document.Encoding);
        WriteOutput("Hash", document.Sha256);
    }
}