using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    /// <summary>
    /// Dispatches the unified image text node by its Operation input. Read reports the decoded whole-file text; Write
    /// replaces the file text inside the image through the run's staged overlay, which is the only write path the node
    /// needs now that staging is an implementation detail rather than a separate operation.
    /// <para>按 Operation 输入分派统一镜像文本节点。Read 报告解码后的整文件文本；Write 经本次运行的暂存覆盖层
    /// 整体替换镜像内文件文本——既然暂存只是实现手段而非独立操作，这就是节点唯一需要的写入路径。</para>
    /// </summary>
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
            var document = await GetRun(context).ReadImageTextAsync(Text("Path"), Text("File System"),
                Text("Image Path"), token).ConfigureAwait(false);
            WriteOutput("Text", document.Text);
            WriteOutput("Encoding", document.Encoding);
            WriteOutput("Hash", document.Sha256);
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