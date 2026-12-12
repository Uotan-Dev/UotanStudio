using UotanStudio.Mcp.Tools;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;

namespace UotanStudio.Services.Mcp;

/// <summary>
/// Executes an MCP flash plan through the desktop's own device writers, so a plan approved over MCP is
/// carried out by the same code path the flash page uses instead of only being recorded as intent.
/// <para>经桌面自身的设备写入路径执行 MCP 刷写计划，使经 MCP 批准的计划由刷写页面所用的同一代码路径完成，
/// 而不是仅记录为意图。</para>
/// The gateway resolves the target with the same uniqueness rule the other MCP adapters use, dispatches
/// each verb to the host service that owns it, and never reports success it did not observe.
/// <para>网关按其它 MCP 适配层同样的唯一性规则解析目标，把每个动作分派给持有它的宿主服务，
/// 绝不报告未观察到的成功。</para>
/// </summary>
public sealed class DesktopFlashExecutionGateway : IFlashExecutionGateway
{
    private readonly DeviceMonitorService _monitor;
    private readonly IFlashService _flash;

    /// <summary>
    /// Builds the gateway over the process device monitor and the default flash service.
    /// <para>基于进程设备监视器与默认刷写服务构建网关。</para>
    /// </summary>
    public DesktopFlashExecutionGateway()
        : this(App.DeviceMonitor, FlashService.Default)
    {
    }

    /// <summary>
    /// Builds the gateway over the supplied services.
    /// <para>基于给定的服务构建网关。</para>
    /// </summary>
    /// <param name="monitor">Device monitor owning discovery and protocol sessions.
    /// <para>持有设备发现与协议会话的设备监视器。</para></param>
    /// <param name="flash">Flash service performing the device write.
    /// <para>执行设备写入的刷写服务。</para></param>
    public DesktopFlashExecutionGateway(DeviceMonitorService monitor, IFlashService flash)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _flash = flash ?? throw new ArgumentNullException(nameof(flash));
    }

    /// <summary>
    /// Executes one flash plan step against the real device.
    /// <para>对真实设备执行一次刷写计划步骤。</para>
    /// </summary>
    /// <param name="request">The step to run. <para>要执行的步骤。</para></param>
    /// <param name="progress">Optional progress sink; <see langword="null"/> discards it.
    /// <para>可选进度接收端；为 <see langword="null"/> 时丢弃。</para></param>
    /// <param name="cancellationToken">Cancels the device operation. <para>取消设备操作。</para></param>
    /// <returns>The host's outcome; never throws for a device failure.
    /// <para>宿主的执行结果；设备失败时不抛出。</para></returns>
    public async Task<FlashExecutionResult> ExecuteAsync(FlashExecutionRequest request,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var operation = request.Operation.Trim().ToLowerInvariant();
            switch (operation)
            {
                case "reboot":
                    {
                        var device = RequireUniqueDevice(request.Target);
                        progress?.Report($"Rebooting {Describe(device)} to {request.RebootMode ?? "system"}.");
                        await _monitor.RebootAsync(device, request.RebootMode ?? "system", cancellationToken)
                            .ConfigureAwait(false);
                        return new FlashExecutionResult(true,
                            $"Reboot of {Describe(device)} to {request.RebootMode ?? "system"} completed.");
                    }

                case "erase":
                    {
                        var device = RequireUniqueDevice(request.Target);
                        var partition = RequirePartition(request.Partition);
                        progress?.Report($"Erasing {partition} on {Describe(device)}.");
                        var erased = await _flash.ErasePartitionAsync(new DeviceTarget(device), partition,
                            Adapt(progress), cancellationToken).ConfigureAwait(false);
                        return new FlashExecutionResult(erased.Success, erased.Summary);
                    }

                case "flash":
                    {
                        var device = RequireUniqueDevice(request.Target);
                        var partition = RequirePartition(request.Partition);
                        if (string.IsNullOrWhiteSpace(request.ImagePath))
                        {
                            return new FlashExecutionResult(false,
                                "The flash plan must carry 'imagePath' for a flash step.");
                        }

                        progress?.Report($"Flashing {partition} from {request.ImagePath} to {Describe(device)}.");
                        var flashed = await _flash.FlashImageAsync(new DeviceTarget(device), partition,
                            request.ImagePath, Adapt(progress), cancellationToken).ConfigureAwait(false);
                        return new FlashExecutionResult(flashed.Success, flashed.Summary);
                    }

                default:
                    return new FlashExecutionResult(false,
                        $"The flash plan names an unknown operation '{request.Operation}';"
                        + " use flash, erase or reboot.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new FlashExecutionResult(false, ex.Message);
        }
    }

    /// <summary>
    /// Adapts the flash service's structured progress into the text progress an MCP caller observes.
    /// <para>把刷写服务的结构化进度适配成 MCP 调用方观察到的文本进度。</para>
    /// </summary>
    /// <param name="progress">The caller's text sink, or <see langword="null"/>.
    /// <para>调用方的文本接收端；可为 <see langword="null"/>。</para></param>
    /// <returns>A structured sink for the flash service, or <see langword="null"/> when nothing observes it.
    /// <para>供刷写服务使用的结构化接收端；无人观察时为 <see langword="null"/>。</para></returns>
    private static IProgress<FlashProgress>? Adapt(IProgress<string>? progress)
        => progress is null ? null : new FlashProgressTextAdapter(progress);

    private sealed class FlashProgressTextAdapter(IProgress<string> sink) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value)
        {
            var status = value.Status;
            var text = string.IsNullOrEmpty(status)
                ? $"{value.Percent}%"
                : $"{status} ({value.Percent}%)";
            sink.Report(text);
        }
    }

    private static string RequirePartition(string? partition)
        => string.IsNullOrWhiteSpace(partition)
            ? throw new InvalidOperationException("The flash plan must carry 'partition' for this step.")
            : partition.Trim();

    private static string Describe(DetectedDevice device)
        => string.IsNullOrWhiteSpace(device.Serial) ? device.Key : device.Serial;

    /// <summary>
    /// Selects the single scanned device the plan addresses, by serial or device key.
    /// <para>按序列号或设备键选出计划所指的唯一已扫描设备。</para>
    /// </summary>
    /// <param name="target">Serial or device key; blank requires exactly one connected device.
    /// <para>序列号或设备键；空白时要求恰好连接一台设备。</para></param>
    /// <returns>The selected device. <para>选中的设备。</para></returns>
    /// <exception cref="InvalidOperationException">No target was given and the candidates are not exactly one.
    /// <para>未给出目标且候选数量不恰好为一。</para></exception>
    /// <exception cref="IOException">No candidate matches the target, or several do.
    /// <para>没有候选匹配该目标，或匹配者不止一个。</para></exception>
    private DetectedDevice RequireUniqueDevice(string? target)
    {
        var devices = _monitor.Scan().Take(64).ToArray();
        if (string.IsNullOrWhiteSpace(target))
        {
            return devices.Length == 1
                ? devices[0]
                : throw new InvalidOperationException(
                    devices.Length == 0
                        ? "No device is connected, so the flash plan cannot run."
                        : "Several devices are connected; the plan must name its target.");
        }

        var matches = devices.Where(device =>
            string.Equals(device.Serial, target, StringComparison.Ordinal) ||
            string.Equals(device.Key, target, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length switch
        {
            0 => throw new IOException($"No connected device matches target '{target}'."),
            > 1 => throw new IOException($"Target '{target}' is ambiguous."),
            _ => matches[0]
        };
    }
}