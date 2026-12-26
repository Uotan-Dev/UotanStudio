using System.Globalization;

using Avalonia;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Behaviour-preserving base for the consolidated container nodes. A merged node builds its ports from
/// <see cref="ContainerNodePorts"/> and resolves the source format by detection unless the format selector names a
/// registered format, so unpack and repack remain reachable behind one type key.
/// <para>收敛容器节点的基类。合并节点从 <see cref="ContainerNodePorts"/> 构建端口，并在格式选择器未指定
/// 已注册格式时按探测解析源格式，使解包与回打包行为集中在一个类型键之后。</para>
/// </summary>
public abstract class ContainerNodeViewModel : FlowNodeViewModel
{
    /// <summary>Creates a consolidated container node with the given title and type key.
    /// <para>创建具有给定标题与类型键的收敛容器节点。</para>
    /// </summary>
    /// <param name="title">Fallback display title.<para>回退显示标题。</para></param>
    /// <param name="typeKey">Stable consolidated type key.<para>稳定的收敛类型键。</para></param>
    protected ContainerNodeViewModel(string title, string typeKey) : base(title, NodeCategory.Firmware)
    {
        TypeKey = typeKey;
        Location = new Point(100, 100);
    }

    /// <summary>Reads a port value as invariant text.<para>按固定区域性文本读取端口值。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <returns>The text form, or <see langword="null"/> when the port carries nothing.
    /// <para>文本形式；端口不承载值时返回 <see langword="null"/>。</para></returns>
    protected static string? PortText(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);

    /// <summary>Reads a port value as a boolean using the lenient node conversion.<para>用宽松的节点转换把端口值读作布尔。</para></summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <param name="fallback">The value used when the port carries nothing decidable.<para>端口值无法判定时使用的取值。</para></param>
    /// <returns>The converted boolean.<para>转换后的布尔值。</para></returns>
    protected static bool PortBool(object? value, bool fallback = false) => NodeDataUtil.ToBool(value, fallback);

    /// <summary>
    /// Reads a port value as an optional unsigned 32-bit number; an empty, zero or negative input means "not supplied",
    /// so the caller can infer the value from the source container instead.
    /// <para>把端口值读作可选的 32 位无符号数；空、零或负值都表示"未指定"，使调用方可以从源容器推断该值。</para>
    /// </summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <returns>The supplied number, or <see langword="null"/> when it was not supplied.
    /// <para>已提供的数值；未提供时为 <see langword="null"/>。</para></returns>
    /// <exception cref="InvalidDataException">The number exceeds the 32-bit unsigned range.
    /// <para>数值超出 32 位无符号范围。</para></exception>
    protected static uint? PortUInt(object? value)
    {
        var number = NodeDataUtil.ToDouble(value);
        if (number <= 0)
        {
            return null;
        }

        if (number > uint.MaxValue)
        {
            throw new InvalidDataException(
                $"The numeric input {number} is outside the unsigned 32-bit range.  数值输入超出 32 位无符号范围。");
        }

        return (uint)number;
    }

    /// <summary>
    /// Reads a port value as an optional unsigned 64-bit number; an empty, zero or negative input means "not supplied".
    /// <para>把端口值读作可选的 64 位无符号数；空、零或负值都表示"未指定"。</para>
    /// </summary>
    /// <param name="value">The port value.<para>端口值。</para></param>
    /// <returns>The supplied number, or <see langword="null"/> when it was not supplied.
    /// <para>已提供的数值；未提供时为 <see langword="null"/>。</para></returns>
    /// <exception cref="InvalidDataException">The number exceeds the 64-bit unsigned range.
    /// <para>数值超出 64 位无符号范围。</para></exception>
    protected static ulong? PortULong(object? value)
    {
        var number = NodeDataUtil.ToDouble(value);
        if (number <= 0)
        {
            return null;
        }

        if (number > ulong.MaxValue)
        {
            throw new InvalidDataException(
                $"The numeric input {number} is outside the unsigned 64-bit range.  数值输入超出 64 位无符号范围。");
        }

        return (ulong)number;
    }

    /// <summary>Keeps an inferred positive value and treats zero as absent, so a parse gap never becomes a zero-sized geometry.
    /// <para>保留推断出的正值并把零视为缺失，使解析缺口不会变成零尺寸的几何参数。</para></summary>
    /// <param name="value">The inferred value.<para>推断得到的值。</para></param>
    /// <returns>The value when positive, otherwise <see langword="null"/>.<para>为正时返回该值，否则返回 <see langword="null"/>。</para></returns>
    protected static uint? PositiveOrNull(uint? value) => value is > 0 ? value : null;

    /// <summary>Keeps an inferred positive value and treats zero as absent.<para>保留推断出的正值并把零视为缺失。</para></summary>
    /// <param name="value">The inferred value.<para>推断得到的值。</para></param>
    /// <returns>The value when positive, otherwise <see langword="null"/>.<para>为正时返回该值，否则返回 <see langword="null"/>。</para></returns>
    protected static ulong? PositiveOrNull(ulong? value) => value is > 0 ? value : null;

