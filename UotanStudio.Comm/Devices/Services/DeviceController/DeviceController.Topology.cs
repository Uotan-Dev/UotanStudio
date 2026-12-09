using System.Diagnostics;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// L4 bus-topology surface: exposes platform-selected USB device-tree reads to the service layer so
/// hosts need not name <c>CommKit</c> or any P/Invoke. The tree shape is unified by the shared
/// <see cref="UsbTopologyTree"/>; each backend only reads the flat nodes its own platform offers.
/// <para>L4 总线拓扑面：向服务层暴露按平台选择的 USB 设备树读取，使宿主无需直接命名
/// <c>CommKit</c> 或任何 P/Invoke。树形状由共享的 <see cref="UsbTopologyTree"/> 统一，
/// 各后端只负责读取自己平台的扁平节点。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// The topology backends that can currently deliver data on this machine.
    /// <para>当前机器上确实能给出数据的拓扑后端。</para>
    /// </summary>
    /// <value>
    /// Available backends in preference order; empty when no backend can run.
    /// <para>按优先级排列的可用后端；无后端可运行时为空。</para>
    /// </value>
    public static IReadOnlyList<UsbTopologyBackendKind> AvailableTopologyBackends { get; } =
        [
            .. Enum.GetValues<UsbTopologyBackendKind>()
                .Where(kind => ProviderFor(kind) is { IsAvailable: true })
        ];

    /// <summary>
    /// Reads the system USB bus topology.
    /// <para>读取系统 USB 总线拓扑。</para>
    /// </summary>
    /// <param name="backend">
    /// Explicit backend selection; <see langword="null"/> prefers the platform-native backend.
    /// <para>显式后端；为 <see langword="null"/> 时优先平台原生后端。</para>
    /// </param>
    /// <returns>
    /// The topology result, or <see langword="null"/> when the requested or selected backend cannot run.
    /// <para>拓扑结果；请求或选中的后端无法运行时返回 <see langword="null"/>。</para>
    /// </returns>
    public UsbTopologyResult? ReadUsbTopology(UsbTopologyBackendKind? backend = null)
    {
        if (ResolveTopologyProvider(backend) is not { } provider)
        {
            return null;
        }

        var started = Stopwatch.GetTimestamp();
        var nodes = provider.ReadFlatNodes().Select(UsbTopologyNodes.Create).ToArray();
        var elapsed = Stopwatch.GetElapsedTime(started);
        return new UsbTopologyResult(provider.Capabilities, UsbTopologyTree.Build(nodes), nodes, elapsed);
    }

    /// <summary>
    /// Reports what a backend can fill, whether or not it can run here.
    /// <para>给出某后端可填充的范围，无论它能否在本机运行。</para>
    /// </summary>
    /// <param name="backend">
    /// The backend to describe. <para>要描述的后端。</para>
    /// </param>
    /// <returns>
    /// The capability set. <para>能力集合。</para>
    /// </returns>
    public static UsbTopologyCapabilities TopologyCapabilities(UsbTopologyBackendKind backend)
        => ProviderFor(backend)!.Capabilities;

    private static IUsbTopologyProvider? ResolveTopologyProvider(UsbTopologyBackendKind? backend)
    {
        if (backend is { } requested)
        {
            return ProviderFor(requested) is { IsAvailable: true } provider ? provider : null;
        }

        foreach (var candidate in PreferredTopologyBackends())
        {
            if (ProviderFor(candidate) is { IsAvailable: true } provider)
            {
                return provider;
            }
        }

        return null;
    }

    private static IEnumerable<UsbTopologyBackendKind> PreferredTopologyBackends()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return UsbTopologyBackendKind.WindowsPnp;
        }
        else if (OperatingSystem.IsLinux())
        {
            yield return UsbTopologyBackendKind.LinuxSysfs;
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return UsbTopologyBackendKind.MacOSIoRegistry;
        }
    }

    private static IUsbTopologyProvider? ProviderFor(UsbTopologyBackendKind backend) => backend switch
    {
        UsbTopologyBackendKind.WindowsPnp => OperatingSystem.IsWindows() ? WindowsUsbTopologyProvider.Instance : null,
        UsbTopologyBackendKind.LinuxSysfs => OperatingSystem.IsLinux() ? LinuxSysfsTopologyProvider.Instance : null,
        UsbTopologyBackendKind.MacOSIoRegistry => OperatingSystem.IsMacOS() ? MacIoRegistryTopologyProvider.Instance : null,
        _ => null
    };

    /// <summary>
    /// Decides whether an endpoint belongs to the physical USB device that was removed (or whose
    /// metadata changed). Correlation runs through <see cref="CorrelatePhysicalObservation"/> with
    /// container id first and usable physical-port path second; the OS device path is consulted only
    /// when that correlation is indeterminate, because bus/device paths are recycled by the OS.
    /// <para>判定某端点是否对应被移除（或元数据变化）的那台物理 USB 设备。优先使用
    /// <see cref="CorrelatePhysicalObservation"/>：容器 ID 优先、可用物理端口链次之；容器 ID 与
    /// 端口链都缺失时才回退 OS 设备路径，因为总线/设备路径会被操作系统回收复用。</para>
    /// </summary>
    /// <param name="endpoint">The leased endpoint to test.<para>待判定的已租用端点。</para></param>
    /// <param name="removedDevice">The device reported by the OS.<para>操作系统上报的设备。</para></param>
    /// <returns><see langword="true"/> when the endpoint belongs to that hardware.
    /// <para>端点属于该硬件时为 <see langword="true"/>。</para></returns>
    internal static bool MatchesRemovedDevice(DeviceEndpoint endpoint, UsbDeviceInfo removedDevice)
    {
        if (CorrelatePhysicalObservation(endpoint.UsbInfo, removedDevice) is { } correlated)
        {
            return correlated;
        }

        var path = endpoint.Usb?.Path;
        return !string.IsNullOrEmpty(path)
            && string.Equals(path, removedDevice.DevicePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Correlates two USB observations using container-id evidence first and physical-port-path
    /// evidence second. VID/PID, enumeration order and list position are never consulted; an
    /// indeterminate verdict is left to the caller so identity is never guessed.
    /// <para>先按容器 ID、再按物理端口链关联两份 USB 观测。绝不参考 VID/PID、枚举顺序或列表位置；
    /// 无法判定时将结果留给调用方，绝不猜测身份。</para>
    /// </summary>
    /// <param name="observed">The observation recorded on an endpoint.<para>端点上记录的观测。</para></param>
    /// <param name="candidate">The other observation.<para>另一份观测。</para></param>
    /// <returns><see langword="true"/>/<see langword="false"/> for a decisive verdict, or
    /// <see langword="null"/> when evidence is missing.
    /// <para>证据充分时返回 <see langword="true"/> 或 <see langword="false"/>；证据缺失时为 <see langword="null"/>。</para></returns>
    internal static bool? CorrelatePhysicalObservation(UsbDeviceInfo? observed, UsbDeviceInfo? candidate)
    {
        if (observed is null || candidate is null ||
            PhysicalDeviceIdentity.From(observed) is not { } first ||
            PhysicalDeviceIdentity.From(candidate) is not { } second)
        {
            return null;
        }

        return first.CorrelatesWith(second) switch
        {
            DeviceCorrelationResult.Same => true,
            DeviceCorrelationResult.Different => false,
            _ => null,
        };
    }
}