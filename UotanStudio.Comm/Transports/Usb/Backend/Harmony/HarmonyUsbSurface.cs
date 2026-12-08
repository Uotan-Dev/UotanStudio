using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Diagnostics;

using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// The mobile HarmonyOS USB surface: the USB Manager service enumerates, authorizes and hands over a descriptor.
/// <para>移动鸿蒙 USB 接口层：由 USB Manager 服务负责枚举、授权并交出描述符。</para>
/// </summary>
/// <remarks>
/// A mobile system exposes no device node of its own to an application, so nothing can be done without the
/// service: it lists devices, prompts the user, and returns the kernel descriptor once permission is held. The
/// descriptor is then driven with the documented <c>USBDEVFS_*</c> ioctls, which is the only transfer path an
/// application has here.
/// <para>移动系统不向应用暴露自有设备节点，因此脱离该服务无法做任何事：它列出设备、提示用户，并在权限成立后返回内核描述符。
/// 随后用文档化的 <c>USBDEVFS_*</c> ioctl 驱动该描述符，这是应用在此唯一的传输路径。</para>
/// <para>The service is reached through <c>libohusb_manager.so</c>, which exists only on a mobile system with the
/// USB Manager kit; every entry point reports the absence rather than throwing, so a desktop process that loads
/// this adapter simply reports itself unavailable.
/// 服务经 <c>libohusb_manager.so</c> 访问，该库只存在于具备 USB Manager 套件的移动系统；每个入口以报告缺失代替抛出，
/// 因此加载本适配器的桌面进程只会报告自身不可用。</para>
/// </remarks>
internal sealed class HarmonyUsbSurface : IHarmonyUsbSurface
{
    /// <summary>The shared instance of the surface. <para>接口层的共享实例。</para></summary>
    public static HarmonyUsbSurface Instance { get; } = new();

    /// <summary>The pending permission requests, keyed by the token handed to the service.
    /// <para>挂起的权限请求，以交给服务的令牌为键。</para>
    /// </summary>
    /// <remarks>
    /// The callback arrives on a service thread with only the <c>userContext</c> pointer this side supplied, so
    /// the reply is matched through that token and completed on the waiting async method.
    /// <para>回调在服务线程上只带着本侧提供的 <c>userContext</c> 指针到达，因此用该令牌匹配应答，并在等待中的异步方法上完成。</para>
    /// </remarks>
    private readonly ConcurrentDictionary<IntPtr, TaskCompletionSource<bool>> _pending = new();
    private static readonly HarmonyUsbPermissionCallback PermissionCallback = OnPermissionResult;

    /// <summary>Gets the interface form this surface presents.
    /// <para>获取本接口层呈现的接口形态。</para>
    /// </summary>
    public UsbHostForm Form => UsbHostForm.Mobile;

    /// <inheritdoc/>
    public bool IsAvailable => HarmonyUsbHost.IsHarmonyOs && CanLoadService();

    /// <inheritdoc/>
    public IReadOnlyList<HarmonyUsbDeviceRecord> Enumerate()
    {
        if (!IsAvailable)
        {
            return [];
        }

        try
        {
            var code = HarmonyUsbManagerApi.GetUsbDeviceList(out var pointer, out var count);
            if (code != HarmonyUsbManagerApi.Success || pointer == IntPtr.Zero)
            {
                UsbTrace.Log($"HarmonyUsbSurface: OH_UsbManager_GetUsbDeviceList returned {code}.");
                return [];
            }

            try
            {
                var devices = new List<HarmonyUsbDeviceRecord>((int)count);
                for (var index = 0; index < count; index++)
                {
                    var device = Marshal.PtrToStructure<HarmonyUsbManagerUsbDevice>(IntPtr.Add(pointer, index * Marshal.SizeOf<HarmonyUsbManagerUsbDevice>()));
                    devices.Add(Project(device));
                }

                UsbTrace.Log($"HarmonyUsbSurface: enumerated {devices.Count} device(s) through the USB Manager service.");
                return devices;
            }
            finally
            {
                HarmonyUsbManagerApi.FreeUsbDeviceList(pointer, count);
            }
        }
        catch (DllNotFoundException)
        {
            return [];
        }
        catch (EntryPointNotFoundException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public bool HasPermission(string deviceName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceName))
        {
            return false;
        }

        try
        {
            return HarmonyUsbManagerApi.HasPermission(deviceName, out var granted) == HarmonyUsbManagerApi.Success && granted != 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Asks the USB Manager service for access to a device. An existing grant answers immediately, so the user is
    /// never re-prompted.
    /// <para>向 USB Manager 服务申请设备访问权限。已获授权时立即返回，不会重复询问用户。</para>
    /// </summary>
    /// <param name="deviceName">Device name the service enumerates. <para>服务枚举出的设备名。</para></param>
    /// <param name="cancellationToken">Cancels the wait. The platform shows its own dialog, which the caller can
    /// abandon but not dismiss, so cancelling stops the wait without claiming the dialog was closed.
    /// <para>取消本次等待。平台显示自己的对话框，调用方可放弃等待但无法关闭它，因此取消只停止等待，并不
    /// 宣称对话框已关闭。</para></param>
    /// <returns><see langword="true"/> when permission is granted, <see langword="false"/> when the service
    /// refuses or the surface is unavailable.
    /// <para>获得授权时为 <see langword="true"/>；服务拒绝或接口不可用时为 <see langword="false"/>。</para></returns>
    public async ValueTask<bool> RequestPermissionAsync(string deviceName, CancellationToken cancellationToken)
    {
        if (HasPermission(deviceName))
        {
            return true;
        }

        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceName))
        {
            return false;
        }

        var token = (IntPtr)Random.Shared.NextInt64(1, long.MaxValue);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[token] = completion;
        try
        {
            var code = HarmonyUsbManagerApi.RequestPermission(deviceName, PermissionCallback, token);
            if (code != HarmonyUsbManagerApi.Success)
            {
                UsbTrace.Log($"HarmonyUsbSurface: OH_UsbManager_RequestPermission returned {code}.");
                return false;
            }

            return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            _pending.TryRemove(token, out _);
        }
    }

