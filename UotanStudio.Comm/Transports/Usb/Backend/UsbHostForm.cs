namespace UotanStudio.Comm.Transports.Usb.Backend;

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