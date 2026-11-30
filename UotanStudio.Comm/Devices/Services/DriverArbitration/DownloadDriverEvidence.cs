using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

/// <summary>
/// The transport a download endpoint may use after driver occupancy has been probed.
/// <para>探测驱动占用之后，下载端点允许使用的传输路径。</para>
/// </summary>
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

/// <summary>
/// How strong the evidence behind a driver-arbitration decision is.
/// <para>驱动仲裁决策所依据证据的强弱等级。</para>
/// </summary>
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

/// <summary>
/// The read-only evidence collected before a download transport is opened. Nothing here installs or
/// changes a driver; the binding fields are observations of the running platform only.
/// <para>打开下载传输之前收集的只读证据。这里的一切都不安装或修改驱动；绑定字段只是对当前平台的观测。</para>
/// </summary>
internal sealed record DownloadDriverEvidence
{
    /// <summary>Protocol tag carried by the endpoint, normalized to lower case.
    /// <para>端点携带的协议标记，已规范化为小写。</para></summary>
    internal string? Protocol { get; init; }

    /// <summary>Protocol classified from the VID/PID and interface triple, independently of the endpoint tag.
    /// <para>仅由 VID/PID 与接口三元组分类出的协议，独立于端点标记。</para></summary>
    internal string? ClassifiedProtocol { get; init; }

    /// <summary>USB vendor id used for the classification. <para>用于分类的 USB 厂商 ID。</para></summary>
    internal ushort VendorId { get; init; }

    /// <summary>USB product id used for the classification. <para>用于分类的 USB 产品 ID。</para></summary>
    internal ushort ProductId { get; init; }

    /// <summary>Exact platform identity of the probed device: PnP instance id, sysfs path or IOKit registry id.
    /// <para>被探测设备的精确平台标识：PnP 实例 ID、sysfs 路径或 IOKit 注册表 ID。</para></summary>
    internal string? InstanceIdentity { get; init; }

    /// <summary>Instance-id tail segment or physical port chain used to pin the serial port.
    /// <para>用于钉住串口的实例 ID 尾段或物理端口链。</para></summary>
    internal string? IdentityTail { get; init; }

    /// <summary>Kernel service or driver class that owns the device.
    /// <para>占用该设备的内核服务名或驱动类名。</para></summary>
    internal string? BindingService { get; init; }

    /// <summary>INF that backs the observed binding, when the platform exposes one.
    /// <para>观测绑定所使用的 INF；平台暴露该信息时填写。</para></summary>
    internal string? BindingInf { get; init; }

    /// <summary>Provider recorded on the observed binding, when the platform exposes one.
    /// <para>观测绑定上记录的提供者；平台暴露该信息时填写。</para></summary>
    internal string? BindingProvider { get; init; }

    /// <summary>Device class GUID of the observed binding, when the platform exposes one.
    /// <para>观测绑定的设备类 GUID；平台暴露该信息时填写。</para></summary>
    internal string? BindingClassGuid { get; init; }

    /// <summary>The single exact port name when <see cref="Decision"/> is <see cref="DownloadDriverRoute.Serial"/>.
    /// <para>决策为 <see cref="DownloadDriverRoute.Serial"/> 时的唯一精确端口名。</para></summary>
    internal string? PortName { get; init; }

    /// <summary>Every distinct port the platform associated with this endpoint.
    /// <para>平台为该端点关联的全部去重端口。</para></summary>
    internal IReadOnlyList<string> CandidatePorts { get; init; } = [];

    /// <summary>Strength of the evidence behind the decision.
    /// <para>决策所依据证据的等级。</para></summary>
    internal DownloadDriverEvidenceLevel EvidenceLevel { get; init; }

    /// <summary>Why arbitration failed closed; <see langword="null"/> for a successful probe.
    /// <para>fail-closed 的原因；探测成功时为 <see langword="null"/>。</para></summary>
    internal string? FailureReason { get; init; }

    /// <summary>The only transport the opener is allowed to use for this endpoint.
    /// <para>开启器对此端点唯一允许使用的传输。</para></summary>
    internal DownloadDriverRoute Decision { get; init; }
}

/// <summary>
/// Decides, before any transport is opened, whether a download endpoint must use native USB or the exact
/// serial port that owns it. Evidence that is missing, contradictory or ambiguous always fails closed.
/// <para>在打开任何传输之前判定下载端点必须使用原生 USB，还是使用占用它的精确串口。证据缺失、矛盾或多义时一律
/// fail-closed。</para>
/// </summary>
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