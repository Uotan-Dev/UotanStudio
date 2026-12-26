using System.Globalization;
using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private async Task ExecuteFileNodeAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        var run = GetRun(context);
        switch (TypeKey)
        {
            case "File.Text.Read":
                await PublishPatchStreamAsync(context, text: true, (output, cancellation) =>
                    run.CopyFileAsync(Text("Path"), output, cancellation)).ConfigureAwait(false);
                break;
            case "File.Text.Publish":
                await run.StageTextAsync(Text("Output Path"), Text("Text"), Text("Encoding"), PatchFileMode.Add, token).ConfigureAwait(false);
                WriteOutput("Path", Path.GetFullPath(Text("Output Path")));
                break;
            case "Binary.Search":
                await ExecuteBinarySearchAsync(run, token).ConfigureAwait(false);
                break;
        }
    }

    private async Task ExecuteBinarySearchAsync(PatchRun run, CancellationToken token)
    {
        var replace = string.Equals(Text("Operation").Trim(), PatchCommonPorts.ReplaceOperation, StringComparison.OrdinalIgnoreCase);
        var path = Text("Path");
        var find = Text("Find");
        var mask = Text("Find Mask");
        var start = long.Parse(Text("Start Offset"), CultureInfo.InvariantCulture);
        var length = long.Parse(Text("Search Length"), CultureInfo.InvariantCulture);
        var alignment = int.Parse(Text("Alignment"), CultureInfo.InvariantCulture);
        var skip = int.Parse(Text("Skip Matches"), CultureInfo.InvariantCulture);
        var count = Count();
        var offsets = replace
            ? await run.StageBinaryAsync(path, find, mask, Text("Replacement"), Text("Replace Mask"),
                start, length, alignment, skip, count, token).ConfigureAwait(false)
            : await run.FindBinaryAsync(path, find, mask, start, length, alignment, skip, count, token).ConfigureAwait(false);
        WriteOutput("Offsets", offsets);
        WriteOutput("Count", offsets.Count);
    }
}