using UotanStudio.Comm.Devices.Services.HandshakeEvidence;

namespace UotanStudio.Services.Devices;

/// <summary>Route used to reach a device during the HandshakeReady stage. <para>在 HandshakeReady 阶段访问设备的路由。</para></summary>
/// <para>HandshakeReady 阶段访问设备所使用的路由。</para>
public enum HandshakeRoute
{
    /// <summary>Direct USB, serial or UDP session owned by this process.
    /// <para>本进程持有的 USB、串口或 UDP 直连会话。</para>
    /// </summary>
    Direct,

    /// <summary>Local adb or hdc server session addressed by a transport identifier.
    /// <para>以传输标识寻址的本机 adb 或 hdc server 会话。</para>
    /// </summary>
    Server,
}

/// <summary>A single wire-level fact that can satisfy one minimal readiness criterion.
/// <para>可以满足一项最小就绪判据的单条线级事实。</para>
/// </summary>
public enum ProtocolHandshakeCriterion
{
    /// <summary>The ADB CNXN frame completed.
    /// <para>ADB CNXN 帧已完成。</para>
    /// </summary>
    CnxnCompleted,

    /// <summary>Exactly one ADB identity signature was observed; further keys are deferred.
    /// <para>只观测到一条 ADB 身份签名；其它密钥延后。</para>
    /// </summary>
    SingleIdentitySignature,

    /// <summary>The ADB peer announced that it is ready.
    /// <para>ADB 对端已宣布就绪。</para>
    /// </summary>
    PeerReady,

    /// <summary>An adb or hdc server answered OKAY for the transport.
    /// <para>adb 或 hdc server 对该传输回复了 OKAY。</para>
    /// </summary>
    TransportOkay,

    /// <summary>A direct HDC session reached state 4.
    /// <para>HDC 直连会话进入 state 4。</para>
    /// </summary>
    HdcState4,

    /// <summary>The HDC ChannelClose frame was observed after state 4.
    /// <para>在 state 4 之后观测到 HDC ChannelClose 帧。</para>
    /// </summary>
    ChannelClose,

    /// <summary>A valid hdc server greeting was received.
    /// <para>收到了有效的 hdc server 问候帧。</para>
    /// </summary>
    ValidGreeting,

    /// <summary>The endpoint was classified into a boot protocol.
    /// <para>端点已被分类为某种启动协议。</para>
    /// </summary>
    Classified,

    /// <summary>A lease is held on the transient endpoint.
    /// <para>已在该短暂端点上持有租约。</para>
    /// </summary>
    LeaseHeld,

    /// <summary>A HELLO fact from a previous or cached EDL exchange is available.
    /// <para>既有或缓存的 EDL HELLO 事实可用。</para>
    /// </summary>
    CachedHello,

    /// <summary>The MTK VCOM port is exclusively owned by this handshake.
    /// <para>MTK VCOM 端口已被本次握手独占。</para>
    /// </summary>
    PortExclusive,

    /// <summary>The MTK inverse-code synchronisation byte was answered.
    /// <para>MTK 反码同步字节已得到应答。</para>
    /// </summary>
    InverseSync,

    /// <summary>The UNISOC stage is known and differs from <c>None</c>.
    /// <para>紫光展锐阶段已知且不为 <c>None</c>。</para>
    /// </summary>
    StageKnown,

    /// <summary>The first UNISOC packet was acknowledged.
    /// <para>紫光展锐首包已收到 ACK。</para>
    /// </summary>
    FirstPacketAck,

    /// <summary>The RKDL PID and bcdUSB pair was resolved from descriptors.
    /// <para>RKDL 的 PID 与 bcdUSB 组合已由描述符解析。</para>
    /// </summary>
    PidBcdUsbResolved,

    /// <summary>The fastboot USB interface was claimed by this process.
    /// <para>fastboot USB 接口已被本进程认领。</para>
    /// </summary>
    InterfaceClaimed,

    /// <summary>The FB01 fastboot marker was observed.
    /// <para>已观测到 FB01 fastboot 标记。</para>
    /// </summary>
    Fb01Observed,

    /// <summary>The fastboot-over-UDP Init exchange completed.
    /// <para>UDP fastboot 的 Init 交互已完成。</para>
    /// </summary>
    UdpInit,
}

