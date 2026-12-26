using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private async Task ExecuteImageTextAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        var operation = Text("Operation").Trim();
        if (string.IsNullOrEmpty(operation))
        {
            operation = "Read";
        }
        if (operation == "Read")
        {
            var run = GetRun(context);
            await PublishPatchStreamAsync(context, text: true, (output, cancellation) =>
                run.CopyImageFileAsync(Text("Path"), Text("File System"), Text("Image Path"), output, cancellation))
                .ConfigureAwait(false);
            return;
        }
        if (operation != "Write")
        {
            throw new InvalidDataException($"Unsupported image text operation '{operation}'.");
        }
        WriteOutput("Changed", await GetRun(context).StageImageTextAsync(Text("Path"), Text("File System"),
            Text("Image Path"), Text("Text"), Text("Encoding"), Text("Expected Hash"),
            PositiveImageBytes("Image Capacity"), PositiveImageBytes("Extraction Budget"), token).ConfigureAwait(false));
    }
}