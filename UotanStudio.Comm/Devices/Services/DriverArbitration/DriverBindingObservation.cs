namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

/// <summary>
/// A platform-neutral, read-only observation of the driver binding of one USB device instance.
/// <para>对一个 USB 设备实例驱动绑定的平台无关只读观测。</para>
/// </summary>
internal sealed record DriverBindingObservation
{
    /// <summary>Whether the platform probe could determine the binding at all.
    /// <para>平台探测是否确证地读到了绑定。</para></summary>
    internal bool ProbeSucceeded { get; init; }

    /// <summary>Whether a USB-serial driver occupies this exact device instance.
    /// <para>是否有 USB 转串口驱动占用这个精确设备实例。</para></summary>
    internal bool Occupied { get; init; }

    /// <summary>Exact platform identity of the observed instance.
    /// <para>被观测实例的精确平台标识。</para></summary>
    internal string? InstanceIdentity { get; init; }

    /// <summary>Instance-id tail segment or physical port chain that pins the port.
    /// <para>钉住端口的实例 ID 尾段或物理端口链。</para></summary>
    internal string? IdentityTail { get; init; }

    /// <summary>Observed kernel service or driver class name.
    /// <para>观测到的内核服务名或驱动类名。</para></summary>
    internal string? BindingService { get; init; }

    /// <summary>Observed INF name, where the platform exposes one.
    /// <para>观测到的 INF 名；平台暴露时填写。</para></summary>
    internal string? BindingInf { get; init; }

    /// <summary>Observed driver provider, where the platform exposes one.
    /// <para>观测到的驱动提供者；平台暴露时填写。</para></summary>
    internal string? BindingProvider { get; init; }

    /// <summary>Observed device class GUID, where the platform exposes one.
    /// <para>观测到的设备类 GUID；平台暴露时填写。</para></summary>
    internal string? BindingClassGuid { get; init; }

    /// <summary>All distinct ports associated with this exact device instance.
    /// <para>与该精确设备实例关联的全部去重端口。</para></summary>
    internal IReadOnlyList<string> CandidatePorts { get; init; } = [];

    /// <summary>Why the probe could not produce a usable answer.
    /// <para>探测未能给出可用结论的原因。</para></summary>
    internal string? FailureReason { get; init; }

    /// <summary>Records a probe that could not determine occupancy.
    /// <para>记录一次无法确定占用的探测。</para></summary>
    internal static DriverBindingObservation Unavailable(string reason) => new() { FailureReason = reason };

    /// <summary>Records a confirmed native (non-serial) binding of the exact instance.
    /// <para>记录对精确实例确认的原生（非串口）绑定。</para></summary>
    internal static DriverBindingObservation Native(string identity, string? tail, string? service, string? inf,
        string? provider, string? classGuid) => new()
        {
            ProbeSucceeded = true,
            InstanceIdentity = identity,
            IdentityTail = tail,
            BindingService = service,
            BindingInf = inf,
            BindingProvider = provider,
            BindingClassGuid = classGuid
        };

    /// <summary>Records a confirmed serial occupancy with zero or more exact ports.
    /// <para>记录确认的串口占用及其零个或多个精确端口。</para></summary>
    internal static DriverBindingObservation Serial(string identity, string? tail, string? service, string? inf,
        string? provider, string? classGuid, IReadOnlyList<string> ports, string? failureReason = null) => new()
        {
            ProbeSucceeded = true,
            Occupied = true,
            InstanceIdentity = identity,
            IdentityTail = tail,
            BindingService = service,
            BindingInf = inf,
            BindingProvider = provider,
            BindingClassGuid = classGuid,
            CandidatePorts = ports,
            FailureReason = failureReason
        };
}