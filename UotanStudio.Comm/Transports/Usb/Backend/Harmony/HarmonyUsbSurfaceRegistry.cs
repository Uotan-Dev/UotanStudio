namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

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