using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// The Linux USB device-node ioctls the mobile HarmonyOS form uses to drive the descriptor it was handed.
/// <para>移动鸿蒙形态用于驱动所获描述符的 Linux USB 设备节点 ioctl。</para>
/// </summary>
/// <remarks>
/// The USB Manager service owns the device and hands out only a file descriptor. That descriptor is the
/// same kernel <c>usbfs</c> node the OS exposes, so the bulk and
/// control paths are the documented <c>USBDEVFS_*</c> ioctls over it. Request codes follow the
/// <c>_IOWR/_IOW/_IOR('U', n, type)</c> encoding from <c>linux/usbdevice_fs.h</c>; each number below is the
/// value that encoding produces on a 64-bit architecture, written out rather than computed so the ABI is
/// explicit at the call site.
/// <para>USB Manager 服务拥有设备，只交出一个文件描述符。该描述符正是系统暴露的那个内核
/// <c>usbfs</c> 节点，因此批量与控制路径就是在其上执行文档化的 <c>USBDEVFS_*</c> ioctl。请求码遵循
/// <c>linux/usbdevice_fs.h</c> 的 <c>_IOWR/_IOW/_IOR('U', n, type)</c> 编码；下方每个数值都是该编码在 64 位架构上
/// 产生的结果，直接写出而不在运行期计算，使调用点的 ABI 明确无歧义。</para>
/// </remarks>
internal static partial class HarmonyUsbFsIoctl
{
    /// <summary>The libc exposing <c>ioctl</c>. <para>暴露 <c>ioctl</c> 的 libc。</para></summary>
    private const string LibC = "libc.so.6";

    /// <summary>
    /// <c>USBDEVFS_CLAIMINTERFACE</c>: <c>_IOR('U', 15, unsigned int)</c>, argument is the interface number.
    /// <para><c>USBDEVFS_CLAIMINTERFACE</c>：<c>_IOR('U', 15, unsigned int)</c>，参数为接口号。</para>
    /// </summary>
    public const uint ClaimInterface = 0x8004550F;

    /// <summary>
    /// <c>USBDEVFS_RELEASEINTERFACE</c>: <c>_IOR('U', 16, unsigned int)</c>, argument is the interface number.
    /// <para><c>USBDEVFS_RELEASEINTERFACE</c>：<c>_IOR('U', 16, unsigned int)</c>，参数为接口号。</para>
    /// </summary>
    public const uint ReleaseInterface = 0x80045510;

    /// <summary>
    /// <c>USBDEVFS_BULK</c>: <c>_IOWR('U', 2, struct usbdevfs_bulktransfer)</c>.
    /// <para><c>USBDEVFS_BULK</c>：<c>_IOWR('U', 2, struct usbdevfs_bulktransfer)</c>。</para>
    /// </summary>
    public const uint Bulk = 0xC0185502;

    /// <summary>
    /// <c>USBDEVFS_CONTROL</c>: <c>_IOWR('U', 0, struct usbdevfs_ctrltransfer)</c>.
    /// <para><c>USBDEVFS_CONTROL</c>：<c>_IOWR('U', 0, struct usbdevfs_ctrltransfer)</c>。</para>
    /// </summary>
    public const uint Control = 0xC0185500;

    /// <summary>
    /// <c>USBDEVFS_RESET</c>: <c>_IO('U', 20)</c>, argument ignored.
    /// <para><c>USBDEVFS_RESET</c>：<c>_IO('U', 20)</c>，参数忽略。</para>
    /// </summary>
    public const uint Reset = 0x5514;

