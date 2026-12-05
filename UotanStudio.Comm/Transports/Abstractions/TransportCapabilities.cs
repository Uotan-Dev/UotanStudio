using System.Diagnostics.CodeAnalysis;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Abstractions;

/// <summary>
/// Immutable projection of the byte-level contract an <see cref="ICommTransport"/> exposes to protocol code.
/// <para><see cref="ICommTransport"/> 向协议代码暴露的字节级契约的不可变投影。</para>
/// The flags describe the transport's observable <see cref="ICommTransport.Read(byte[],int,int,int)"/> behaviour;
/// they are capabilities, not promises that a particular device will ever produce the corresponding condition.
/// <para>这些标志描述传输在 <see cref="ICommTransport.Read(byte[],int,int,int)"/> 上的可观察行为；它们是能力，
/// 并不承诺特定设备一定会产生对应条件。</para>
/// </summary>
/// <param name="CarriesUtf8Text">Whether endpoint payloads are UTF-8 text rather than opaque binary.
/// <para>端点负载是否为 UTF-8 文本而非不透明二进制。</para></param>
/// <param name="ShortReadIsMessageBoundary">Whether a short read delimits one message/packet.
/// <para>短读是否分隔一条消息/一个包。</para></param>
/// <param name="TimeoutMeansNoData">Whether exhausting <c>timeoutMs</c> is reported as no data rather than an error.
/// <para>耗尽 <c>timeoutMs</c> 是否按“暂无数据”而非错误上报。</para></param>
/// <param name="ZeroReadMeansEof">Whether a zero-byte read means the peer ended the stream.
/// <para>零字节读取是否表示对端已结束数据流。</para></param>
/// <param name="ReadCancellationIsCooperative">Whether <see cref="ICommTransport.ReadAsync"/> observes its token.
/// <para><see cref="ICommTransport.ReadAsync"/> 是否响应其取消令牌。</para></param>
/// <param name="SupportsZeroLengthWrite">Whether the transport can emit a terminating zero-length packet.
/// <para>传输是否能发出作为终止符的零长度包。</para></param>
internal readonly record struct TransportCapabilities(
    bool CarriesUtf8Text,
    bool ShortReadIsMessageBoundary,
    bool TimeoutMeansNoData,
    bool ZeroReadMeansEof,
    bool ReadCancellationIsCooperative,
    bool SupportsZeroLengthWrite)
{
    /// <summary>
    /// Gets the conservative projection used for any transport that does not publish richer capabilities.
    /// <para>获取用于未发布更丰富能力的任意传输的保守投影。</para>
    /// </summary>
    /// <value>
    /// Text, short-read framing, timeout, EOF and cancellation semantics are all unknown; callers must not
    /// infer them from the concrete transport type.
    /// <para>文本、短读分帧、超时、EOF 与取消语义均为未知；调用方不得从具体传输类型推断。</para>
    /// </value>
    internal static TransportCapabilities Unknown => default;

    /// <summary>
    /// Gets the projection for a packet-oriented USB bulk transport: opaque binary payloads whose short
    /// packets are message boundaries, and whose reads report timeouts, EOF and cancellation explicitly.
    /// <para>获取面向包的 USB 批量传输投影：负载为不透明二进制，短包即消息边界，读取显式上报超时、
    /// EOF 与取消。</para>
    /// </summary>
    internal static TransportCapabilities UsbBulk { get; } = new(
        CarriesUtf8Text: false,
        ShortReadIsMessageBoundary: true,
        TimeoutMeansNoData: true,
        ZeroReadMeansEof: true,
        ReadCancellationIsCooperative: true,
        SupportsZeroLengthWrite: true);

    /// <summary>
    /// Gets the projection for an unframed byte-stream serial transport: opaque binary payloads read as
    /// arbitrary chunks, with a timeout exception for no data, EOF on a zero-byte read, and cooperative read
    /// cancellation.
    /// <para>获取无帧字节流串口传输投影：负载为不透明二进制并作为任意分块读取，无数据时抛出超时异常，
    /// 零字节读取表示 EOF，读取可协作取消。</para>
    /// </summary>
    internal static TransportCapabilities SerialStream { get; } = new(
        CarriesUtf8Text: false,
        ShortReadIsMessageBoundary: false,
        TimeoutMeansNoData: false,
        ZeroReadMeansEof: true,
        ReadCancellationIsCooperative: true,
        SupportsZeroLengthWrite: true);
}