/// <summary>Pure, device-independent snapshot of the facts observed during a handshake.
/// <para>握手期间观测到的事实的纯数据快照，不依赖设备。</para>
/// </summary>
/// <param name="CnxnCompleted">Whether the ADB CNXN frame completed. <para>ADB CNXN 帧是否完成。</para></param>
/// <param name="IdentitySignatures">Number of ADB identity signatures seen so far. <para>至此看到的 ADB 身份签名数量。</para></param>
/// <param name="PeerReady">Whether the ADB peer announced ready. <para>ADB 对端是否已宣布就绪。</para></param>
/// <param name="TransportOkay">Whether the server answered OKAY. <para>server 是否回复了 OKAY。</para></param>
/// <param name="HdcState4">Whether direct HDC reached state 4. <para>HDC 直连是否进入 state 4。</para></param>
/// <param name="ChannelClose">Whether the HDC ChannelClose frame arrived. <para>HDC ChannelClose 帧是否到达。</para></param>
/// <param name="ValidGreeting">Whether the hdc server greeting was valid. <para>hdc server 问候帧是否有效。</para></param>
/// <param name="Classified">Whether the endpoint was classified. <para>端点是否已分类。</para></param>
/// <param name="LeaseHeld">Whether a lease is held. <para>是否已持有租约。</para></param>
/// <param name="CachedHello">Whether a cached HELLO fact exists. <para>是否存在缓存的 HELLO 事实。</para></param>
/// <param name="PortExclusive">Whether the COM port is exclusive. <para>串口是否已独占。</para></param>
/// <param name="InverseSync">Whether the inverse-code sync answered. <para>反码同步是否已应答。</para></param>
/// <param name="StageKnown">Whether the UNISOC stage is not <c>None</c>. <para>紫光展锐阶段是否不为 <c>None</c>。</para></param>
/// <param name="FirstPacketAck">Whether the first packet was acknowledged. <para>首包是否已被 ACK。</para></param>
/// <param name="PidBcdUsbResolved">Whether PID and bcdUSB were resolved. <para>PID 与 bcdUSB 是否已解析。</para></param>
/// <param name="InterfaceClaimed">Whether the fastboot interface was claimed. <para>fastboot 接口是否已认领。</para></param>
/// <param name="Fb01Observed">Whether FB01 was observed. <para>是否已观测到 FB01。</para></param>
/// <param name="UdpInit">Whether UDP Init completed. <para>UDP Init 是否完成。</para></param>
public sealed record ProtocolHandshakeEvidence(
    bool CnxnCompleted = false,
    int IdentitySignatures = 0,
    bool PeerReady = false,
    bool TransportOkay = false,
    bool HdcState4 = false,
    bool ChannelClose = false,
    bool ValidGreeting = false,
    bool Classified = false,
    bool LeaseHeld = false,
    bool CachedHello = false,
    bool PortExclusive = false,
    bool InverseSync = false,
    bool StageKnown = false,
    bool FirstPacketAck = false,
    bool PidBcdUsbResolved = false,
    bool InterfaceClaimed = false,
    bool Fb01Observed = false,
    bool UdpInit = false)
{
    /// <summary>Reports whether one criterion is satisfied by this snapshot.
    /// <para>报告本快照是否满足某一项判据。</para>
    /// </summary>
    /// <param name="criterion">The criterion to check. <para>要检查的判据。</para></param>
    /// <returns><see langword="true"/> when the criterion is satisfied. <para>满足判据时为 <see langword="true"/>。</para></returns>
    public bool Satisfies(ProtocolHandshakeCriterion criterion) => criterion switch
    {
        ProtocolHandshakeCriterion.CnxnCompleted => CnxnCompleted,
        ProtocolHandshakeCriterion.SingleIdentitySignature => IdentitySignatures == 1,
        ProtocolHandshakeCriterion.PeerReady => PeerReady,
        ProtocolHandshakeCriterion.TransportOkay => TransportOkay,
        ProtocolHandshakeCriterion.HdcState4 => HdcState4,
        ProtocolHandshakeCriterion.ChannelClose => ChannelClose,
        ProtocolHandshakeCriterion.ValidGreeting => ValidGreeting,
        ProtocolHandshakeCriterion.Classified => Classified,
        ProtocolHandshakeCriterion.LeaseHeld => LeaseHeld,
        ProtocolHandshakeCriterion.CachedHello => CachedHello,
        ProtocolHandshakeCriterion.PortExclusive => PortExclusive,
        ProtocolHandshakeCriterion.InverseSync => InverseSync,
        ProtocolHandshakeCriterion.StageKnown => StageKnown,
        ProtocolHandshakeCriterion.FirstPacketAck => FirstPacketAck,
        ProtocolHandshakeCriterion.PidBcdUsbResolved => PidBcdUsbResolved,
        ProtocolHandshakeCriterion.InterfaceClaimed => InterfaceClaimed,
        ProtocolHandshakeCriterion.Fb01Observed => Fb01Observed,
        ProtocolHandshakeCriterion.UdpInit => UdpInit,
        _ => false,
    };

    /// <summary>
    /// Projects the read-only facts captured by the Comm evidence adapters into this host-side snapshot.
    /// <para>把 Comm 证据适配器捕获的只读事实投影为本宿主侧快照。</para>
    /// </summary>
    /// <param name="facts">Facts observed from descriptors or from an already-owned session.
    /// <para>从描述符或已持有的会话观测到的事实。</para></param>
    /// <returns>The equivalent evidence snapshot. <para>等价的证据快照。</para></returns>
    public static ProtocolHandshakeEvidence FromFacts(HandshakeEvidenceFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new ProtocolHandshakeEvidence(
            facts.CnxnCompleted, facts.IdentitySignatures, facts.PeerReady, facts.TransportOkay,
            facts.HdcState4, facts.ChannelClose, facts.ValidGreeting, facts.Classified, facts.LeaseHeld,
            facts.CachedHello, facts.PortExclusive, facts.InverseSync, facts.StageKnown, facts.FirstPacketAck,
            facts.PidBcdUsbResolved, facts.InterfaceClaimed, facts.Fb01Observed, facts.UdpInit);
    }
}

