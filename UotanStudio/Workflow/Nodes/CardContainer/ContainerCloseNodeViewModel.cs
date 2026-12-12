using System.Globalization;

using UotanStudio.Core.Repacking;
using UotanStudio.Firmware.Formats.Lp;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated container close node. One type key covers both container rebuilds: <c>Repack</c> re-encodes a
/// directory into the format its repack metadata names (the historical pack node), while <c>Synthesize</c> builds an
/// Android super image from a partition list (the historical super pack node). Every geometry input is optional: the
/// directory packer derives its own layout, and the synthesize path reuses the geometry of a supplied source super
/// image, so only an unsupported combination asks the author for a value.
/// <para>收敛的容器关闭节点。一个类型键同时覆盖两种容器重建：<c>Repack</c> 按重打包元数据记录的格式把目录重新编码
/// （原回打包节点），<c>Synthesize</c> 由分区清单构建 Android super 镜像（原 super 合成节点）。全部几何输入均为可选：
/// 目录打包器自行推导布局，合成路径复用所给源 super 镜像的几何，只有无法推断的组合才要求作者填写。</para>
/// </summary>
public sealed class ContainerCloseNodeViewModel : ContainerNodeViewModel
{
    /// <summary>Stable type key of the consolidated container close node.<para>收敛容器关闭节点的稳定类型键。</para></summary>
    public const string CloseTypeKey = "Container.Close";

    private ContainerCloseNodeViewModel() : base("Close Container", CloseTypeKey)
    {
    }

    /// <summary>Creates the consolidated container close node.<para>创建收敛的容器关闭节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static ContainerCloseNodeViewModel CreateCloseNode() =>
        ContainerNodePorts.Build(ContainerNodePorts.Close(), () => new ContainerCloseNodeViewModel());

    /// <summary>
    /// Runs the operation named by the selector: <c>Repack</c> for a directory, <c>Synthesize</c> for a partition list.
    /// <para>运行选择器指定的操作：目录走 <c>Repack</c>，分区清单走 <c>Synthesize</c>。</para>
    /// </summary>
    /// <param name="context">The execution context.<para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution.<para>表示异步执行的任务。</para></returns>
    /// <exception cref="InvalidDataException">The format is unknown, the layout cannot be inferred, or the builder rejected the input.
    /// <para>格式未知、无法推断布局，或构建器拒绝了输入。</para></exception>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var operation = Selector(ContainerNodePorts.OperationTitle, ContainerNodePorts.RepackOperation);
        var declaredFormat = PortText(ReadInput("Format"));
        if (string.Equals(operation, ContainerNodePorts.SynthesizeOperation, StringComparison.OrdinalIgnoreCase))
        {
            await ExecuteSynthesizeAsync(context, declaredFormat).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(operation, ContainerNodePorts.RepackOperation, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Unknown operation '{operation}'; expected {string.Join(" or ", ContainerNodePorts.CloseOperations)}.  未知的操作取值。");
        }

        await ExecuteRepackAsync(context, declaredFormat).ConfigureAwait(false);
    }

