using UotanStudio.Core;
using UotanStudio.Firmware.Formats.PartitionTable;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated container inspect node. Reports what a container or image holds without unpacking it: the resolved
/// format handler reads its own metadata, and the leading bytes are probed for a partition-table layout. Nothing is
/// written to disk, so the node can run against read-only media and let a graph branch on a container's structure.
/// <para>收敛的容器检查节点。在不解包的前提下报告容器或镜像的结构：解析出的格式处理器读取自身元数据，并对起始字节
/// 探测分区表布局。全程不写出任何内容，因此可以针对只读介质运行，并让流程图按容器结构分支。</para>
/// </summary>
public sealed class ContainerInspectNodeViewModel : ContainerNodeViewModel
{
    /// <summary>Stable type key of the consolidated container inspect node.<para>收敛容器检查节点的稳定类型键。</para></summary>
    public const string InspectTypeKey = "Container.Inspect";

    /// <summary>Bytes read from the source when probing for a partition-table layout; covers the GPT header, the
    /// Amlogic magic and the MBR signature.<para>探测分区表布局时从源读取的字节数；覆盖 GPT 头部、Amlogic 魔数与 MBR 签名。</para></summary>
    private const int PartitionTableProbeBytes = 4096;

    /// <summary>Record key under which the detected partition-table layout is reported.<para>检测到的分区表布局在摘要记录中使用的键。</para></summary>
    private const string PartitionTableKey = "Partition table";

    private ContainerInspectNodeViewModel() : base("Inspect Container", InspectTypeKey)
    {
    }

    /// <summary>Creates the consolidated container inspect node.<para>创建收敛的容器检查节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static ContainerInspectNodeViewModel CreateInspectNode() =>
        ContainerNodePorts.Build(ContainerNodePorts.Inspect(), () => new ContainerInspectNodeViewModel());

    /// <summary>
    /// Resolves the format, reads its metadata and publishes the structure summary without extracting anything.
    /// <para>解析格式、读取其元数据并发布结构摘要，不提取任何内容。</para>
    /// </summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution.<para>表示异步执行的任务。</para></returns>
    /// <exception cref="FileNotFoundException">The source container does not exist.<para>源容器不存在。</para></exception>
    /// <exception cref="InvalidDataException">
    /// No registered handler can read the container, or the resolved handler rejected the input.
    /// <para>没有已注册处理器能读取该容器，或解析出的处理器拒绝了输入。</para>
    /// </exception>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var source = PortText(ReadInput("Source"));
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            throw new FileNotFoundException("The container Source input was not found.", source);
        }

        var handler = ResolveHandler(source, PortText(ReadInput("Format")));
        FirmwareOpResult metadata;
        try
        {
            metadata = await handler.ReadMetadataAsync(source, context.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException(
                $"The '{handler.FormatName}' handler failed to inspect '{source}': {ex.Message}.  该格式处理器无法检查该容器。",
                ex);
        }

        if (!metadata.Success)
        {
            throw new InvalidDataException(
                $"The '{handler.FormatName}' handler could not read '{source}': {metadata.Summary}. Set Format to one of: {FormatList()} to retry with another handler.  该格式处理器无法读取该容器，可改用其他已注册格式重试。");
        }

        var record = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in metadata.Metadata.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            record[pair.Key] = pair.Value;
        }

        if (ProbePartitionTable(source) is { } partitionTable && !record.ContainsKey(PartitionTableKey))
        {
            record[PartitionTableKey] = partitionTable;
        }

        var size = new FileInfo(source).Length;
        WriteOutput("Record", record);
        WriteOutput("Entries", (IReadOnlyList<object?>)[.. metadata.Entries.Select(entry => (object?)entry)]);
        WriteOutput("Format", handler.FormatName);
        WriteOutput("Size", (double)size);
        context.Log.Write(LogLevel.Info, Title,
            $"{handler.FormatName}: {metadata.Entries.Count} entr{(metadata.Entries.Count == 1 ? "y" : "ies")}, {size:N0} bytes, {record.Count} field(s).  Container inspected without writing any file.  已读取容器结构，未写出任何文件。");
    }

    /// <summary>Probes the leading bytes for a recognizable partition-table layout.<para>对起始字节探测可识别的分区表布局。</para></summary>
    /// <param name="source">The source image path.<para>源镜像路径。</para></param>
    /// <returns>The layout name, or <see langword="null"/> when none is recognized or the probe cannot read the file.
    /// <para>布局名称；未识别或无法读取文件时为 <see langword="null"/>。</para></returns>
    private static string? ProbePartitionTable(string source)
    {
        try
        {
            var probeLength = (int)Math.Min(PartitionTableProbeBytes, new FileInfo(source).Length);
            if (probeLength <= 0)
            {
                return null;
            }

            var header = new byte[probeLength];
            using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            var read = stream.ReadAtLeast(header, probeLength, throwOnEndOfStream: false);
            return PartitionTableProbe.TryDetect(header.AsSpan(0, read), out var kind) ? kind.ToString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}