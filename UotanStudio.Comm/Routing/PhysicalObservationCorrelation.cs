using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Routing;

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