    /// <summary>
    /// Opens a device by name once permission is held, returning a session over its kernel descriptor.
    /// <para>在权限成立后按名义打开设备，返回基于其内核描述符的会话。</para>
    /// </summary>
    /// <param name="record">The device to open. <para>要打开的设备。</para></param>
    /// <returns>The opened session, or <see langword="null"/> when the service refused.
    /// <para>已打开的会话；服务拒绝时为 <see langword="null"/>。</para></returns>
    public IHarmonyUsbSession? Open(HarmonyUsbDeviceRecord record)
    {
        if (!IsAvailable || record is null)
        {
            return null;
        }

        var request = new HarmonyUsbDeviceNative { BusNum = record.BusNum, DevAddress = record.DevAddress };
        var code = HarmonyUsbManagerApi.ConnectDevice(request, out var pipe);
        if (code != HarmonyUsbManagerApi.Success)
        {
            UsbTrace.Log($"HarmonyUsbSurface: OH_UsbManager_ConnectDevice({record.Name}) returned {code}.");
            return null;
        }

        var fdCode = HarmonyUsbManagerApi.GetFileDescriptor(pipe, out var fd);
        if (fdCode != HarmonyUsbManagerApi.Success || fd < 0)
        {
            _ = HarmonyUsbManagerApi.ClosePipe(pipe);
            UsbTrace.Log($"HarmonyUsbSurface: OH_UsbManager_GetFileDescriptor({record.Name}) returned {fdCode}.");
            return null;
        }

        return new HarmonyUsbSession(pipe, record, fd);
    }

    private static void OnPermissionResult(int errorCode, byte result, IntPtr userContext)
    {
        _ = errorCode;
        if (Instance._pending.TryGetValue(userContext, out var completion))
        {
            completion.TrySetResult(result != 0);
        }
    }

    private static bool CanLoadService()
    {
        try
        {
            return NativeLibrary.TryLoad("libohusb_manager.so", out _);
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    private static HarmonyUsbDeviceRecord Project(HarmonyUsbManagerUsbDevice device)
    {
        var interfaces = new List<HarmonyUsbInterfaceRecord>();
        for (var configIndex = 0; configIndex < device.ConfigCount; configIndex++)
        {
            var config = Marshal.PtrToStructure<HarmonyUsbManagerUsbConfig>(IntPtr.Add(device.Configs, configIndex * Marshal.SizeOf<HarmonyUsbManagerUsbConfig>()));
            for (var interfaceIndex = 0; interfaceIndex < config.InterfaceCount; interfaceIndex++)
            {
                var iface = Marshal.PtrToStructure<HarmonyUsbManagerUsbInterface>(IntPtr.Add(config.Interfaces, interfaceIndex * Marshal.SizeOf<HarmonyUsbManagerUsbInterface>()));
                var endpoints = new List<HarmonyUsbEndpointRecord>((int)iface.EndpointCount);
                for (var endpointIndex = 0; endpointIndex < iface.EndpointCount; endpointIndex++)
                {
                    var endpoint = Marshal.PtrToStructure<HarmonyUsbManagerUsbEndpoint>(IntPtr.Add(iface.Endpoints, (int)endpointIndex * Marshal.SizeOf<HarmonyUsbManagerUsbEndpoint>()));
                    endpoints.Add(new HarmonyUsbEndpointRecord(
                        endpoint.Address,
                        endpoint.Attributes,
                        endpoint.Interval,
                        endpoint.MaxPacketSize,
                        endpoint.InterfaceId));
                }

                interfaces.Add(new HarmonyUsbInterfaceRecord(
                    iface.Id,
                    iface.Class,
                    iface.SubClass,
                    iface.Protocol,
                    iface.AlternateSetting,
                    endpoints));
            }
        }

        return new HarmonyUsbDeviceRecord(
            device.BusNum,
            device.DevAddress,
            Str(device.Name),
            device.VendorId,
            device.ProductId,
            device.Class,
            device.SubClass,
            device.Protocol,
            Str(device.ManufacturerName),
            Str(device.ProductName),
            Str(device.Version),
            interfaces);
    }

    private static string Str(IntPtr pointer) => pointer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(pointer) ?? string.Empty;
}