/// <summary>
/// Optional transport capability for publishing the byte-level semantics of <see cref="ICommTransport.Read"/>.
/// <para>可选传输能力：发布 <see cref="ICommTransport.Read"/> 的字节级语义。</para>
/// </summary>
/// <remarks>
/// Protocol code must query this capability instead of casting the transport to a concrete type: a wrapper
/// can preserve the generic read contract while changing the framing or cancellation semantics.
/// <para>协议代码必须查询本能力，而不是把传输强转为具体类型：包装器可能在保留通用读取契约的同时
/// 改变分帧或取消语义。</para>
/// </remarks>
internal interface ICommTransportCapabilities
{
    /// <summary>Gets the transport's observable byte-level semantics.
    /// <para>获取传输可观察的字节级语义。</para></summary>
    TransportCapabilities Capabilities { get; }
}

/// <summary>
/// Capability queries over <see cref="ICommTransport"/>.
/// <para><see cref="ICommTransport"/> 的能力查询。</para>
/// </summary>
internal static class CommTransportCapabilities
{
    /// <summary>
    /// Returns the transport's published byte-level semantics, or <see cref="TransportCapabilities.Unknown"/>
    /// when the transport publishes none.
    /// <para>返回传输已发布的字节级语义；传输未发布时返回
    /// <see cref="TransportCapabilities.Unknown"/>。</para>
    /// </summary>
    /// <param name="transport">The transport to inspect. <para>要检查的传输。</para></param>
    /// <returns>The published capabilities, or an all-unknown projection.
    /// <para>已发布的能力，或全部未知的投影。</para></returns>
    internal static TransportCapabilities GetCapabilities(this ICommTransport transport)
        => transport is ICommTransportCapabilities capable ? capable.Capabilities : TransportCapabilities.Unknown;

    /// <summary>
    /// Attempts to obtain the underlying USB session through a published transport capability.
    /// <para>尝试通过已发布的传输能力获取底层 USB 会话。</para>
    /// </summary>
    /// <param name="transport">The transport to inspect. <para>要检查的传输。</para></param>
    /// <param name="session">The USB session when the capability is published; otherwise <see langword="null"/>.
    /// <para>能力已发布时为 USB 会话；否则为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the transport publishes a USB session;
    /// <see langword="false"/> otherwise.
    /// <para>传输发布了 USB 会话时为 <see langword="true"/>；否则为 <see langword="false"/>。</para></returns>
    internal static bool TryGetUsbSession(this ICommTransport transport, [NotNullWhen(true)] out IUsbDeviceSession? session)
    {
        if (transport is ICommTransportUsbSession usb)
        {
            session = usb.UsbSession;
            return true;
        }

        session = null;
        return false;
    }
}

/// <summary>
/// Optional transport capability exposing the USB device session for vendor control transfers.
/// <para>可选传输能力：暴露 USB 设备会话以供 vendor 控制传输使用。</para>
/// </summary>
/// <remarks>
/// Protocol code queries this capability rather than casting to a concrete transport type, so a wrapper
/// can deliberately expose (or withhold) the session without changing the generic read/write contract.
/// <para>协议代码查询本能力而非强转为具体传输类型，使包装器可以在不改变通用读写契约的前提下
/// 有意暴露（或隐藏）会话。</para>
/// </remarks>
internal interface ICommTransportUsbSession
{
    /// <summary>Gets the underlying USB device session.
    /// <para>获取底层 USB 设备会话。</para></summary>
    IUsbDeviceSession UsbSession { get; }
}