    /// <summary>Reads a selector input trimmed for dispatch.<para>读取用于分派的文本选择器输入。</para></summary>
    /// <param name="title">Port title.<para>端口标题。</para></param>
    /// <param name="fallback">Value used when the input is blank.<para>输入为空白时使用的取值。</para></param>
    /// <returns>The trimmed selector value.<para>去除首尾空白的选择器取值。</para></returns>
    protected string Selector(string title, string fallback)
    {
        var text = PortText(ReadInput(title));
        return string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
    }

    /// <summary>
    /// Resolves the handler that owns the source: an explicitly named registered format wins, otherwise the file is
    /// probed. A selector that names an unknown format, and a probe that matches nothing, both fail with the
    /// registered format list so the author can correct <c>Format</c> instead of guessing.
    /// <para>解析拥有源文件的处理器：显式命名的已注册格式优先，否则探测文件内容。选择器命名未知格式与探测无命中
    /// 都会失败并列出已注册格式，使作者可以修正 <c>Format</c> 而不必猜测。</para>
    /// </summary>
    /// <param name="source">The source container path.<para>源容器路径。</para></param>
    /// <param name="declaredFormat">The declared format selector value; blank and <c>auto</c> both mean detection.
    /// <para>声明格式选择器取值；空白与 <c>auto</c> 都表示探测。</para></param>
    /// <returns>The handler that owns the container.<para>拥有该容器的处理器。</para></returns>
    /// <exception cref="InvalidDataException">The format is unknown or nothing could be detected.
    /// <para>格式未知或无法探测到任何格式。</para></exception>
    protected static IReadonlyFormatHandler ResolveHandler(string source, string? declaredFormat)
    {
        FirmwareFormatRegistry.RegisterAll();
        var format = string.IsNullOrWhiteSpace(declaredFormat)
            ? ContainerNodePorts.AutoFormat
            : declaredFormat.Trim();
        if (!string.Equals(format, ContainerNodePorts.AutoFormat, StringComparison.OrdinalIgnoreCase))
        {
            return FormatDetector.RegisteredHandlers.FirstOrDefault(handler =>
                    string.Equals(handler.FormatName, format, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(
                    $"No registered format handler is named '{format}'. Set Format to auto or one of: {FormatList()}.  没有名称匹配的已注册格式处理器。");
        }

        return FormatDetector.DetectDetailed(source)?.Handler
            ?? throw new InvalidDataException(
                $"No registered format handler could identify '{source}'. Set Format explicitly to one of: {FormatList()}.  没有已注册的格式处理器能识别该容器，请显式指定 Format。");
    }

    /// <summary>
    /// Joins the offered format choices into the list carried by every handler-resolution diagnostic.
    /// <para>把格式候选项拼接成处理器解析诊断信息所使用的列表。</para>
    /// </summary>
    /// <returns>The comma-separated choice list.<para>以逗号分隔的候选列表。</para></returns>
    protected static string FormatList() => string.Join(", ", ContainerNodePorts.FormatChoices);

    /// <inheritdoc />
    public sealed override async Task ExecuteAsync(INodeExecutionContext context)
    {
        if (TypeKey != "Container.Inspect")
        {
            WorkflowEffects.RequireNonPreview(context);
        }
        foreach (var port in Output)
        {
            port.Data = port.PortType == NodePortType.Flow ? false : null;
        }
        context.CancellationToken.ThrowIfCancellationRequested();
        await ExecuteContainerAsync(context).ConfigureAwait(false);
        WriteOutput("Completed", true);
    }

    /// <summary>Runs the container operation and publishes its data outputs.
    /// <para>执行容器操作并发布数据输出。</para></summary>
    /// <param name="context">Execution context.<para>执行上下文。</para></param>
    /// <returns>The operation task.<para>操作任务。</para></returns>
    protected abstract Task ExecuteContainerAsync(INodeExecutionContext context);

    /// <summary>Derives the extraction directory next to the source container.<para>在源容器旁推导解包目录。</para></summary>
    /// <param name="sourcePath">The source container path.<para>源容器路径。</para></param>
    /// <returns>The derived output directory.<para>推导出的输出目录。</para></returns>
    protected static string DeriveOutputDir(string sourcePath)
    {
        var directory = Path.GetDirectoryName(sourcePath) ?? ".";
        var name = Path.GetFileNameWithoutExtension(sourcePath);
        return Path.Combine(directory, string.IsNullOrEmpty(name) ? "out" : name + "_out");
    }

    /// <summary>Derives the repack output image next to the input directory.<para>在输入目录旁推导回打包输出镜像。</para></summary>
    /// <param name="inputDir">The directory holding the repack metadata and partition images.
    /// <para>承载重打包元数据与分区镜像的目录。</para></param>
    /// <returns>The derived output path.<para>推导出的输出路径。</para></returns>
    protected static string DerivePackedOutput(string inputDir)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(inputDir)) ?? ".";
        return Path.Combine(parent, Path.GetFileName(inputDir) + ".img");
    }
}