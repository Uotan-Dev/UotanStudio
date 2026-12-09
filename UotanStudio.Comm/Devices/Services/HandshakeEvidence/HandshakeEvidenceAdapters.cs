using UotanStudio.Comm.Contracts;using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Unisoc;





namespace UotanStudio.Comm.Devices.Services.HandshakeEvidence;

/// <summary>
/// Read-only adapters that project already-observed descriptors and already-owned sessions into
/// <see cref="HandshakeEvidenceFacts"/>. Every method is a pure state read: no transport is opened, no byte is
/// written and no session property is changed, so a caller may invoke them on the 500 ms critical path.
/// <para>把已观测到的描述符与已持有的会话投影为 <see cref="HandshakeEvidenceFacts"/> 的只读适配器。
/// 每个方法都是纯状态读取：不打开传输、不写字节、不改会话属性，因此调用方可在 500 ms 关键路径上调用。</para>
/// </summary>
public static class HandshakeEvidenceAdapters
{
    /// <summary>
    /// Reads handshake facts from a lease the caller already holds. Only typed sessions with observable
    /// handshake state contribute facts; an unknown session yields <see cref="HandshakeEvidenceFacts.Empty"/>.
    /// <para>从调用方已持有的租约读取握手事实。只有带可观测握手状态的 typed 会话会贡献事实；
    /// 未知会话返回 <see cref="HandshakeEvidenceFacts.Empty"/>。</para>
    /// </summary>
    /// <param name="lease">The live lease, or <see langword="null"/> when no lease was obtained.
    /// <para>在线租约；未取得租约时为 <see langword="null"/>。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromLease(DeviceLease? lease)
    {
        if (lease is null)
        {
            return HandshakeEvidenceFacts.Empty;
        }

        if (lease.TryGetSession<MtkSession>(out var mtk))
        {
            return FromMtkSession(mtk);
        }

        if (lease.TryGetSession<EdlSession>(out var edl))
        {
            return FromEdlSession(edl);
        }

        if (lease.TryGetSession<UnisocDeviceSession>(out var unisoc))
        {
            return FromUnisocSession(unisoc);
        }

        return HandshakeEvidenceFacts.Empty;
    }

    /// <summary>
    /// Reads the MTK boot facts from a live session: a connected lease owns its transport exclusively, and a
    /// session past <c>Created</c> with a queried identity has answered the complemented inverse-code sync.
    /// <para>从在线会话读取 MTK boot 事实：已连接的租约独占其传输；离开 <c>Created</c> 且已查询到身份的会话
    /// 必然已应答反码同步。</para>
    /// </summary>
    /// <param name="session">The session, or <see langword="null"/>. <para>会话；可为 <see langword="null"/>。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromMtkSession(MtkSession? session)
    {
        if (session is null)
        {
            return HandshakeEvidenceFacts.Empty;
        }

        var inverseSync = session.State is not (MtkSessionState.Created or MtkSessionState.Faulted
            or MtkSessionState.Reconnecting or MtkSessionState.Disposed) && session.DeviceInfo is not null;
        return new HandshakeEvidenceFacts
        {
            PortExclusive = session.IsConnected,
            InverseSync = inverseSync,
        };
    }

    /// <summary>
    /// Reads the EDL facts from a live session: classification comes from the probed protocol state, a held
    /// lease from the still-connected session, and the cached HELLO from the passively captured handshake.
    /// A Firehose-only link has no Sahara HELLO, so that fact stays unset.
    /// <para>从在线会话读取 EDL 事实：分类来自已探测的协议状态，租约来自仍连接的会话，缓存 HELLO 来自被动捕获的
    /// 握手。仅 Firehose 链路没有 Sahara HELLO，该事实保持未观测。</para>
    /// </summary>
    /// <param name="session">The session, or <see langword="null"/>. <para>会话；可为 <see langword="null"/>。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromEdlSession(EdlSession? session)
    {
        if (session is null)
        {
            return HandshakeEvidenceFacts.Empty;
        }

        return new HandshakeEvidenceFacts
        {
            Classified = session.ProtocolState != EdlProtocolState.Unknown,
            LeaseHeld = session.IsConnected,
            CachedHello = session.SaharaHandshake is not null,
        };
    }

    /// <summary>
    /// Reads the UNISOC facts from a live session. A session that opened successfully has passed its first
    /// stage ACK and therefore reports a known, non-<c>None</c> stage.
    /// <para>从在线会话读取紫光展锐事实。成功打开的会话已通过首阶段 ACK，因此阶段已知且不为 <c>None</c>。</para>
    /// </summary>
    /// <param name="session">The session, or <see langword="null"/>. <para>会话；可为 <see langword="null"/>。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromUnisocSession(UnisocDeviceSession? session)
        => session is null ? HandshakeEvidenceFacts.Empty : FromUnisocStage(session.Stage, true);

    /// <summary>
    /// Maps an already-observed UNISOC handshake stage and its first-packet acknowledgement into facts.
    /// Use this when the opening lease is not exposed to the caller; it performs no device I/O.
    /// <para>把已观测到的紫光展锐握手阶段与首包 ACK 映射为事实。当打开租约未暴露给调用方时使用；本方法不做设备 I/O。</para>
    /// </summary>
    /// <param name="stage">The stage the handshake identified. <para>握手识别出的阶段。</para></param>
    /// <param name="firstPacketAcknowledged">Whether the handshake observed the first packet ACK.
    /// <para>握手是否观测到首包 ACK。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromUnisocStage(UnisocBootStage stage, bool firstPacketAcknowledged)
    {
        var known = stage != UnisocBootStage.None;
        return new HandshakeEvidenceFacts
        {
            StageKnown = known,
            FirstPacketAck = known && firstPacketAcknowledged,
        };
    }

    /// <summary>
    /// Reads descriptor-only facts without opening the device: protocol classification and the RKDL
    /// PID/<c>bcdUSB</c> resolution are pure descriptor computations.
    /// <para>在不打开设备的前提下读取纯描述符事实：协议分类与 RKDL 的 PID/<c>bcdUSB</c> 判定都是纯描述符计算。</para>
    /// </summary>
    /// <param name="info">The USB descriptors, or <see langword="null"/>. <para>USB 描述符；可为 <see langword="null"/>。</para></param>
    /// <returns>The observed facts. <para>观测到的事实。</para></returns>
    public static HandshakeEvidenceFacts FromUsbDescriptor(UsbDeviceInfo? info)
    {
        if (info is null)
        {
            return HandshakeEvidenceFacts.Empty;
        }

        var token = UsbProtocolClassifier.Classify(info);
        var mode = RkdlConstants.ClassifyMode(info.ProductId, info.BcdUsb);
        return new HandshakeEvidenceFacts
        {
            Classified = !string.IsNullOrEmpty(token),
            PidBcdUsbResolved = mode is RkdlDeviceMode.Maskrom or RkdlDeviceMode.Loader,
        };
    }
}