/// <summary>Declarative minimal HandshakeReady contract for one protocol and route.
/// <para>某一协议与路由的最小 HandshakeReady 契约，以声明式描述。</para>
/// </summary>
public interface IProtocolHandshakeProfile
{
    /// <summary>Protocol this profile describes. <para>本描述的协议。</para></summary>
    DeviceProtocolKind Protocol { get; }

    /// <summary>Route this profile describes. <para>本描述的路由。</para></summary>
    HandshakeRoute Route { get; }

    /// <summary>Stable diagnostic identifier. <para>稳定的诊断标识。</para></summary>
    string ProfileId { get; }

    /// <summary>Criteria that must all hold before HandshakeReady. <para>HandshakeReady 之前必须全部成立的判据。</para></summary>
    IReadOnlyList<ProtocolHandshakeCriterion> RequiredCriteria { get; }

    /// <summary>Alternative criterion sets; any one of them suffices when present.
    /// <para>备选判据集合；非空时满足其中任意一组即可。</para>
    /// </summary>
    IReadOnlyList<IReadOnlyList<ProtocolHandshakeCriterion>> AlternativeCriteria { get; }

    /// <summary>Heavy work that must not run on the 500 ms critical path.
    /// <para>不得在 500 ms 关键路径上执行的重工作。</para>
    /// </summary>
    IReadOnlyList<string> DeferredOperations { get; }

    /// <summary>Hard upper bound for the detached OperationReady stage.
    /// <para>独立 OperationReady 阶段的硬上限。</para>
    /// </summary>
    TimeSpan OperationBudget { get; }

    /// <summary>Evaluates minimal readiness against a pure evidence snapshot.
    /// <para>用纯证据快照评估最小就绪状态。</para>
    /// </summary>
    /// <param name="evidence">Facts observed by the transport adapter. <para>传输适配器观测到的事实。</para></param>
    /// <returns><see langword="true"/> when HandshakeReady may be published. <para>可以发布 HandshakeReady 时为 <see langword="true"/>。</para></returns>
    bool IsMinimallyReady(ProtocolHandshakeEvidence evidence);