    private async Task ExecuteRepackAsync(INodeExecutionContext context, string? declaredFormat)
    {
        var inputDir = PortText(ReadInput("Input Dir"));
        if (string.IsNullOrWhiteSpace(inputDir) || !Directory.Exists(inputDir))
        {
            throw new DirectoryNotFoundException($"Input directory was not found: {inputDir}");
        }

        var configuredOutput = PortText(ReadInput("Output Path"));
        var outputPath = string.IsNullOrWhiteSpace(configuredOutput) ? DerivePackedOutput(inputDir) : configuredOutput;
        var fileList = NodeDataUtil.ToList(ReadInput("File List"));
        if (fileList.Count > 0)
        {
            var missing = fileList
                .Select(item => Convert.ToString(item, CultureInfo.InvariantCulture))
                .Where(relative => !string.IsNullOrWhiteSpace(relative))
                .Where(relative => !File.Exists(Path.Combine(inputDir, relative!))
                    && !Directory.Exists(Path.Combine(inputDir, relative!)))
                .ToList();
            if (missing.Count > 0)
            {
                throw new InvalidDataException(
                    $"The File List names {missing.Count} path(s) that are absent from '{inputDir}': {string.Join(", ", missing.Take(5))}.  文件清单包含输入目录中不存在的路径。");
            }
        }

        using var metadataScope = RepackMetadata.UseContext(
            UotanStudio.Services.Projects.ProjectContextService.Instance.CaptureMetadataContext(inputDir));
        var repack = RepackMetadata.Read(inputDir);
        var formatName = ResolveFormatName(declaredFormat) ?? repack?.FormatName;
        if (string.IsNullOrWhiteSpace(formatName))
        {
            throw new InvalidDataException(LanguageService.Instance.GetString("Node_Pack_RequiresMetadata"));
        }

        if (repack is { } metadata && !metadata.CanPackDirectory
            && string.Equals(formatName, metadata.FormatName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(metadata.PackingNotes);
        }

        var packed = await RegisteredFirmwareFormats
            .PackDirectoryAsync(formatName!, inputDir, outputPath, context.CancellationToken, throwIfUnsupported: true)
            .ConfigureAwait(false);
        if (!packed.Success)
        {
            throw new InvalidDataException(packed.Summary);
        }

        WriteOutput("Firmware", outputPath);
        WriteOutput("Format", formatName!);
        context.Log.Write(LogLevel.Info, Title,
            fileList.Count > 0
                ? $"{packed.Summary} ({fileList.Count} listed path(s) verified)  已校验文件清单。"
                : packed.Summary);
    }

    private async Task ExecuteSynthesizeAsync(INodeExecutionContext context, string? declaredFormat)
    {
        var outputPath = PortText(ReadInput("Output Path"));
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new InvalidOperationException(
                "The Output Path input is required when building a super image from a partition list.  由分区清单构建 super 镜像时必须提供 Output Path。");
        }

        EnsureSuperFormat(declaredFormat);
        var partitions = ParsePartitions(PortText(ReadInput("Partitions")) ?? string.Empty);
        if (partitions.Count == 0)
        {
            throw new InvalidOperationException(
                "No partition entries were supplied; expected name=path pairs separated by ';'.  未提供任何分区条目，应为以分号分隔的 name=path。");
        }

        var geometry = ReadGeometry(PortText(ReadInput("Super")));
        var deviceSize = PortULong(ReadInput("Device Size"))
            ?? PositiveOrNull(geometry?.DeviceSize)
            ?? throw new InvalidDataException(
                "The super device size cannot be inferred. Enter the device's super partition size (fastboot getvar super-partition-size) in Device Size, or connect the source super image to Super so its geometry is reused.  无法推断 super 设备大小：请在 Device Size 填写设备的 super 分区大小，或把源 super 镜像接到 Super 输入以复用其几何。");
        var blockSize = PortUInt(ReadInput("Block Size")) ?? PositiveOrNull(geometry?.BlockSize) ?? 4096u;
        var slots = PortUInt(ReadInput("Slots")) ?? PositiveOrNull(geometry?.Slots) ?? 2u;
        var metadataSize = PortUInt(ReadInput("Metadata Size")) ?? PositiveOrNull(geometry?.MetadataSize) ?? 65536u;
        var groupName = PortText(ReadInput("Group Name"));
        var result = await FirmwareService.Instance
            .SynthesizeSuperAsync(partitions, outputPath, deviceSize,
                string.IsNullOrWhiteSpace(groupName) ? "default" : groupName, context.CancellationToken,
                metadataSize: metadataSize,
                slots: slots,
                blockSize: blockSize,
                sparse: PortBool(ReadInput("Sparse"), true),
                virtualAb: PortBool(ReadInput("Virtual AB"), false))
            .ConfigureAwait(false);
        if (!result.Success)
        {
            throw new InvalidDataException($"Super synthesis failed: {result.Summary}  Super 合成失败。");
        }

        WriteOutput("Firmware", outputPath);
        WriteOutput("Format", new LpFormatHandler().FormatName);
        context.Log.Write(LogLevel.Info, Title,
            $"{result.Summary} (device {deviceSize:N0} bytes, block {blockSize:N0} bytes, {slots} slot(s))  已合成 super 镜像。");
    }

    /// <summary>Turns the format selector into a concrete name; blank and <c>auto</c> both mean "infer".
    /// <para>把格式选择器转换为具体名称；空白与 <c>auto</c> 都表示"推断"。</para></summary>
    /// <param name="declaredFormat">The declared format selector value.<para>声明的格式选择器取值。</para></param>
    /// <returns>The concrete format name, or <see langword="null"/> when inference applies.
    /// <para>具体格式名称；适用推断时为 <see langword="null"/>。</para></returns>
    private static string? ResolveFormatName(string? declaredFormat)
    {
        if (string.IsNullOrWhiteSpace(declaredFormat))
        {
            return null;
        }

        var format = declaredFormat.Trim();
        return string.Equals(format, ContainerNodePorts.AutoFormat, StringComparison.OrdinalIgnoreCase) ? null : format;
    }

