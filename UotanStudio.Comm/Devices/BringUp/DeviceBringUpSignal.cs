using UotanStudio.Comm.Contracts;



namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// One request to bring a discovered endpoint up to a usable session, expressed without naming any vendor.
/// <para>把已发现的端点拉起为可用会话的一次请求，不指名任何厂商。</para>
/// </summary>
/// <remarks>
/// The protocol token selects the registered <see cref="IDeviceBringUpPolicy"/>; the policy decides the session
/// kind, whether a serial transport is legal, and how the protocol's serial handshake is prepared and completed.
/// The kind selects how the address becomes a transport. No caller can bypass the driver-occupancy verdict by
/// asking for a serial port implicitly: an explicit serial request is the only way to force that shape.
/// <para>协议标记用于选择已注册的 <see cref="IDeviceBringUpPolicy"/>；由策略决定会话类型、串口传输是否合法，
/// 以及协议串口握手如何准备与完成。形态决定地址如何变成传输。任何调用方都无法隐式绕过驱动占用结论去使用串口：
/// 只有显式的串口请求才能强制该形态。</para>
/// </remarks>
public sealed record DeviceBringUpSignal
{
    /// <summary>Canonical protocol token, matching the shared USB classifier.
    /// <para>规范协议标记，与共享 USB 分类器一致。</para></summary>
    /// <value>A non-blank lower-case token such as <c>mtk</c>.
    /// <para>非空小写标记，例如 <c>mtk</c>。</para></value>
    public required string ProtocolToken { get; init; }

    /// <summary>Shape of <see cref="Address"/>. <para><see cref="Address"/> 的形态。</para></summary>
    /// <value>One of the declared arrival kinds. <para>已声明的到达形态之一。</para></value>
    public required DeviceArrivalKind Kind { get; init; }

    /// <summary>Exact address matching <see cref="Kind"/>.
    /// <para>与 <see cref="Kind"/> 匹配的精确地址。</para></summary>
    /// <value>A device-interface path, a stable USB key, or a COM/TTY port name.
    /// <para>设备接口路径、稳定 USB 键，或 COM/TTY 端口名。</para></value>
    public required string Address { get; init; }

    /// <summary>Descriptors backing <see cref="DeviceArrivalKind.UsbDescriptors"/> arrivals.
    /// <para>支撑 <see cref="DeviceArrivalKind.UsbDescriptors"/> 到达的描述符。</para></summary>
    /// <value>The enumerated device, or <see langword="null"/> for every other kind.
    /// <para>已枚举的设备；其它形态为 <see langword="null"/>。</para></value>
    public UsbDeviceInfo? Descriptors { get; init; }

    /// <summary>Line speed used when the resolved shape is a serial transport.
    /// <para>解析出的形态为串口传输时使用的线路速度。</para></summary>
    /// <value>A positive baud rate, or zero to use the protocol's declared line speed (the downstream default
    /// 115200 when the protocol declares none).
    /// <para>正数波特率；为零时使用协议声明的线路速度（协议未声明时使用下游默认值 115200）。</para></value>
    public int BaudRate { get; init; }

    /// <summary>What bring-up should achieve. <para>拉起应达成的目标。</para></summary>
    /// <value>The intent; fresh contact when unset. <para>目标；未设置时为首次接触。</para></value>
    public DeviceBringUpIntent Intent { get; init; } = DeviceBringUpIntent.Automatic;

    /// <summary>
    /// Explicit session options for protocols whose factory accepts them; ignored by factories that declare none.
    /// <para>供其工厂接受选项的协议使用的显式会话选项；不接受选项的工厂忽略它。</para>
    /// </summary>
    /// <value>A protocol option object, or <see langword="null"/> to let the policy supply the arrival profile.
    /// <para>协议选项对象；为 <see langword="null"/> 时由策略提供到达参数集。</para></value>
    public object? Options { get; init; }
}