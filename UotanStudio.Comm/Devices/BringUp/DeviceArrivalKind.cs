namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// Shape of the address an arrival signal carries, which decides how bring-up resolves the transport.
/// <para>到达信号携带地址的形态，决定拉起如何解析传输。</para>
/// </summary>
public enum DeviceArrivalKind
{
    /// <summary>
    /// A device-interface path from an OS arrival broadcast; the driver-occupancy probe decides between the exact
    /// serial port and the native USB endpoint.
    /// <para>来自操作系统到达广播的设备接口路径；由驱动占用探测在精确串口与原生 USB 端点之间决定。</para>
    /// </summary>
    UsbDevicePath,

    /// <summary>
    /// A stable USB device key; the endpoint is opened natively without any serial arbitration.
    /// <para>稳定的 USB 设备键；不做任何串口仲裁，直接以原生方式打开端点。</para>
    /// </summary>
    UsbKey,

    /// <summary>
    /// An explicit COM/TTY port name; the caller already decided the serial shape.
    /// <para>显式的 COM/TTY 端口名；调用方已决定使用串口形态。</para>
    /// </summary>
    SerialPort,

    /// <summary>
    /// Full descriptors of an already enumerated USB device; the arbitration runs on the descriptor identity.
    /// <para>已枚举 USB 设备的完整描述符；仲裁基于描述符身份运行。</para>
    /// </summary>
    UsbDescriptors,
}