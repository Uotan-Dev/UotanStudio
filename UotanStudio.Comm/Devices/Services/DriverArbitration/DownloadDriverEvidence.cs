using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

internal enum DownloadDriverRoute
{
    /// <summary>No vendor USB-serial driver owns the endpoint; open the native USB interface.
    /// <para>没有厂商 USB 转串口驱动占用该端点；打开原生 USB 接口。</para></summary>
    Usb,

    /// <summary>One exact serial port owns the endpoint; lease that port exclusively.
    /// <para>有且只有一个精确串口占用该端点；独占租用该端口。</para></summary>
    Serial,

    /// <summary>Occupancy is present but not provably resolvable; never open any transport.
    /// <para>存在占用但无法确证地定位；绝不打开任何传输。</para></summary>
    FailClosed
}

internal enum DownloadDriverEvidenceLevel
{
    /// <summary>No platform probe was applicable to this endpoint.
    /// <para>没有适用于该端点的平台探测。</para></summary>
    None,

    /// <summary>The exact device instance binding was read but no serial port was found.
    /// <para>已读取精确设备实例的驱动绑定，但未发现串口。</para></summary>
    BindingObserved,

    /// <summary>A single exact port was resolved from the instance tail or the physical port chain.
    /// <para>已由实例 ID 尾段或物理端口链解析出唯一的精确端口。</para></summary>
    PortResolved,

    /// <summary>More than one port matched the endpoint; arbitration must fail closed.
    /// <para>有多个端口匹配该端点；仲裁必须 fail-closed。</para></summary>
    Ambiguous
}

internal sealed record DownloadDriverEvidence
{
    internal string? Protocol { get; init; }

    internal string? ClassifiedProtocol { get; init; }

    internal ushort VendorId { get; init; }

    internal ushort ProductId { get; init; }

    internal string? InstanceIdentity { get; init; }

    internal string? IdentityTail { get; init; }

    internal string? BindingService { get; init; }

    internal string? BindingInf { get; init; }

    internal string? BindingProvider { get; init; }

    internal string? BindingClassGuid { get; init; }

    internal string? PortName { get; init; }

    internal IReadOnlyList<string> CandidatePorts { get; init; } = [];

    internal DownloadDriverEvidenceLevel EvidenceLevel { get; init; }

    internal string? FailureReason { get; init; }

    internal DownloadDriverRoute Decision { get; init; }
}

internal interface IDownloadDriverArbiter
{
    /// <summary>Probes driver occupancy read-only and returns the decision with its evidence.
    /// <para>只读探测驱动占用，返回决策及其证据。</para></summary>
    /// <param name="protocol">Protocol tag reported by discovery. <para>发现源上报的协议标记。</para></param>
    /// <param name="usb">Exact USB identity of the endpoint. <para>端点的精确 USB 身份。</para></param>
    /// <param name="cancellationToken">Cancels the probe. <para>取消探测。</para></param>
    /// <returns>The evidence-backed decision. <para>带证据的决策。</para></returns>
    DownloadDriverEvidence Arbitrate(string? protocol, UsbEndpointDetails usb, CancellationToken cancellationToken);
}