    /// <summary>Describes the criteria in a localization-neutral form for diagnostics.
    /// <para>以便诊断的形式给出与本地化无关的判据描述。</para>
    /// </summary>
    /// <returns>The criterion expression. <para>判据表达式。</para></returns>
    string DescribeCriteria();
}

/// <summary>Immutable <see cref="IProtocolHandshakeProfile"/> implementation.
/// <para><see cref="IProtocolHandshakeProfile"/> 的不可变实现。</para>
/// </summary>
/// <param name="Protocol">Protocol kind. <para>协议类型。</para></param>
/// <param name="Route">Handshake route. <para>握手路由。</para></param>
/// <param name="ProfileId">Diagnostic identifier. <para>诊断标识。</para></param>
/// <param name="RequiredCriteria">Criteria that must all hold. <para>必须全部成立的判据。</para></param>
/// <param name="AlternativeCriteria">Alternative criterion sets. <para>备选判据集合。</para></param>
/// <param name="DeferredOperations">Work deferred to OperationReady. <para>延后到 OperationReady 的工作。</para></param>
/// <param name="OperationBudget">Hard bound of the OperationReady stage. <para>OperationReady 阶段的硬上限。</para></param>
public sealed record ProtocolHandshakeProfile(
    DeviceProtocolKind Protocol,
    HandshakeRoute Route,
    string ProfileId,
    IReadOnlyList<ProtocolHandshakeCriterion> RequiredCriteria,
    IReadOnlyList<IReadOnlyList<ProtocolHandshakeCriterion>> AlternativeCriteria,
    IReadOnlyList<string> DeferredOperations,
    TimeSpan OperationBudget) : IProtocolHandshakeProfile
{
    /// <inheritdoc/>
    public bool IsMinimallyReady(ProtocolHandshakeEvidence evidence)
        => RequiredCriteria.All(criterion => evidence.Satisfies(criterion))
            && (AlternativeCriteria.Count == 0
                || AlternativeCriteria.Any(set => set.All(criterion => evidence.Satisfies(criterion))));

    /// <inheritdoc/>
    public string DescribeCriteria()
    {
        var groups = new List<string>();
        if (RequiredCriteria.Count > 0)
        {
            groups.Add(Format(RequiredCriteria));
        }

        groups.AddRange(AlternativeCriteria.Select(Format));
        return string.Join("|", groups);
    }

    private static string Format(IEnumerable<ProtocolHandshakeCriterion> criteria)
        => string.Join("+", criteria.OrderBy(criterion => criterion).Select(criterion => criterion.ToString()));
}

/// <summary>Canonical minimal HandshakeReady profiles for the seven protocol families.
/// <para>七类协议的标准最小 HandshakeReady 判据集合。</para>
/// </summary>
public static class ProtocolHandshakeProfiles
{
    private static readonly IReadOnlyList<string> CommonDeferred =
    [
        "resource upload",
        "authorization prompt",
        "key generation",
        "getvar",
        "re-enumeration",
    ];

    private static readonly TimeSpan DefaultOperationBudget = TimeSpan.FromSeconds(30);

