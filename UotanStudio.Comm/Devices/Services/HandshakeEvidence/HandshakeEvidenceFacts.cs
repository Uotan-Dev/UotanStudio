namespace UotanStudio.Comm.Devices.Services.HandshakeEvidence;

/// <summary>
/// A protocol-neutral, purely read-only set of facts observed around a minimal handshake.
/// <para>围绕最小握手观测到的、与协议无关的纯只读事实集合。</para>
/// </summary>
/// <remarks>
/// Nothing in this record opens a transport, sends a byte or mutates a session. Facts are filled by
/// <see cref="HandshakeEvidenceAdapters"/> from descriptors or from sessions a caller already owns; a fact
/// left at its default means "not observed", never "proven false".
/// <para>本记录不打开传输、不发送字节、不修改会话。事实由 <see cref="HandshakeEvidenceAdapters"/> 从描述符或
/// 调用方已持有的会话中填充；保持默认值表示"未观测"，而非"已证明为假"。</para>
/// </remarks>
public sealed record HandshakeEvidenceFacts
{
    /// <summary>Whether the ADB CNXN frame completed. <para>ADB CNXN 帧是否完成。</para></summary>
    public bool CnxnCompleted { get; init; }

    /// <summary>Number of ADB identity signatures seen so far. <para>至此看到的 ADB 身份签名数量。</para></summary>
    public int IdentitySignatures { get; init; }

    /// <summary>Whether the ADB peer announced ready. <para>ADB 对端是否已宣布就绪。</para></summary>
    public bool PeerReady { get; init; }

    /// <summary>Whether the server answered OKAY for the transport. <para>server 是否回复了 OKAY。</para></summary>
    public bool TransportOkay { get; init; }

    /// <summary>Whether a direct HDC session reached state 4. <para>HDC 直连是否进入 state 4。</para></summary>
    public bool HdcState4 { get; init; }

    /// <summary>Whether the HDC ChannelClose frame arrived. <para>HDC ChannelClose 帧是否到达。</para></summary>
    public bool ChannelClose { get; init; }

    /// <summary>Whether the hdc server greeting was valid. <para>hdc server 问候帧是否有效。</para></summary>
    public bool ValidGreeting { get; init; }

    /// <summary>Whether the endpoint was classified. <para>端点是否已分类。</para></summary>
    public bool Classified { get; init; }

    /// <summary>Whether a lease is held on the endpoint. <para>是否已在该端点上持有租约。</para></summary>
    public bool LeaseHeld { get; init; }

    /// <summary>Whether a cached HELLO fact exists. <para>是否存在缓存的 HELLO 事实。</para></summary>
    public bool CachedHello { get; init; }

    /// <summary>Whether the COM port is exclusively owned. <para>串口是否已独占。</para></summary>
    public bool PortExclusive { get; init; }

    /// <summary>Whether the inverse-code sync answered. <para>反码同步是否已应答。</para></summary>
    public bool InverseSync { get; init; }

    /// <summary>Whether the UNISOC stage is not <c>None</c>. <para>紫光展锐阶段是否不为 <c>None</c>。</para></summary>
    public bool StageKnown { get; init; }

    /// <summary>Whether the first UNISOC packet was acknowledged. <para>紫光展锐首包是否已收到 ACK。</para></summary>
    public bool FirstPacketAck { get; init; }

    /// <summary>Whether PID and bcdUSB were resolved. <para>PID 与 bcdUSB 是否已解析。</para></summary>
    public bool PidBcdUsbResolved { get; init; }

    /// <summary>Whether the fastboot interface was claimed. <para>fastboot 接口是否已认领。</para></summary>
    public bool InterfaceClaimed { get; init; }

    /// <summary>Whether the FB01 marker was observed. <para>是否已观测到 FB01。</para></summary>
    public bool Fb01Observed { get; init; }

    /// <summary>Whether fastboot-over-UDP Init completed. <para>UDP fastboot 的 Init 是否完成。</para></summary>
    public bool UdpInit { get; init; }

    /// <summary>Gets the empty snapshot: no fact was observed. <para>获取空快照：未观测到任何事实。</para></summary>
    public static HandshakeEvidenceFacts Empty { get; } = new();

    /// <summary>
    /// Combines two snapshots by taking the strongest value of every fact, so descriptor evidence and
    /// session evidence can be gathered independently and merged without losing observations.
    /// <para>按每项事实取最强值的方式合并两个快照，使描述符证据与会话证据可以独立采集后再合并而不丢失观测。</para>
    /// </summary>
    /// <param name="other">The snapshot to merge in. <para>要并入的快照。</para></param>
    /// <returns>The merged snapshot. <para>合并后的快照。</para></returns>
    public HandshakeEvidenceFacts Union(HandshakeEvidenceFacts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new HandshakeEvidenceFacts
        {
            CnxnCompleted = CnxnCompleted || other.CnxnCompleted,
            IdentitySignatures = Math.Max(IdentitySignatures, other.IdentitySignatures),
            PeerReady = PeerReady || other.PeerReady,
            TransportOkay = TransportOkay || other.TransportOkay,
            HdcState4 = HdcState4 || other.HdcState4,
            ChannelClose = ChannelClose || other.ChannelClose,
            ValidGreeting = ValidGreeting || other.ValidGreeting,
            Classified = Classified || other.Classified,
            LeaseHeld = LeaseHeld || other.LeaseHeld,
            CachedHello = CachedHello || other.CachedHello,
            PortExclusive = PortExclusive || other.PortExclusive,
            InverseSync = InverseSync || other.InverseSync,
            StageKnown = StageKnown || other.StageKnown,
            FirstPacketAck = FirstPacketAck || other.FirstPacketAck,
            PidBcdUsbResolved = PidBcdUsbResolved || other.PidBcdUsbResolved,
            InterfaceClaimed = InterfaceClaimed || other.InterfaceClaimed,
            Fb01Observed = Fb01Observed || other.Fb01Observed,
            UdpInit = UdpInit || other.UdpInit,
        };
    }
}