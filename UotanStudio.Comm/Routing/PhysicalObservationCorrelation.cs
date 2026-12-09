using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Routing;

/// <summary>
/// Correlates two USB observations using container-id evidence first and physical-port-path evidence second.
/// VID/PID, enumeration order and list position are never consulted; an indeterminate verdict is left to the
/// caller so identity is never guessed.
/// <para>先按容器 ID、再按物理端口链关联两份 USB 观测。绝不参考 VID/PID、枚举顺序或列表位置；无法判定时将结果留给
/// 调用方，绝不猜测身份。</para>
/// </summary>
/// <remarks>
/// Route conflict detection needs this verdict, so it lives in the routing leaf beside <see cref="RouteEpoch"/>.
/// Only the observed contract types are consulted, which keeps the routing leaf free of a device-layer import.
/// <para>路由冲突判定需要该结论，因此它与 <see cref="RouteEpoch"/> 一起位于路由叶子。判定只查阅契约层的观测类型，
/// 使路由叶子无需导入设备层。</para>
/// </remarks>
internal static class PhysicalObservationCorrelation
{
    /// <summary>
    /// Correlates two USB observations.
    /// <para>关联两份 USB 观测。</para>
    /// </summary>
    /// <param name="observed">The observation recorded on an endpoint. <para>端点上记录的观测。</para></param>
    /// <param name="candidate">The other observation. <para>另一份观测。</para></param>
    /// <returns><see langword="true"/>/<see langword="false"/> for a decisive verdict, or <see langword="null"/>
    /// when evidence is missing. <para>证据充分时返回 <see langword="true"/> 或 <see langword="false"/>；证据缺失时
    /// 为 <see langword="null"/>。</para></returns>
    internal static bool? Correlate(UsbDeviceInfo? observed, UsbDeviceInfo? candidate)
    {
        if (observed is null || candidate is null)
        {
            return null;
        }

        if (observed.ContainerId is { } left && candidate.ContainerId is { } right)
        {
            return left == right;
        }

        var leftPort = UsablePortPath(observed.PhysicalPortPath);
        var rightPort = UsablePortPath(candidate.PhysicalPortPath);
        if (leftPort is not null && rightPort is not null)
        {
            return string.Equals(leftPort, rightPort, StringComparison.OrdinalIgnoreCase);
        }

        return null;
    }

    private static string? UsablePortPath(string? path)
        => path is { Length: > 0 } value && !value.Any(char.IsControl) ? value : null;
}