    /// <summary>Direct ADB: CNXN plus exactly one identity signature plus peerReady.
    /// <para>直连 ADB：CNXN 加单条身份签名再加 peerReady。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile AdbDirect = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Adb, HandshakeRoute.Direct, "adb.direct",
        [ProtocolHandshakeCriterion.CnxnCompleted, ProtocolHandshakeCriterion.SingleIdentitySignature,
            ProtocolHandshakeCriterion.PeerReady],
        [], CommonDeferred, DefaultOperationBudget);

    /// <summary>ADB server: a transport OKAY is the whole minimal contract.
    /// <para>ADB server：transport OKAY 即为全部最小契约。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile AdbServer = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Adb, HandshakeRoute.Server, "adb.server",
        [ProtocolHandshakeCriterion.TransportOkay], [], CommonDeferred, DefaultOperationBudget);

    /// <summary>Direct HDC: state 4 followed by ChannelClose.
    /// <para>HDC 直连：state 4 后跟 ChannelClose。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile HdcDirect = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Hdc, HandshakeRoute.Direct, "hdc.direct",
        [ProtocolHandshakeCriterion.HdcState4, ProtocolHandshakeCriterion.ChannelClose],
        [], [.. CommonDeferred, "hdc file receive"], DefaultOperationBudget);

    /// <summary>HDC server: a valid greeting only.
    /// <para>HDC server：仅需有效问候帧。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile HdcServer = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Hdc, HandshakeRoute.Server, "hdc.server",
        [ProtocolHandshakeCriterion.ValidGreeting], [], CommonDeferred, DefaultOperationBudget);

    /// <summary>EDL: classification, a held lease and a cached HELLO fact; FDL uploads are deferred.
    /// <para>EDL：分类、租约与缓存 HELLO 事实；FDL 上传一律延后。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile Edl = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Edl, HandshakeRoute.Direct, "edl",
        [ProtocolHandshakeCriterion.Classified, ProtocolHandshakeCriterion.LeaseHeld,
            ProtocolHandshakeCriterion.CachedHello],
        [], [.. CommonDeferred, "programmer upload", "FDL1", "FDL2"], TimeSpan.FromSeconds(60));

    /// <summary>MTK VCOM: exclusive port plus inverse-code sync; the identity query is deferred.
    /// <para>MTK VCOM：端口独占加反码同步；身份查询延后。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile MtkVcom = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Mtk, HandshakeRoute.Direct, "mtk.vcom",
        [ProtocolHandshakeCriterion.PortExclusive, ProtocolHandshakeCriterion.InverseSync],
        [], [.. CommonDeferred, "identity query"], DefaultOperationBudget);

    /// <summary>UNISOC COM: a known non-None stage plus the first-packet ACK.
    /// <para>UNISOC COM：阶段非 None 且首包已 ACK。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile UnisocCom = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Unisoc, HandshakeRoute.Direct, "unisoc.com",
        [ProtocolHandshakeCriterion.StageKnown, ProtocolHandshakeCriterion.FirstPacketAck],
        [], [.. CommonDeferred, "FDL1", "FDL2"], TimeSpan.FromSeconds(60));

    /// <summary>RKDL: classification plus PID/bcdUSB resolution.
    /// <para>RKDL：分类加 PID/bcdUSB 判定。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile Rkdl = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Rkdl, HandshakeRoute.Direct, "rkdl",
        [ProtocolHandshakeCriterion.Classified, ProtocolHandshakeCriterion.PidBcdUsbResolved],
        [], CommonDeferred, DefaultOperationBudget);

    /// <summary>Fastboot: interface claim, FB01, or UDP Init, whichever the endpoint supports.
    /// <para>Fastboot：接口认领、FB01 或 UDP Init，按端点实际支持的一种。</para>
    /// </summary>
    public static readonly IProtocolHandshakeProfile Fastboot = new ProtocolHandshakeProfile(
        DeviceProtocolKind.Fastboot, HandshakeRoute.Direct, "fastboot",
        [],
        [
            [ProtocolHandshakeCriterion.InterfaceClaimed],
            [ProtocolHandshakeCriterion.Fb01Observed],
            [ProtocolHandshakeCriterion.UdpInit],
        ],
        [.. CommonDeferred, "flash command"], DefaultOperationBudget);

    /// <summary>All canonical profiles, grouped by protocol family.
    /// <para>全部标准判据，按协议族分组。</para>
    /// </summary>
    public static IReadOnlyList<IProtocolHandshakeProfile> All { get; } =
    [
        AdbDirect, AdbServer, HdcDirect, HdcServer, Edl, MtkVcom, UnisocCom, Rkdl, Fastboot,
    ];

    /// <summary>Resolves the profile for a protocol and route, or <see langword="null"/> when none applies.
    /// <para>按协议与路由解析判据；不适用时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="protocol">Classified protocol. <para>已分类的协议。</para></param>
    /// <param name="route">Handshake route. <para>握手路由。</para></param>
    /// <returns>The matching profile or <see langword="null"/>. <para>匹配的判据或 <see langword="null"/>。</para></returns>
    public static IProtocolHandshakeProfile? Resolve(DeviceProtocolKind protocol, HandshakeRoute route)
    {
        foreach (var profile in All)
        {
            if (profile.Protocol == protocol && profile.Route == route)
            {
                return profile;
            }
        }

        return null;
    }
}