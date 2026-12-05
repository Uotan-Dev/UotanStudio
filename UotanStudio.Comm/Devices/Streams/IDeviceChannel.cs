using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// Origin of a classified channel signal; the adapter that produced it decides the concrete mapping.
/// <para>已分类通道信号的来源；产生它的适配器决定具体映射。</para>
/// </summary>
internal enum ChannelSignalSource
{
    /// <summary>The peer's signal, delivered to the adapter for classification.
    /// <para>对端发来的信号，交由适配器分类。</para>
    /// </summary>
    Peer,

    /// <summary>The local endpoint's signal, observed by the adapter before it is sent.
    /// <para>本端发出的信号，在发送前由适配器观察到。</para>
    /// </summary>
    Local,
}

/// <summary>
/// The kind of a classified channel signal. Classification is explicit so a native command byte is never
/// mistaken for payload data and a half-close is distinct from a full close.
/// <para>已分类通道信号的类型。分类是显式的，因此原生命令字节不会被误作数据负载，半关闭也与完全关闭不同。</para>
/// </summary>
internal enum ChannelSignalKind
{
    /// <summary>A service or command channel is being opened or has been acknowledged.
    /// <para>服务或命令通道正在打开或已被确认。</para>
    /// </summary>
    Command,

    /// <summary>An ordinary data payload.
    /// <para>普通数据负载。</para>
    /// </summary>
    Data,

    /// <summary>The peer finished writing but may still read; the local side may still write.
    /// <para>对端已完成写入但仍可读取；本端仍可写入。</para>
    /// </summary>
    HalfClose,

    /// <summary>The channel terminated; no further writes are accepted.
    /// <para>通道已终止；不再接受写入。</para>
    /// </summary>
    Exit,

    /// <summary>An out-of-band signal such as a terminal resize or keep-alive, not channel data.
    /// <para>带外信令，如终端尺寸变更或保活，不属于通道数据。</para>
    /// </summary>
    Signaling,
}

/// <summary>
/// A channel event after the protocol adapter has classified its native form.
/// <para>协议适配器将原生形态分类后的通道事件。</para>
/// </summary>
/// <param name="ChannelId">The channel the signal belongs to.<para>信号所属通道。</para></param>
/// <param name="Kind">The classified signal kind.<para>分类后的信号类型。</para></param>
/// <param name="Source">Whether the signal came from the peer or the local endpoint.
/// <para>信号来自对端还是本端。</para></param>
/// <param name="Payload">Payload bytes for <see cref="ChannelSignalKind.Data"/>; empty for other kinds.
/// <para><see cref="ChannelSignalKind.Data"/> 的负载字节；其它类型为空。</para></param>
/// <param name="ExitCode">Exit status for <see cref="ChannelSignalKind.Exit"/>, or <see langword="null"/>.
/// <para><see cref="ChannelSignalKind.Exit"/> 的退出状态，否则为 <see langword="null"/>。</para></param>
internal readonly record struct ChannelSignal(
    ulong ChannelId,
    ChannelSignalKind Kind,
    ChannelSignalSource Source,
    byte[]? Payload = null,
    int? ExitCode = null);

/// <summary>
/// A protocol-neutral, channel-level view of one multiplexed device channel. This is an incremental capability:
/// it never replaces <see cref="Contracts.IAdbDeviceSession"/> or <see cref="Contracts.IHdcDeviceSession"/> and the
/// byte-oriented <see cref="IDeviceStreamSession"/> facade stays unchanged.
/// <para>一条多路复用设备通道的协议中立视图。这是增量能力：它不替换
/// <see cref="Contracts.IAdbDeviceSession"/> 或 <see cref="Contracts.IHdcDeviceSession"/>，面向字节的
/// <see cref="IDeviceStreamSession"/> 门面保持不变。</para>
/// </summary>
internal interface IDeviceChannel
{
    /// <summary>Gets the channel identity assigned by the owning session.
    /// <para>获取所属会话分配的通道标识。</para></summary>
    /// <value>A stable identifier unique within the session.<para>会话内稳定且唯一的标识。</para></value>
    ulong ChannelId { get; }

    /// <summary>Gets the device endpoint this channel belongs to.
    /// <para>获取本通道所属的设备端点。</para></summary>
    /// <value>The settled endpoint identity.<para>已稳定的端点身份。</para></value>
    DeviceEndpointId Device { get; }

    /// <summary>Gets the ceiling on in-flight data bytes for this channel.
    /// <para>获取本通道在途数据字节的上限。</para></summary>
    /// <value>A positive byte count; the adapter rejects reservations beyond it.
    /// <para>正的字节数；超过该值的预留会被适配器拒绝。</para></value>
    int FlowWindowBytes { get; }

    /// <summary>Gets whether a half-close was requested and the local write side is closed.
    /// <para>是否已请求半关闭且本端写入侧已关闭。</para></summary>
    /// <value><see langword="true"/> once <see cref="RequestHalfClose"/> succeeded.
    /// <para><see cref="RequestHalfClose"/> 成功后为 <see langword="true"/>。</para></value>
    bool IsHalfClosed { get; }

    /// <summary>Requests a half-close: the local side stops writing while the peer's remaining data is still read.
    /// <para>请求半关闭：本端停止写入，但对端剩余数据仍会被读取。</para></summary>
    /// <returns><see langword="true"/> when the request was accepted; <see langword="false"/> when the channel was
    /// already half-closed or fully closed. <para>请求被接受时为 <see langword="true"/>；通道已半关闭或完全关闭时为
    /// <see langword="false"/>。</para></returns>
    bool RequestHalfClose();

    /// <summary>Tries to read the next classified signal from the channel.
    /// <para>尝试从通道读取下一个已分类信号。</para></summary>
    /// <param name="timeoutMs">Maximum wait in milliseconds; <see cref="Timeout.Infinite"/> waits indefinitely.
    /// <para>最长等待毫秒数；<see cref="Timeout.Infinite"/> 表示无限等待。</para></param>
    /// <param name="cancellationToken">Cancels the wait.<para>取消等待。</para></param>
    /// <param name="signal">The signal when the return value is <see langword="true"/>.
    /// <para>返回 <see langword="true"/> 时的信号。</para></param>
    /// <returns><see langword="true"/> when a signal was read; <see langword="false"/> on timeout or a drained close.
    /// <para>读到信号时为 <see langword="true"/>；超时或已关闭且队列排空时为 <see langword="false"/>。</para></returns>
    bool TryReadSignal(int timeoutMs, CancellationToken cancellationToken, out ChannelSignal signal);
}