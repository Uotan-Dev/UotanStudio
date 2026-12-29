using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;

namespace UotanStudio.Comm.Protocols.Dfu;

internal sealed class DfuBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => ProtocolId.Dfu.Value;

    /// <summary>
    /// Answers <see langword="false"/>: every DFU request is a class control transfer on the DFU USB interface,
    /// which a VCOM/CDC serial pipe cannot carry.
    /// <para>返回 <see langword="false"/>：每次 DFU 请求都是 DFU USB 接口上的类控制传输，VCOM/CDC 串口管道无法承载。</para>
    /// </summary>
    public bool SupportsSerialTransport => false;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Dfu;

    /// <summary>
    /// Resolves the interface number used as <c>wIndex</c> and requires a DFU class interface (class 0xFE, subclass
    /// 0x01) whenever the USB metadata was observed.
    /// <para>解析作为 <c>wIndex</c> 使用的接口号，并在 USB 元数据已观测时要求 DFU 类接口（类 0xFE、子类 0x01）。</para>
    /// </summary>
    /// <param name="info">Observed USB device metadata. <para>已观测的 USB 设备元数据。</para></param>
    /// <returns>The interface number for the DFU class requests. <para>DFU 类请求使用的接口号。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="info"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The observed interface is not a unique class 0xFE subclass 0x01 DFU interface.</exception>
    internal static byte ResolveInterface(UsbDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var observed = UsbProtocolClassifier.ObservedInterfaceNumber(info);
        var matched = new List<byte>();
        foreach (var iface in info.Interfaces)
        {
            if (iface.Class == 0xFE && iface.SubClass == 0x01)
            {
                matched.Add(iface.InterfaceNumber);
            }
        }

        if (info.InterfaceMetadataObserved)
        {
            if (info.Interfaces.Count > 0)
            {
                if (matched.Count == 1)
                {
                    return matched[0];
                }

                if (matched.Count > 1 && observed is byte observedNumber && matched.Contains(observedNumber))
                {
                    return observedNumber;
                }

                throw new NotSupportedException(matched.Count == 0
                    ? "The leased USB interface is not a DFU interface (class 0xFE, subclass 0x01)."
                    : "The DFU interface is ambiguous among multiple class 0xFE subclass 0x01 interfaces.");
            }

            if (info.InterfaceClass != 0xFE || info.InterfaceSubClass != 0x01)
            {
                throw new NotSupportedException("The leased USB interface is not a DFU interface (class 0xFE, subclass 0x01).");
            }

            return observed ?? 0;
        }

        if (matched.Count > 0)
        {
            return matched.Count == 1 || observed is not byte number || !matched.Contains(number) ? matched[0] : number;
        }

        return observed ?? 0;
    }
}