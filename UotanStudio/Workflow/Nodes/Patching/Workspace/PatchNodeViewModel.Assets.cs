using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private async Task ExecuteAssetNodeAsync(INodeExecutionContext context)
    {
        var operation = TypeKey switch
        {
            "Resource.Asset.ReadText" => "ReadText",
            "Resource.Asset.Open" => "Open",
            _ => Text("Operation").Trim()
        };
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
        var text = string.Equals(operation, "ReadText", StringComparison.OrdinalIgnoreCase);
        if (!text && !string.Equals(operation, "Read", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unsupported asset operation '{operation}'.");
        }

        await PublishPatchStreamAsync(context, text, asset.CopyToAsync, asset.Sha256).ConfigureAwait(false);
    }

    private PatchAsset RequireAsset()
        => ReadInput("Asset") as PatchAsset
            ?? throw new InvalidDataException(LanguageService.Instance.GetString("Node_Patch_MissingAsset"));
}