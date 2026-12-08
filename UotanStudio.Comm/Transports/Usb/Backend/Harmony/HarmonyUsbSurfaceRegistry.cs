namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// Provides the single HarmonyOS USB surface: the USB Manager service.
/// <para>提供唯一的鸿蒙 USB 接口层：USB Manager 服务。</para>
/// </summary>
/// <remarks>
/// HarmonyOS has one interface shape, so this registry answers "can this process use it" rather than choosing
/// between alternatives. The form it reports is <see cref="UsbHostForm.Mobile"/>, matching Android.
/// <para>鸿蒙只有一种接口形态，因此本注册表用于回答"本进程能否使用它"，而不是在多个备选之间选择。它报告的形态是
/// <see cref="UsbHostForm.Mobile"/>，与 Android 相同。</para>
/// </remarks>
internal static class HarmonyUsbSurfaceRegistry
{
    /// <summary>Gets the surface this process uses. <para>获取本进程使用的接口层。</para></summary>
    public static IHarmonyUsbSurface Current => HarmonyUsbSurface.Instance;

    /// <summary>Gets whether the surface can serve the current process.
    /// <para>获取接口层能否服务当前进程。</para>
    /// </summary>
    public static bool IsAvailable => HarmonyUsbSurface.Instance.IsAvailable;

    /// <summary>Gets the interface form the backend presents.
    /// <para>获取后端呈现的接口形态。</para>
    /// </summary>
    public static UsbHostForm Form => UsbHostForm.Mobile;
}