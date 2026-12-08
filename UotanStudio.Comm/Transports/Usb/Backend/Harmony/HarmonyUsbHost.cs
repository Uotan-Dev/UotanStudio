namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// The process-wide facts the HarmonyOS USB backend needs from its host application.
/// <para>鸿蒙 USB 后端需要其宿主应用提供的进程级事实。</para>
/// </summary>
/// <remarks>
/// HarmonyOS is a Linux kernel, so <see cref="OperatingSystem.IsLinux"/> is true and cannot be used to detect
/// it; the kernel release string identifies the system instead. Once detected, the backend has exactly one
/// interface shape: an application never owns a USB device node on HarmonyOS, so every call goes through the
/// USB Manager service, which enumerates, authorizes and hands out a descriptor. That is the mobile shape, the
/// same one Android presents, and <see cref="UsbHostForms"/> classifies both accordingly.
/// <para>鸿蒙是 Linux 内核，因此 <see cref="OperatingSystem.IsLinux"/> 为真、无法用于判定它；改用内核版本字符串标识该系统。
/// 一旦判定成功，后端就只有一种接口形态：应用在鸿蒙上从不拥有 USB 设备节点，因此每次调用都经 USB Manager 服务，由它枚举、
/// 授权并交出描述符。这就是移动形态，与 Android 相同，<see cref="UsbHostForms"/> 也据此对两者分类。</para>
/// </remarks>
public static class HarmonyUsbHost
{
    private const string OhOsReleaseMarker = "ohos";

    /// <summary>
    /// Gets whether this process runs on a HarmonyOS user space.
    /// <para>获取本进程是否运行在鸿蒙用户态上。</para>
    /// </summary>
    /// <value><see langword="true"/> when the kernel identifies itself as HarmonyOS.
    /// <para>内核自报为鸿蒙时返回 <see langword="true"/>。</para></value>
    public static bool IsHarmonyOs => ResolveHarmonyOs();

    /// <summary>
    /// Gets whether the backend can serve this process: it must run on HarmonyOS and the USB Manager library
    /// must be loadable.
    /// <para>获取后端能否服务本进程：必须运行在鸿蒙上且 USB Manager 库可加载。</para>
    /// </summary>
    public static bool IsAvailable => IsHarmonyOs && HarmonyUsbSurface.Instance.IsAvailable;

    /// <summary>
    /// Records that the host runs on HarmonyOS, for a process whose kernel string does not say so.
    /// <para>记录宿主运行在鸿蒙上，供内核字符串未体现该事实的进程使用。</para>
    /// </summary>
    /// <param name="isHarmony">Whether the host runs on HarmonyOS.
    /// <para>宿主是否运行在鸿蒙上。</para></param>
    /// <remarks>
    /// Detection covers the ordinary case; a host that ships on a distribution whose release string omits the
    /// marker states the fact once at start-up instead of relying on the string.
    /// <para>检测覆盖常规情形；发行版版本字符串不含该标记的宿主，在启动时声明一次即可，不必依赖字符串。</para>
    /// </remarks>
    public static void DeclareHarmonyOs(bool isHarmony) => Volatile.Write(ref _declared, isHarmony ? 1 : 0);

    /// <summary>The host's declaration: 0 undeclared, 1 HarmonyOS, -1 not HarmonyOS.
    /// <para>宿主的声明：0 未声明，1 是鸿蒙，-1 不是鸿蒙。</para>
    /// </summary>
    private static int _declared;

    private static bool ResolveHarmonyOs()
    {
        var declared = Volatile.Read(ref _declared);
        if (declared != 0)
        {
            return declared > 0;
        }

        return OperatingSystem.IsLinux() && ReadReleaseMarker().Contains(OhOsReleaseMarker, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the kernel release string. HarmonyOS identifies itself there rather than through a separate platform
    /// API, and <c>/proc/sys/kernel/osrelease</c> carries the same release <c>uname(2)</c> reports.
    /// <para>读取内核发布串。鸿蒙在该字符串中标识自身而不经独立的平台 API，且
    /// <c>/proc/sys/kernel/osrelease</c> 承载与 <c>uname(2)</c> 相同的发布串。</para>
    /// </summary>
    /// <returns>The release marker text, or an empty string when no candidate is readable.
    /// <para>发布串文本；无候选可读时为空字符串。</para></returns>
    private static string ReadReleaseMarker()
    {
        foreach (var candidate in (string[])["/proc/sys/kernel/osrelease", "/proc/version"])
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate).Trim();
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return string.Empty;
    }
}