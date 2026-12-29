using System.Diagnostics.CodeAnalysis;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Abstractions;

internal readonly record struct TransportCapabilities(
    bool CarriesUtf8Text,
    bool ShortReadIsMessageBoundary,
    bool TimeoutMeansNoData,
    bool ZeroReadMeansEof,
    bool ReadCancellationIsCooperative,
    bool SupportsZeroLengthWrite)
{
    internal static TransportCapabilities Unknown => default;

    internal static TransportCapabilities UsbBulk { get; } = new(
        CarriesUtf8Text: false,
        ShortReadIsMessageBoundary: true,
        TimeoutMeansNoData: true,
        ZeroReadMeansEof: true,
        ReadCancellationIsCooperative: true,
        SupportsZeroLengthWrite: true);

    internal static TransportCapabilities SerialStream { get; } = new(
        CarriesUtf8Text: false,
        ShortReadIsMessageBoundary: false,
        TimeoutMeansNoData: false,
        ZeroReadMeansEof: true,
        ReadCancellationIsCooperative: true,
        SupportsZeroLengthWrite: true);
}

internal interface ICommTransportCapabilities
{
    /// <summary>Gets the transport's observable byte-level semantics.
    /// <para>获取传输可观察的字节级语义。</para></summary>
    TransportCapabilities Capabilities { get; }
}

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

internal interface ICommTransportUsbSession
{
    /// <summary>Gets the underlying USB device session.
    /// <para>获取底层 USB 设备会话。</para></summary>
    IUsbDeviceSession UsbSession { get; }
}