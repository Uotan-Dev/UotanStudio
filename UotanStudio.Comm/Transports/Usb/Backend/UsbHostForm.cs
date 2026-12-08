namespace UotanStudio.Comm.Transports.Usb.Backend;

/// <summary>
/// The interface shape a native USB backend presents, independent of which operating system provides it.
/// <para>原生 USB 后端呈现的接口形态，与提供它的操作系统无关。</para>
/// </summary>
/// <remarks>
/// Two shapes exist. A desktop shape owns the device: the process opens a device node or a driver handle and
/// runs transfers itself over a stable user-space API (WinUSB, usbfs, IOKit). A mobile shape borrows the device:
/// a platform service enumerates it, the user authorizes it, and the service hands out a descriptor the process
/// then drives. Windows, Linux and macOS all present the desktop shape; HarmonyOS and Android both present the
/// mobile shape, because on those systems an application never owns a device node.
/// <para>存在两种形态。桌面形态拥有设备：进程打开设备节点或驱动句柄，并经由稳定的用户态 API（WinUSB、usbfs、IOKit）
/// 自行执行传输。移动形态借用设备：平台服务负责枚举，用户授权，服务再交出一个描述符由进程驱动。Windows、Linux 与 macOS
/// 都呈现桌面形态；鸿蒙与 Android 都呈现移动形态，因为在这些系统上应用从不拥有设备节点。</para>
/// </remarks>
internal enum UsbHostForm
{
    /// <summary>
    /// The process owns the device through a driver handle or device node (Windows, Linux, macOS).
    /// <para>进程经驱动句柄或设备节点拥有设备（Windows、Linux、macOS）。</para>
    /// </summary>
    Desktop = 0,

    /// <summary>
    /// A platform service owns the device and lends it out after authorization (HarmonyOS, Android).
    /// <para>平台服务拥有设备，并在授权后借出（鸿蒙、Android）。</para>
    /// </summary>
    Mobile = 1
}

/// <summary>
/// Maps each native backend to the <see cref="UsbHostForm"/> it presents.
/// <para>把每个原生后端映射到它所呈现的 <see cref="UsbHostForm"/>。</para>
/// </summary>
/// <remarks>
/// The mapping lives beside <see cref="UsbDeviceType"/> so protocol layers can decide what a session can do
/// without testing operating-system names: a mobile-form session never owns the device node, so operations that
/// assume ownership (configuration switching, forcing an interface claim past a kernel driver) must be gated.
/// <para>该映射与 <see cref="UsbDeviceType"/> 相邻，使协议层无需判断操作系统名就能确定会话能做什么：移动形态的会话从不
/// 拥有设备节点，因此假定所有权存在的操作（切换配置、越过内核驱动强制申请接口）必须被门控。</para>
/// </remarks>
internal static class UsbHostForms
{
    /// <summary>
    /// Resolves the form one backend type presents.
    /// <para>解析某个后端类型所呈现的形态。</para>
    /// </summary>
    /// <param name="deviceType">The backend type. <para>后端类型。</para></param>
    /// <returns>The form the backend presents. <para>该后端呈现的形态。</para></returns>
    /// <remarks>
    /// An unknown type reports <see cref="UsbHostForm.Desktop"/>, because that is the shape whose extra
    /// capabilities a caller must prove it has; assuming mobile would silently disable operations that work.
    /// <para>未知类型报告 <see cref="UsbHostForm.Desktop"/>，因为那是调用方必须自证具备其额外能力的形态；假定为移动形态
    /// 会静默禁用本可工作的操作。</para>
    /// </remarks>
    public static UsbHostForm For(UsbDeviceType deviceType) => deviceType switch
    {
        UsbDeviceType.Android => UsbHostForm.Mobile,
        UsbDeviceType.Harmony => UsbHostForm.Mobile,
        _ => UsbHostForm.Desktop
    };

    /// <summary>
    /// Reports whether a backend owns the device it drives rather than borrowing it from a platform service.
    /// <para>报告后端是拥有其驱动的设备，还是从平台服务借用它。</para>
    /// </summary>
    /// <param name="deviceType">The backend type. <para>后端类型。</para></param>
    /// <returns><see langword="true"/> for a desktop-form backend.
    /// <para>桌面形态后端返回 <see langword="true"/>。</para></returns>
    public static bool OwnsDevice(UsbDeviceType deviceType) => For(deviceType) == UsbHostForm.Desktop;
}