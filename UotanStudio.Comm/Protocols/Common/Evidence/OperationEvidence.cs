namespace UotanStudio.Comm.Protocols.Common.Evidence;

/// <summary>
/// Describes the risk level of an operation that may change device state.
/// <para>描述可能改变设备状态的操作风险级别。</para>
/// </summary>
public enum DangerousOperationLevel
{
    /// <summary>Read-only observation with no device mutation.<para>不改变设备状态的只读观测。</para></summary>
    SafeRead = 0,
    /// <summary>Changes device mode or reboots it.<para>改变设备模式或重启设备。</para></summary>
    DeviceStateChange = 1,
    /// <summary>Writes a named partition.<para>写入命名分区。</para></summary>
    WritePartition = 2,
    /// <summary>Erases or formats a partition.<para>擦除或格式化分区。</para></summary>
    ErasePartition = 3,
    /// <summary>Writes a boot-chain component.<para>写入启动链组件。</para></summary>
    BootChainWrite = 4,
    /// <summary>Changes security or identity data.<para>修改安全或身份数据。</para></summary>
    SecurityOrIdentityWrite = 5,
    /// <summary>Writes an unresolved raw device range.<para>写入未解析的原始设备范围。</para></summary>
    RawDeviceWrite = 6
}

/// <summary>
/// Correlates one device operation with its plan, command and protocol evidence.
/// <para>将一次设备操作与其计划、命令和协议证据关联起来。</para>
/// </summary>
public sealed record OperationEvidence
{
    /// <summary>Gets the stable operation evidence identifier.<para>获取稳定的操作证据标识。</para></summary>
    public required string EvidenceId { get; init; }

    /// <summary>Gets the device endpoint identity used by the operation.<para>获取操作使用的设备端点身份。</para></summary>
    public required string Device { get; init; }

    /// <summary>Gets the protocol identifier.<para>获取协议标识。</para></summary>
    public required string Protocol { get; init; }

    /// <summary>Gets the operation risk level.<para>获取操作风险级别。</para></summary>
    public DangerousOperationLevel RiskLevel { get; init; }

    /// <summary>Gets the optional session identifier.<para>获取可选的会话标识。</para></summary>
    public string? SessionId { get; init; }

    /// <summary>Gets the optional plan digest.<para>获取可选的计划摘要。</para></summary>
    public string? PlanSha256Hex { get; init; }

    /// <summary>Gets the optional command summary without secrets.<para>获取不含秘密的可选命令摘要。</para></summary>
    public string? CommandSummary { get; init; }

    /// <summary>Gets the ordered protocol observations.<para>获取按顺序排列的协议观测。</para></summary>
    public IReadOnlyList<ProtocolEvidence> ProtocolEvidence { get; init; } = [];

    /// <summary>Gets the UTC completion time when known.<para>获取已知的 UTC 完成时间。</para></summary>
    public DateTimeOffset? CompletedAtUtc { get; init; }

    /// <summary>Gets whether the operation reached a terminal committed state.<para>获取操作是否达到终态提交状态。</para></summary>
    public bool Committed { get; init; }

    /// <summary>Gets whether a recovery point is available.<para>获取是否存在恢复点。</para></summary>
    public bool HasRecoveryPoint { get; init; }
}

/// <summary>
/// Records the terminal result of a device operation without replacing protocol-specific results.
/// <para>记录设备操作终态结果，同时不替换协议专属结果。</para>
/// </summary>
public sealed record OperationResult
{
    /// <summary>Gets the operation evidence.<para>获取操作证据。</para></summary>
    public required OperationEvidence Evidence { get; init; }

    /// <summary>Gets the terminal outcome.<para>获取终态结果。</para></summary>
    public CommandOutcomeKind Outcome { get; init; }

    /// <summary>Gets a stable error code when the operation failed.<para>获取失败时的稳定错误码。</para></summary>
    public string? ErrorCode { get; init; }

    /// <summary>Gets a bounded diagnostic detail for logs or diagnostics.<para>获取用于日志或诊断的有界诊断详情。</para></summary>
    public string? DiagnosticDetail { get; init; }
}