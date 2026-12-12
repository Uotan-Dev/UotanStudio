using UotanStudio.Core;
using UotanStudio.Core.Repacking;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated container open node. One type key covers every container the registered format handlers can read,
/// including Android super images: the format is detected from the file itself, and an explicit <c>Format</c> value
/// is only needed when detection fails. The optional <c>Partitions</c> input narrows the extraction to named inner
/// entries, which absorbs the dedicated super unpack node without exposing a format drop-down for the common case.
/// <para>收敛的容器打开节点。一个类型键覆盖已注册格式处理器可读取的所有容器，包括 Android super 镜像：
/// 格式由文件本身探测，仅在探测失败时才需要显式 <c>Format</c> 值。可选的 <c>Partitions</c> 输入把解包收窄到
/// 指定内部条目，因此吸收了独立的 super 解包节点，同时常规场景不暴露格式下拉框。</para>
/// </summary>
public sealed class ContainerOpenNodeViewModel : ContainerNodeViewModel
{
    /// <summary>Stable type key of the consolidated container open node.<para>收敛容器打开节点的稳定类型键。</para></summary>
    public const string OpenTypeKey = "Container.Open";

    private ContainerOpenNodeViewModel() : base("Open Container", OpenTypeKey)
    {
    }

    /// <summary>Creates the consolidated container open node.<para>创建收敛的容器打开节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static ContainerOpenNodeViewModel CreateOpenNode() =>
        ContainerNodePorts.Build(ContainerNodePorts.Open(), () => new ContainerOpenNodeViewModel());

    /// <summary>
    /// Detects (or resolves) the container format, then extracts every entry or only the requested ones into the
    /// output directory while writing the repack metadata the close node reads back.
    /// <para>探测（或解析）容器格式，然后把全部条目或请求的条目解包到输出目录，并写出关闭节点会读回的重打包元数据。</para>
    /// </summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution.<para>表示异步执行的任务。</para></returns>
    /// <exception cref="FileNotFoundException">The source container does not exist.<para>源容器不存在。</para></exception>
    /// <exception cref="InvalidDataException">
    /// No registered handler can read the container or the handler rejected the input; the message names the
    /// registered formats so the author can set <c>Format</c> explicitly.
    /// <para>没有已注册处理器能读取该容器，或处理器拒绝了输入；消息列出已注册格式，便于作者显式设置 <c>Format</c>。</para>
    /// </exception>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var source = PortText(ReadInput("Source"));
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            throw new FileNotFoundException("The container Source input was not found.", source);
        }

        var configuredOutput = PortText(ReadInput("Output Dir"));
        var outputDir = string.IsNullOrWhiteSpace(configuredOutput) ? DeriveOutputDir(source) : configuredOutput;
        var selected = SplitEntryNames(PortText(ReadInput("Partitions")));
        var metadataOnly = PortBool(ReadInput("Metadata Only"));
        var handler = ResolveHandler(source, PortText(ReadInput("Format")));
        var options = new UnpackOptions
        {
            Overwrite = true,
            MetadataOnly = metadataOnly,
            SelectedEntries = selected.Count > 0 ? selected : null
        };

        using var metadataScope = RepackMetadata.UseContext(
            UotanStudio.Services.Projects.ProjectContextService.Instance.CaptureMetadataContext(outputDir));
        var result = await handler.UnpackAsync(source, outputDir, options, cancellationToken: context.CancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
        {
            throw new InvalidDataException(result.Summary);
        }

        if (selected.Count > 0 && !metadataOnly)
        {
            var produced = new HashSet<string>(result.Entries, StringComparer.OrdinalIgnoreCase);
            var missing = selected
                .Where(name => !produced.Contains(name) && !File.Exists(Path.Combine(outputDir, name + ".img")))
                .ToArray();
            if (missing.Length > 0)
            {
                throw new InvalidDataException(
                    $"The container has no such entries: {string.Join(", ", missing)}.  容器中不存在请求的条目。");
            }
        }

        WriteOutput("Output Dir", outputDir);
        WriteOutput("Entries", (IReadOnlyList<object?>)[.. result.Entries.Select(entry => (object?)entry)]);
        WriteOutput("Format", handler.FormatName);
        WriteOutput("Count", (double)result.Entries.Count);
        context.Log.Write(LogLevel.Info, Title, result.Summary);
    }

    private static List<string> SplitEntryNames(string? text) => string.IsNullOrWhiteSpace(text)
        ? []
        : [
            .. text.Split([',', '\n', ';', ' '],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        ];
}