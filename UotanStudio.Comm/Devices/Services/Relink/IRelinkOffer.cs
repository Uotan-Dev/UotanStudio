using System.Runtime.CompilerServices;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Mtk.XmlProfile;

namespace UotanStudio.Comm.Devices.Services.Relink;

/// <summary>
/// A protocol-independent, one-shot view of the evidence a session publishes when its endpoint must be
/// replaced. The evidence is a snapshot: reading it never consumes it, and only <see cref="TryConsume"/>
/// hands it to a single caller. Concrete protocol offer records are left untouched; adapters project
/// them onto this contract.
/// <para>当会话端点必须被替换时其所发布证据的、与协议无关的一次性视图。证据是快照：读取不会消费它，
/// 只有 <see cref="TryConsume"/> 才把它交接给单一调用方。各协议的提议记录保持不变，
/// 由适配器把它们投影到本契约。</para>
/// </summary>
public interface IRelinkOffer
{
    /// <summary>
    /// Gets the protocol kind of the session that published the evidence.
    /// <para>获取发布该证据的会话所属的协议类型。</para>
    /// </summary>
    DeviceSessionKind Kind { get; }

    /// <summary>
    /// Gets the endpoint of the failed transport, when the session knew one.
    /// <para>获取失败传输所用的端点（会话知晓时）。</para>
    /// </summary>
    DeviceEndpoint? PreviousEndpoint { get; }

    /// <summary>
    /// Gets the best-evidence physical identity used to correlate the replacement endpoint.
    /// <para>获取用于关联替代端点的最佳证据物理身份。</para>
    /// </summary>
    PhysicalDeviceIdentity? Identity { get; }

    /// <summary>
    /// Gets the generation observed on the previous transport, when one was stamped.
    /// <para>获取旧传输上观测到的代际（若曾被盖印）。</para>
    /// </summary>
    TransportGeneration? ObservedGeneration { get; }

    /// <summary>
    /// Gets the recommended cooperative budget for waiting for the replacement endpoint.
    /// <para>获取等待替代端点时建议采用的协作式预算。</para>
    /// </summary>
    TimeSpan Timeout { get; }

    /// <summary>
    /// Gets whether a caller already consumed this offer. Reading this property never changes the state.
    /// <para>获取本提议是否已被调用方消费。读取本属性不会改变状态。</para>
    /// </summary>
    bool IsConsumed { get; }

    /// <summary>
    /// Claims the evidence for exactly one caller. Concurrent callers see at most one success; a second
    /// call, even from the same caller, always returns <see langword="false"/>.
    /// <para>为恰好一个调用方认领该证据。并发调用方至多一个成功；第二次调用（即使来自同一调用方）
    /// 一律返回 <see langword="false"/>。</para>
    /// </summary>
    /// <returns><see langword="true"/> when this call performed the one-shot handover.
    /// <para>本次调用完成一次性交接时为 <see langword="true"/>。</para></returns>
    bool TryConsume();
}

/// <summary>
/// Lightweight adapters that project the three protocol-specific transition offers onto
/// <see cref="IRelinkOffer"/> without modifying or rewrapping their protocol types. Adapting the same
/// offer instance returns the same view, so its one-shot gate is shared by every caller of that instance.
/// <para>轻量适配器：把三类协议专属的迁移提议投影到 <see cref="IRelinkOffer"/>，
/// 不修改也不重包其协议类型。对同一提议实例的多次适配返回同一视图，
/// 因此该实例的所有调用方共享同一次一次性关口。</para>
/// </summary>
public static class RelinkOfferAdapters
{
    private static readonly ConditionalWeakTable<object, AdaptedRelinkOffer> Adapters = new();

    /// <summary>
    /// Adapts a known protocol offer instance, dispatching on its concrete record type.
    /// <para>按具体记录类型分派，适配一个已知的协议提议实例。</para>
    /// </summary>
    /// <param name="offer">The offer instance to adapt. <para>待适配的提议实例。</para></param>
    /// <returns>The shared one-shot view for that instance.
    /// <para>该实例所共享的一次性视图。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="offer"/> is <see langword="null"/>.
    /// <para><paramref name="offer"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The instance is not one of the three supported offer
    /// records. <para>该实例不是三类受支持的提议记录之一。</para></exception>
    public static IRelinkOffer Adapt(object offer) => AdaptCore(offer);

    /// <summary>Adapts an EDL relink offer. <para>适配 EDL 重链提议。</para></summary>
    /// <param name="offer">The EDL offer. <para>EDL 提议。</para></param>
    /// <returns>The shared one-shot view. <para>共享的一次性视图。</para></returns>
    public static IRelinkOffer Adapt(EdlRelinkOffer offer) => AdaptCore(offer);

    /// <summary>Adapts an RKDL loader-transition offer. <para>适配 RKDL loader 迁移提议。</para></summary>
    /// <param name="offer">The RKDL offer. <para>RKDL 提议。</para></param>
    /// <returns>The shared one-shot view. <para>共享的一次性视图。</para></returns>
    public static IRelinkOffer Adapt(RkdlLoaderTransitionOffer offer) => AdaptCore(offer);

    /// <summary>Adapts an MTK reboot-transition offer. <para>适配 MTK 重启迁移提议。</para></summary>
    /// <param name="offer">The MTK offer. <para>MTK 提议。</para></param>
    /// <returns>The shared one-shot view. <para>共享的一次性视图。</para></returns>
    public static IRelinkOffer Adapt(MtkRebootTransitionOffer offer) => AdaptCore(offer);

    private static IRelinkOffer AdaptCore(object offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return Adapters.GetValue(offer, Create);
    }

    private static AdaptedRelinkOffer Create(object key) => key switch
    {
        EdlRelinkOffer edl => new(
            DeviceSessionKind.Edl, edl.PreviousEndpoint, edl.Identity, edl.ObservedGeneration, edl.Timeout),
        RkdlLoaderTransitionOffer rkdl => new(
            DeviceSessionKind.Bootrom, rkdl.PreviousEndpoint, rkdl.Identity, rkdl.ObservedGeneration, rkdl.Timeout),
        MtkRebootTransitionOffer mtk => new(
            DeviceSessionKind.Mtk, null, mtk.Identity, mtk.Generation,
            TimeSpan.FromMilliseconds(mtk.ReconnectTimeoutMs)),
        _ => throw new InvalidOperationException($"Unsupported relink offer type: {key.GetType().FullName}.")
    };

    private sealed class AdaptedRelinkOffer(
        DeviceSessionKind kind,
        DeviceEndpoint? previousEndpoint,
        PhysicalDeviceIdentity? identity,
        TransportGeneration? observedGeneration,
        TimeSpan timeout) : IRelinkOffer
    {
        private int _consumed;

        /// <inheritdoc/>
        public DeviceSessionKind Kind => kind;

        /// <inheritdoc/>
        public DeviceEndpoint? PreviousEndpoint => previousEndpoint;

        /// <inheritdoc/>
        public PhysicalDeviceIdentity? Identity => identity;

        /// <inheritdoc/>
        public TransportGeneration? ObservedGeneration => observedGeneration;

        /// <inheritdoc/>
        public TimeSpan Timeout => timeout;

        /// <inheritdoc/>
        public bool IsConsumed => Volatile.Read(ref _consumed) != 0;

        /// <inheritdoc/>
        public bool TryConsume() => Interlocked.Exchange(ref _consumed, 1) == 0;
    }
}