    /// <summary>Rejects a format the synthesize path cannot produce, before any image is written.
    /// <para>在写出任何镜像之前拒绝合成路径无法产出的格式。</para></summary>
    /// <param name="declaredFormat">The declared format selector value.<para>声明的格式选择器取值。</para></param>
    /// <exception cref="InvalidDataException">The declared format is not the logical-partition format.
    /// <para>声明的格式不是逻辑分区格式。</para></exception>
    private static void EnsureSuperFormat(string? declaredFormat)
    {
        var format = ResolveFormatName(declaredFormat);
        if (format is null)
        {
            return;
        }

        var superFormat = new LpFormatHandler().FormatName;
        if (!string.Equals(format, superFormat, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Synthesize only builds super images; set Format to auto or '{superFormat}' instead of '{format}'.  合成仅生成 super 镜像，请把 Format 设为 auto 或该格式名。");
        }
    }

    /// <summary>
    /// Reads the geometry of a supplied source super image, which is the only honest inference source for a rebuild:
    /// the values are baked into scripts and compared against device readings, so a guessed size would be worse than
    /// none.
    /// <para>读取所给源 super 镜像的几何，这是重建唯一可靠的推断来源：这些数值会被烘焙进脚本并与设备读数比对，
    /// 因此猜测的大小比留空更糟。</para>
    /// </summary>
    /// <param name="superPath">The optional source super image path.<para>可选的源 super 镜像路径。</para></param>
    /// <returns>The geometry, or <see langword="null"/> when no source image was supplied.
    /// <para>几何参数；未提供源镜像时为 <see langword="null"/>。</para></returns>
    /// <exception cref="FileNotFoundException">The supplied source image does not exist.<para>所提供的源镜像不存在。</para></exception>
    /// <exception cref="InvalidDataException">The supplied file is not a readable logical-partition image.
    /// <para>所提供的文件不是可读的逻辑分区镜像。</para></exception>
    private static SuperGeometry? ReadGeometry(string? superPath)
    {
        if (string.IsNullOrWhiteSpace(superPath))
        {
            return null;
        }

        if (!File.Exists(superPath))
        {
            throw new FileNotFoundException("The Super geometry source was not found.", superPath);
        }

        try
        {
            var metadata = MetadataReader.ReadFromImageFile(superPath);
            return new SuperGeometry(
                metadata.BlockDevices.Count > 0 ? metadata.BlockDevices[0].Size : 0UL,
                metadata.Geometry.LogicalBlockSize,
                metadata.Geometry.MetadataSlotCount,
                metadata.Geometry.MetadataMaxSize);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException(
                $"The Super geometry source '{superPath}' is not a readable logical-partition image: {ex.Message}.  Super 几何来源不是可读的逻辑分区镜像。",
                ex);
        }
    }

    /// <summary>Parses the <c>name=path</c> partition list, rejecting malformed entries and missing images.
    /// <para>解析 <c>name=path</c> 分区清单，拒绝格式错误的条目与缺失的镜像。</para></summary>
    /// <param name="partitionsText">The <c>;</c>-separated partition list.<para>以分号分隔的分区清单。</para></param>
    /// <returns>The parsed partitions in input order.<para>按输入顺序解析出的分区。</para></returns>
    /// <exception cref="InvalidDataException">An entry is not a <c>name=path</c> pair.<para>条目不是 <c>name=path</c> 对。</para></exception>
    /// <exception cref="FileNotFoundException">A named partition image does not exist.<para>某分区镜像不存在。</para></exception>
    private static List<SuperPartitionInput> ParsePartitions(string partitionsText)
    {
        List<SuperPartitionInput> partitions = [];
        foreach (var item in partitionsText.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Trim();
            if (pair.Length == 0)
            {
                continue;
            }

            var index = pair.IndexOf('=', StringComparison.Ordinal);
            if (index <= 0 || index == pair.Length - 1)
            {
                throw new InvalidDataException(
                    $"Invalid partition entry '{pair}' (expected name=path).  分区条目格式无效，应为 name=path。");
            }

            var name = pair[..index].Trim();
            var path = pair[(index + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(name) || !File.Exists(path))
            {
                throw new FileNotFoundException($"Partition image for '{name}' was not found.", path);
            }

            partitions.Add(new SuperPartitionInput(name, path));
        }

        return partitions;
    }

    /// <summary>Geometry of a source super image, reused by the synthesize path.<para>源 super 镜像的几何参数，由合成路径复用。</para></summary>
    /// <param name="DeviceSize">Total device size in bytes.<para>设备总大小（字节）。</para></param>
    /// <param name="BlockSize">Logical block size in bytes.<para>逻辑块大小（字节）。</para></param>
    /// <param name="Slots">Metadata slot count.<para>元数据槽位数量。</para></param>
    /// <param name="MetadataSize">Metadata area size in bytes.<para>元数据区大小（字节）。</para></param>
    private sealed record SuperGeometry(ulong DeviceSize, uint BlockSize, uint Slots, uint MetadataSize);
}