    /// <summary><c>int ioctl(int fd, unsigned long request, ...)</c> with a pointer argument.
    /// <para>以指针参数调用的 <c>int ioctl(int fd, unsigned long request, ...)</c>。</para>
    /// </summary>
    /// <param name="fd">The device descriptor. <para>设备描述符。</para></param>
    /// <param name="request">The request code. <para>请求码。</para></param>
    /// <param name="argument">A pointer to the request structure. <para>指向请求结构的指针。</para></param>
    /// <returns>Zero on success, or -1 with <c>errno</c> set. <para>成功返回 0，失败返回 -1 并设置 <c>errno</c>。</para></returns>
    [LibraryImport(LibC, EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Ioctl(IntPtr fd, uint request, IntPtr argument);

    /// <summary><c>int ioctl(int fd, unsigned long request, ...)</c> with an integer argument.
    /// <para>以整数参数调用的 <c>int ioctl(int fd, unsigned long request, ...)</c>。</para>
    /// </summary>
    /// <param name="fd">The device descriptor. <para>设备描述符。</para></param>
    /// <param name="request">The request code. <para>请求码。</para></param>
    /// <param name="argument">A scalar argument such as an interface number.
    /// <para>诸如接口号的标量参数。</para></param>
    /// <returns>Zero on success, or -1 with <c>errno</c> set. <para>成功返回 0，失败返回 -1 并设置 <c>errno</c>。</para></returns>
    [LibraryImport(LibC, EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Ioctl(IntPtr fd, uint request, int argument);

    /// <summary><c>int ioctl(int fd, unsigned long request, ...)</c> with no argument.
    /// <para>无参数调用的 <c>int ioctl(int fd, unsigned long request, ...)</c>。</para>
    /// </summary>
    /// <param name="fd">The device descriptor. <para>设备描述符。</para></param>
    /// <param name="request">The request code. <para>请求码。</para></param>
    /// <returns>Zero on success, or -1 with <c>errno</c> set. <para>成功返回 0，失败返回 -1 并设置 <c>errno</c>。</para></returns>
    [LibraryImport(LibC, EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Ioctl(IntPtr fd, uint request);
}

/// <summary>
/// <c>struct usbdevfs_bulktransfer</c> from <c>linux/usbdevice_fs.h</c>.
/// <para><c>linux/usbdevice_fs.h</c> 中的 <c>struct usbdevfs_bulktransfer</c>。</para>
/// </summary>
/// <remarks>
/// The kernel header pads the field after <c>ep</c> so that <c>len</c> is naturally aligned; the explicit
/// layout below reproduces that padding, because a reordered or unpadded struct transfers to the wrong offset.
/// <para>内核头文件在 <c>ep</c> 之后插入填充，使 <c>len</c> 自然对齐；下方显式布局复现该填充，因为字段错序或缺填充会使传输
/// 落到错误的偏移上。</para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbBulkTransfer
{
    /// <summary>The endpoint address. <para>端点地址。</para></summary>
    public uint Endpoint;

    /// <summary>The transfer length. <para>传输长度。</para></summary>
    public uint Length;

    /// <summary>The timeout in milliseconds. <para>超时（毫秒）。</para></summary>
    public uint Timeout;

    /// <summary>The data buffer pointer. <para>数据缓冲区指针。</para></summary>
    public IntPtr Data;
}

/// <summary>
/// <c>struct usbdevfs_ctrltransfer</c> from <c>linux/usbdevice_fs.h</c>.
/// <para><c>linux/usbdevice_fs.h</c> 中的 <c>struct usbdevfs_ctrltransfer</c>。</para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbControlTransfer
{
    /// <summary>bmRequestType. <para>bmRequestType。</para></summary>
    public byte RequestType;

    /// <summary>bRequest. <para>bRequest。</para></summary>
    public byte Request;

    /// <summary>wValue. <para>wValue。</para></summary>
    public ushort Value;

    /// <summary>wIndex. <para>wIndex。</para></summary>
    public ushort Index;

    /// <summary>wLength. <para>wLength。</para></summary>
    public ushort Length;

    /// <summary>The timeout in milliseconds. <para>超时（毫秒）。</para></summary>
    public uint Timeout;

    /// <summary>The data buffer pointer. <para>数据缓冲区指针。</para></summary>
    public IntPtr Data;
}