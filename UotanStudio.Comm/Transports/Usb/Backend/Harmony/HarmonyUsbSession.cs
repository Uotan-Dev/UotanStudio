using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// An opened mobile HarmonyOS device: a USB Manager pipe plus the kernel descriptor it handed out.
/// <para>已打开的移动鸿蒙设备：一个 USB Manager 管道及其交出的内核描述符。</para>
/// </summary>
/// <remarks>
/// Closing is split the way the service defines it: the descriptor is the service's resource, so
/// <c>OH_UsbManager_ClosePipe</c> releases it and this type must not also close the integer. Interfaces are
/// claimed and transferred through the documented usbfs ioctls on that descriptor.
/// <para>关闭按服务的定义拆分：描述符属于服务资源，由 <c>OH_UsbManager_ClosePipe</c> 释放，本类型不得再关闭该整数。
/// 接口申请与传输经该描述符上文档化的 usbfs ioctl 完成。</para>
/// </remarks>
internal sealed class HarmonyUsbSession : IHarmonyUsbSession
{
    private readonly HarmonyUsbPipeNative _pipe;
    private readonly HarmonyUsbDeviceRecord _device;
    private readonly HashSet<byte> _claimed = [];
    private bool _disposed;

    /// <summary>Initializes the session. <para>初始化会话。</para></summary>
    /// <param name="pipe">The opened pipe. <para>已打开的管道。</para></param>
    /// <param name="device">The device record. <para>设备记录。</para></param>
    /// <param name="fileDescriptor">The kernel descriptor. <para>内核描述符。</para></param>
    public HarmonyUsbSession(HarmonyUsbPipeNative pipe, HarmonyUsbDeviceRecord device, int fileDescriptor)
    {
        _pipe = pipe;
        _device = device;
        FileDescriptor = fileDescriptor;
    }

    /// <summary>Gets the kernel descriptor the service handed out.
    /// <para>获取服务交出的内核描述符。</para>
    /// </summary>
    internal int FileDescriptor { get; }

    /// <summary>
    /// Claims an interface on the handed-out descriptor.
    /// <para>在交出的描述符上申请接口。</para>
    /// </summary>
    /// <param name="interfaceId">Interface number to claim. <para>要申请的接口编号。</para></param>
    /// <param name="force">Ignored: usbfs deliberately has no force flag, so the claim fails with
    /// <c>EBUSY</c> while a driver is bound and the caller must detach it through sysfs first. Reporting that
    /// refusal keeps the failure visible rather than pretending the kernel was asked to take the interface over.
    /// <para>忽略：usbfs 有意不提供强制标志，因此在驱动占用时申请以 <c>EBUSY</c> 失败，调用方须先经 sysfs
    /// 解除绑定。如实上报该拒绝，使失败保持可见，而不是假装已要求内核接管该接口。</para></param>
    /// <returns><see langword="true"/> when the interface was already claimed or the ioctl succeeded,
    /// <see langword="false"/> when the session is disposed or the kernel refused.
    /// <para>接口已申请或 ioctl 成功时为 <see langword="true"/>；会话已释放或内核拒绝时为 <see langword="false"/>。</para></returns>
    public bool ClaimInterface(byte interfaceId, bool force)
    {
        if (_disposed)
        {
            return false;
        }

        if (_claimed.Contains(interfaceId))
        {
            return true;
        }

        if (HarmonyUsbFsIoctl.Ioctl((IntPtr)FileDescriptor, HarmonyUsbFsIoctl.ClaimInterface, (int)interfaceId) != 0)
        {
            _ = force;
            return false;
        }

        _claimed.Add(interfaceId);
        return true;
    }

    /// <inheritdoc/>
    public bool ReleaseInterface(byte interfaceId)
    {
        if (_disposed || !_claimed.Remove(interfaceId))
        {
            return false;
        }

        return HarmonyUsbFsIoctl.Ioctl((IntPtr)FileDescriptor, HarmonyUsbFsIoctl.ReleaseInterface, (int)interfaceId) == 0;
    }

    /// <inheritdoc/>
    public int BulkTransfer(HarmonyUsbEndpointRecord endpoint, byte[] buffer, int offset, int length, int timeoutMs)
    {
        if (_disposed)
        {
            return HarmonyUsbManagerApi.ErrorNoDevice;
        }

        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var request = new HarmonyUsbBulkTransfer
            {
                Endpoint = endpoint.Address,
                Length = (uint)length,
                Timeout = (uint)Math.Max(timeoutMs, 0),
                Data = IntPtr.Add(pinned.AddrOfPinnedObject(), offset)
            };

            var requestPointer = Marshal.AllocHGlobal(Marshal.SizeOf<HarmonyUsbBulkTransfer>());
            try
            {
                Marshal.StructureToPtr(request, requestPointer, false);
                var result = HarmonyUsbFsIoctl.Ioctl((IntPtr)FileDescriptor, HarmonyUsbFsIoctl.Bulk, requestPointer);
                return result >= 0 ? result : -Marshal.GetLastWin32Error();
            }
            finally
            {
                Marshal.FreeHGlobal(requestPointer);
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <inheritdoc/>
    public int ControlTransfer(byte requestType, byte request, ushort value, ushort index, byte[]? buffer, int offset, int length, int timeoutMs)
    {
        if (_disposed)
        {
            return HarmonyUsbManagerApi.ErrorNoDevice;
        }

        GCHandle pinned = default;
        try
        {
            var data = IntPtr.Zero;
            if (buffer is not null && length > 0)
            {
                pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                data = IntPtr.Add(pinned.AddrOfPinnedObject(), offset);
            }

            var transfer = new HarmonyUsbControlTransfer
            {
                RequestType = requestType,
                Request = request,
                Value = value,
                Index = index,
                Length = (ushort)length,
                Timeout = (uint)Math.Max(timeoutMs, 0),
                Data = data
            };

            var requestPointer = Marshal.AllocHGlobal(Marshal.SizeOf<HarmonyUsbControlTransfer>());
            try
            {
                Marshal.StructureToPtr(transfer, requestPointer, false);
                var result = HarmonyUsbFsIoctl.Ioctl((IntPtr)FileDescriptor, HarmonyUsbFsIoctl.Control, requestPointer);
                return result >= 0 ? result : -Marshal.GetLastWin32Error();
            }
            finally
            {
                Marshal.FreeHGlobal(requestPointer);
            }
        }
        finally
        {
            if (pinned.IsAllocated)
            {
                pinned.Free();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _claimed.Clear();
        try
        {
            _ = HarmonyUsbManagerApi.ClosePipe(_pipe);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        _ = _device;
    }
}