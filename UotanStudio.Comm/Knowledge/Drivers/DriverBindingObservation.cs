namespace UotanStudio.Comm.Knowledge.Drivers;

internal sealed record DriverBindingObservation
{
    internal bool ProbeSucceeded { get; init; }

    internal bool Occupied { get; init; }

    internal string? InstanceIdentity { get; init; }

    internal string? IdentityTail { get; init; }

    internal string? BindingService { get; init; }

    internal string? BindingInf { get; init; }

    internal string? BindingProvider { get; init; }

    internal string? BindingClassGuid { get; init; }

    internal IReadOnlyList<string> CandidatePorts { get; init; } = [];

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