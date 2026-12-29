using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

internal static partial class HarmonyUsbFsIoctl
{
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
    /// <para>批量传输请求 <c>USBDEVFS_BULK</c>：<c>_IOWR('U', 2, struct usbdevfs_bulktransfer)</c>。</para>
    /// </summary>
    public const uint Bulk = 0xC0185502;

    /// <summary>
    /// <c>USBDEVFS_CONTROL</c>: <c>_IOWR('U', 0, struct usbdevfs_ctrltransfer)</c>.
    /// <para>控制传输请求 <c>USBDEVFS_CONTROL</c>：<c>_IOWR('U', 0, struct usbdevfs_ctrltransfer)</c>。</para>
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

[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbControlTransfer
{
    /// <summary>bmRequestType. <para>请求类型：bmRequestType。</para></summary>
    public byte RequestType;

    /// <summary>bRequest. <para>请求码：bRequest。</para></summary>
    public byte Request;

    /// <summary>wValue. <para>请求值：wValue。</para></summary>
    public ushort Value;

    /// <summary>wIndex. <para>请求索引：wIndex。</para></summary>
    public ushort Index;

    /// <summary>wLength. <para>数据长度：wLength。</para></summary>
    public ushort Length;

    /// <summary>The timeout in milliseconds. <para>超时（毫秒）。</para></summary>
    public uint Timeout;

    /// <summary>The data buffer pointer. <para>数据缓冲区指针。</para></summary>
    public IntPtr Data;
}