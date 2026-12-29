using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

internal static partial class HarmonyUsbManagerApi
{
    private const string LibName = "libohusb_manager.so";

    /// <summary><c>OH_USBMANAGER_SUCCESS</c>. <para>操作成功：<c>OH_USBMANAGER_SUCCESS</c>。</para></summary>
    public const int Success = 0;

    /// <summary><c>OH_USBMANAGER_ERROR_PERMISSION_DENIED</c>. <para>权限不足：<c>OH_USBMANAGER_ERROR_PERMISSION_DENIED</c>。</para></summary>
    public const int ErrorPermissionDenied = 14400001;

    /// <summary><c>OH_USBMANAGER_ERROR_SERVICE_EXCEPTION</c>. <para>服务异常：<c>OH_USBMANAGER_ERROR_SERVICE_EXCEPTION</c>。</para></summary>
    public const int ErrorServiceException = 14400004;

    /// <summary><c>OH_USBMANAGER_ERROR_NO_DEVICE</c>. <para>设备不存在：<c>OH_USBMANAGER_ERROR_NO_DEVICE</c>。</para></summary>
    public const int ErrorNoDevice = 14400008;

    /// <summary><c>OH_USBMANAGER_ERROR_IO_ERROR</c>. <para>输入输出错误：<c>OH_USBMANAGER_ERROR_IO_ERROR</c>。</para></summary>
    public const int ErrorIo = 14400012;

    /// <summary><c>OH_USBMANAGER_ERROR_INVALID_PARAMETER</c>. <para>参数无效：<c>OH_USBMANAGER_ERROR_INVALID_PARAMETER</c>。</para></summary>
    public const int ErrorInvalidParameter = 14400014;

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_GetUsbDeviceList(OH_UsbManager_UsbDevice **devices, uint32_t *deviceCount)</c>.
    /// <para><c>OH_UsbManager_GetUsbDeviceList</c>。</para>
    /// </summary>
    /// <param name="devices">Receives the allocated device array. <para>接收已分配的设备数组。</para></param>
    /// <param name="deviceCount">Receives the element count. <para>接收元素数量。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_GetUsbDeviceList")]
    public static partial int GetUsbDeviceList(out IntPtr devices, out uint deviceCount);

    /// <summary>
    /// <c>void OH_UsbManager_FreeUsbDeviceList(OH_UsbManager_UsbDevice *devices, uint32_t deviceCount)</c>.
    /// <para><c>OH_UsbManager_FreeUsbDeviceList</c>。</para>
    /// </summary>
    /// <param name="devices">The device array. <para>设备数组。</para></param>
    /// <param name="deviceCount">The element count. <para>元素数量。</para></param>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_FreeUsbDeviceList")]
    public static partial void FreeUsbDeviceList(IntPtr devices, uint deviceCount);

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_HasPermission(const char *deviceName, bool *result)</c>.
    /// <para><c>OH_UsbManager_HasPermission</c>。</para>
    /// </summary>
    /// <param name="deviceName">The device name. <para>设备名。</para></param>
    /// <param name="result">Receives whether permission is held. <para>接收是否持有权限。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_HasPermission")]
    public static partial int HasPermission([MarshalAs(UnmanagedType.LPUTF8Str)] string deviceName, out byte result);

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_RequestPermission(const char *deviceName, OH_UsbManager_PermissionCallback callback, void *userContext)</c>.
    /// <para><c>OH_UsbManager_RequestPermission</c>。</para>
    /// </summary>
    /// <param name="deviceName">The device name. <para>设备名。</para></param>
    /// <param name="callback">The completion callback. <para>完成回调。</para></param>
    /// <param name="userContext">The context passed through to the callback.
    /// <para>透传给回调的上下文。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_RequestPermission")]
    public static partial int RequestPermission(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceName,
        HarmonyUsbPermissionCallback callback,
        IntPtr userContext);

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_ConnectDevice(const OH_UsbManager_UsbDevice *device, OH_UsbManager_UsbPipe *pipe)</c>.
    /// <para><c>OH_UsbManager_ConnectDevice</c>。</para>
    /// </summary>
    /// <param name="device">The device, of which only <c>busNum</c> and <c>devAddress</c> are read.
    /// <para>设备；只读取其 <c>busNum</c> 与 <c>devAddress</c>。</para></param>
    /// <param name="pipe">Receives the opened pipe. <para>接收已打开的管道。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_ConnectDevice")]
    public static partial int ConnectDevice(in HarmonyUsbDeviceNative device, out HarmonyUsbPipeNative pipe);

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_GetFileDescriptor(const OH_UsbManager_UsbPipe *pipe, int32_t *fd)</c>.
    /// <para><c>OH_UsbManager_GetFileDescriptor</c>。</para>
    /// </summary>
    /// <param name="pipe">The pipe. <para>管道。</para></param>
    /// <param name="fd">Receives the file descriptor. <para>接收文件描述符。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_GetFileDescriptor")]
    public static partial int GetFileDescriptor(in HarmonyUsbPipeNative pipe, out int fd);

    /// <summary>
    /// <c>OH_UsbManager_ErrorCode OH_UsbManager_ClosePipe(const OH_UsbManager_UsbPipe *pipe)</c>.
    /// <para><c>OH_UsbManager_ClosePipe</c>。</para>
    /// </summary>
    /// <param name="pipe">The pipe. <para>管道。</para></param>
    /// <returns>An <c>OH_UsbManager_ErrorCode</c>. <para><c>OH_UsbManager_ErrorCode</c>。</para></returns>
    [LibraryImport(LibName, EntryPoint = "OH_UsbManager_ClosePipe")]
    public static partial int ClosePipe(in HarmonyUsbPipeNative pipe);
}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void HarmonyUsbPermissionCallback(int errorCode, byte result, IntPtr userContext);

[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbPipeNative
{
    /// <summary>Bus number. <para>总线号。</para></summary>
    public byte BusNum;

    /// <summary>Device address. <para>设备地址。</para></summary>
    public byte DevAddress;
}

[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbDeviceNative
{
    /// <summary>Bus number. <para>总线号。</para></summary>
    public byte BusNum;

    /// <summary>Device address. <para>设备地址。</para></summary>
    public byte DevAddress;
}