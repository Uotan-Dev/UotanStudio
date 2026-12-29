using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.Win32API;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.WinUSBAPI;


namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal partial class WinUSBDevice : UsbDevice, IUsbDeviceReopenable
{
    private const int WinUsbDefaultTimeoutMs = UsbTransferPolicies.WinUsbDefaultTimeoutMs;
    private const int ERROR_SEM_TIMEOUT = 121;
    private const int ERROR_TIMEOUT = 146;
    private const int ERROR_CRC = 23;
    private const int ERROR_NO_DATA = 232;
    private const int ERROR_DEVICE_NOT_CONNECTED = 1167;
    private const int ERROR_NO_SUCH_DEVICE = 433;
    private const int ERROR_DEVICE_REMOVED = 1617;
    private const int ERROR_NOT_FOUND = 1168;
    private const int ERROR_OPERATION_ABORTED = 995;

    internal UsbSessionOptions? SessionOptions { get; set; }

    public override int DefaultTimeoutMs => SessionOptions?.DefaultTimeoutMs ?? WinUsbDefaultTimeoutMs;

    private bool RawIoEnabled =>
        SessionOptions?.EnableRawIo == true || SessionOptions?.AllowPartialReads == true;

    private ushort ReadPipeMaxPacketSize;

    /// <summary>
    /// Clamps a bulk IN read length to the RAW_IO limit: with RAW_IO enabled a single read may
    /// request at most one <c>wMaxPacketSize</c>, so the length is capped while a short packet
    /// keeps its message-boundary semantics.
    /// <para>把批量 IN 读长钳制到 RAW_IO 上限：启用 RAW_IO 时单次读取最多请求一个
    /// <c>wMaxPacketSize</c>，因此对读长设置上限，同时短包保持其消息边界语义。</para>
    /// </summary>
    /// <param name="length">The requested read length. <para>请求的读长。</para></param>
    /// <returns>The length to pass to the native read. <para>传给原生读取的长度。</para></returns>
    private int ClampRawIoReadLength(int length)
        => RawIoEnabled && ReadPipeMaxPacketSize > 0 ? Math.Min(length, ReadPipeMaxPacketSize) : length;

    private byte _interfaceNum;
    private byte _readBulkID, _writeBulkID;

    public override byte EndpointIn => _readBulkID;
    public override byte EndpointOut => _writeBulkID;
    private SafeWinUsbHandle _winUsbHandle = new(IntPtr.Zero);
    private SafeWinUsbHandle _rootWinUsbHandle = new(IntPtr.Zero);
    private SafeFileHandle _fileHandle = new(new IntPtr(-1), ownsHandle: true);
    private USBDeviceDescriptor _usbDeviceDescriptor;
    private USBDeviceConfigDescriptor _usbDeviceConfigDescriptor;
    private USBDeviceInterfaceDescriptor _usbDeviceInterfaceDescriptor;
    private int _configuredReadPipeTimeoutMs = -1;
    private int _configuredWritePipeTimeoutMs = -1;
    public override int CreateHandle()
    {
        int Fail(string step, int error)
        {
            UsbTrace.LogFormatted($"WinUSB: open of [{DevicePath}] failed at {step} with native error {error}.");
            _winUsbHandle.Dispose();
            _rootWinUsbHandle.Dispose();
            _fileHandle.Dispose();
            return error;
        }

        _winUsbHandle.Dispose();
        _rootWinUsbHandle.Dispose();
        _winUsbHandle = new SafeWinUsbHandle(IntPtr.Zero);
        _rootWinUsbHandle = new SafeWinUsbHandle(IntPtr.Zero);

        var hUsb = SimpleCreateHandle(DevicePath, true);
        if (hUsb == new IntPtr(-1))
        {
            return Fail("CreateFileW", Marshal.GetLastWin32Error());
        }

        _fileHandle = new SafeFileHandle(hUsb, ownsHandle: true);
        if (!WinUsb_Initialize(hUsb, out var winUsbHandle))
        {
            return Fail("WinUsb_Initialize", Marshal.GetLastWin32Error());
        }

        _winUsbHandle = new SafeWinUsbHandle(winUsbHandle);
        if (!WinUsb_GetCurrentAlternateSetting(_winUsbHandle.DangerousGetHandle(), out _interfaceNum))
        {
            return Fail("WinUsb_GetCurrentAlternateSetting", Marshal.GetLastWin32Error());
        }

        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<USBDeviceDescriptor>());
        if (!WinUsb_GetDescriptor(_winUsbHandle.DangerousGetHandle(), USB_DEVICE_DESCRIPTOR_TYPE, 0, 0, ptr, (uint)Marshal.SizeOf<USBDeviceDescriptor>(), out _))
        {
            Marshal.FreeHGlobal(ptr);
            return Fail("WinUsb_GetDescriptor(device)", Marshal.GetLastWin32Error());
        }
        _usbDeviceDescriptor = Marshal.PtrToStructure<USBDeviceDescriptor>(ptr);
        VendorId = _usbDeviceDescriptor.IdVendor;
        ProductId = _usbDeviceDescriptor.IdProduct;
        BcdUsb = _usbDeviceDescriptor.BcdUSB;
        Marshal.FreeHGlobal(ptr);

        ptr = Marshal.AllocHGlobal(Marshal.SizeOf<USBDeviceConfigDescriptor>());
        if (!WinUsb_GetDescriptor(_winUsbHandle.DangerousGetHandle(), USB_CONFIGURATION_DESCRIPTOR_TYPE, 0, 0, ptr, (uint)Marshal.SizeOf<USBDeviceConfigDescriptor>(), out _))
        {
            Marshal.FreeHGlobal(ptr);
            return Fail("WinUsb_GetDescriptor(configuration)", Marshal.GetLastWin32Error());
        }
        _usbDeviceConfigDescriptor = Marshal.PtrToStructure<USBDeviceConfigDescriptor>(ptr);
        uint totalConfigLength = _usbDeviceConfigDescriptor.WTotalLength;
        Marshal.FreeHGlobal(ptr);

        var parsedInterfaces = new List<UsbInterfaceInfo>();
        if (totalConfigLength >= Marshal.SizeOf<USBDeviceConfigDescriptor>())
        {
            ptr = Marshal.AllocHGlobal((int)totalConfigLength);
            try
            {
                if (WinUsb_GetDescriptor(_winUsbHandle.DangerousGetHandle(), USB_CONFIGURATION_DESCRIPTOR_TYPE, 0, 0, ptr, totalConfigLength, out var bytesTransferred) && bytesTransferred >= 9)
                {
                    parsedInterfaces.AddRange(ParseConfigurationDescriptor(ptr, (int)bytesTransferred));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        if (!WinUsb_QueryInterfaceSettings(_winUsbHandle.DangerousGetHandle(), _interfaceNum, out _usbDeviceInterfaceDescriptor))
        {
            return Fail("WinUsb_QueryInterfaceSettings", Marshal.GetLastWin32Error());
        }

        EnumeratedInterfaces = parsedInterfaces;

        var bindError = BindInterface(_interfaceNum);
        if (bindError != 0 && !(bindError == -1 && TryBindAssociatedDataInterface()))
        {
            return Fail("BindInterface", bindError);
        }

        if (CommTrace.IsEnabled(CommLogLevel.Debug))
        {
            CommTrace.Debug("usb",
                $"opened {DevicePath}: bound alt setting {_interfaceNum:X2} ({InterfaceClass:X2}/{InterfaceSubClass:X2}/{InterfaceProtocol:X2}), " +
                $"pipes in 0x{_readBulkID:X2}/out 0x{_writeBulkID:X2}; the device exposes {parsedInterfaces.Count} interface(s): " +
                DescribeInterfaces(parsedInterfaces));
        }

        uint speedLength = sizeof(uint);
        if (WinUsb_QueryDeviceInformation(_winUsbHandle.DangerousGetHandle(), DEVICE_SPEED, ref speedLength, out var deviceSpeed))
        {
            Speed = deviceSpeed switch
            {
                1 => UsbDeviceSpeed.Low,
                2 => UsbDeviceSpeed.Full,
                3 => UsbDeviceSpeed.High,
                4 => UsbDeviceSpeed.Super,
                5 => UsbDeviceSpeed.SuperPlus,
                _ => UsbDeviceSpeed.Unknown
            };
        }

        GetSerialNumber();
        ApplyPipePolicies();
        return 0;
    }

    /// <summary>
    /// Binds the WinUSB interface handle to one alternate setting: reads the interface descriptor and every
    /// pipe of that setting, records the first bulk IN/OUT pair, and reports the interface number from the
    /// descriptor (not the setting number).
    /// <para>把 WinUSB 接口句柄绑定到一个备用设置：读取该设置的接口描述符与全部管道，记录首对批量 IN/OUT，
    /// 并报告描述符里的接口号（而不是设置号）。</para>
    /// </summary>
    /// <param name="alternateSetting">The setting to bind; must be the one the device currently has active.
    /// <para>要绑定的设置；必须是设备当前激活的那个。</para></param>
    /// <returns>Zero on success, otherwise the native error or -1 when the setting has no bulk pair.
    /// <para>成功返回 0；否则返回原生错误，设置没有批量端点对时返回 -1。</para></returns>
    private int BindInterface(byte alternateSetting)
    {
        if (!WinUsb_QueryInterfaceSettings(_winUsbHandle.DangerousGetHandle(), alternateSetting, out _usbDeviceInterfaceDescriptor))
        {
            return Marshal.GetLastWin32Error();
        }

        _interfaceNum = alternateSetting;
        InterfaceClass = _usbDeviceInterfaceDescriptor.BInterfaceClass;
        InterfaceSubClass = _usbDeviceInterfaceDescriptor.BInterfaceSubClass;
        InterfaceProtocol = _usbDeviceInterfaceDescriptor.BInterfaceProtocol;
        InterfaceMetadataObserved = true;

        _readBulkID = 0;
        _writeBulkID = 0;
        ReadPipeMaxPacketSize = 0;
        var endpoints = new List<UsbEndpointInfo>();
        for (byte endpoint = 0; endpoint < _usbDeviceInterfaceDescriptor.BNumEndpoints; endpoint++)
        {
            if (!WinUsb_QueryPipe(_winUsbHandle.DangerousGetHandle(), alternateSetting, endpoint, out var pipeInfo))
            {
                return Marshal.GetLastWin32Error();
            }

            endpoints.Add(new UsbEndpointInfo
            {
                EndpointAddress = pipeInfo.PipeID,
                Attributes = (byte)pipeInfo.PipeType,
                MaxPacketSize = pipeInfo.MaximumPacketSize,
                Interval = pipeInfo.Interval
            });
            if (pipeInfo.PipeType != WinUSBPipeType.UsbdPipeTypeBulk)
            {
                continue;
            }

            if ((pipeInfo.PipeID & USB_ENDPOINT_DIRECTION_MASK) != 0)
            {
                if (_readBulkID == 0)
                {
                    _readBulkID = pipeInfo.PipeID;
                    ReadPipeMaxPacketSize = pipeInfo.MaximumPacketSize;
                }
            }
            else if (_writeBulkID == 0)
            {
                _writeBulkID = pipeInfo.PipeID;
            }
        }

        Interfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = _usbDeviceInterfaceDescriptor.BInterfaceNumber,
                Class = _usbDeviceInterfaceDescriptor.BInterfaceClass,
                SubClass = _usbDeviceInterfaceDescriptor.BInterfaceSubClass,
                Protocol = _usbDeviceInterfaceDescriptor.BInterfaceProtocol,
                Endpoints = endpoints
            }
        ];

        return _readBulkID == 0 || _writeBulkID == 0 ? -1 : 0;
    }

    /// <summary>
    /// Binds bulk I/O to an associated CDC data interface when the opened interface is the CDC
    /// control interface and exposes no bulk pair. The opened interface triple is kept as the
    /// device identity so discovery keys and filter matches stay stable.
    /// <para>当 CDC 控制接口没有批量端点对时，将批量传输绑定到关联数据接口，保持原接口三元组作为设备标识。</para></summary>
    private bool TryBindAssociatedDataInterface()
    {
        if (InterfaceClass != 0x02)
        {
            return false;
        }

        var primaryClass = InterfaceClass;
        var primarySubClass = InterfaceSubClass;
        var primaryProtocol = InterfaceProtocol;
        const int MaxAssociatedInterfaces = 8;

        for (byte index = 0; index < MaxAssociatedInterfaces; index++)
        {
            if (!WinUsb_GetAssociatedInterface(_winUsbHandle.DangerousGetHandle(), index, out var associated))
            {
                break;
            }

            var candidate = new SafeWinUsbHandle(associated);
            var adopted = false;
            try
            {
                if (!WinUsb_GetCurrentAlternateSetting(associated, out var altSetting) ||
                    !WinUsb_QueryInterfaceSettings(associated, altSetting, out var descriptor) ||
                    descriptor.BInterfaceClass != 0x0A)
                {
                    continue;
                }

                var hasBulkIn = false;
                var hasBulkOut = false;
                for (byte pipeIndex = 0; pipeIndex < descriptor.BNumEndpoints; pipeIndex++)
                {
                    if (!WinUsb_QueryPipe(associated, altSetting, pipeIndex, out var pipe))
                    {
                        hasBulkIn = false;
                        hasBulkOut = false;
                        break;
                    }

                    if (pipe.PipeType != WinUSBPipeType.UsbdPipeTypeBulk)
                    {
                        continue;
                    }

                    if ((pipe.PipeID & USB_ENDPOINT_DIRECTION_MASK) != 0)
                    {
                        hasBulkIn = true;
                    }
                    else
                    {
                        hasBulkOut = true;
                    }
                }

                if (!hasBulkIn || !hasBulkOut)
                {
                    continue;
                }

                var primary = _winUsbHandle;
                _rootWinUsbHandle = primary;
                _winUsbHandle = candidate;
                _interfaceNum = altSetting;
                var bindError = BindInterface(altSetting);
                if (bindError == 0)
                {
                    InterfaceClass = primaryClass;
                    InterfaceSubClass = primarySubClass;
                    InterfaceProtocol = primaryProtocol;
                    UsbTrace.LogFormatted(
                        $"WinUSB: bound associated CDC data interface {descriptor.BInterfaceNumber} (0A/{descriptor.BInterfaceSubClass:X2}/{descriptor.BInterfaceProtocol:X2}) with pipes 0x{_readBulkID:X2}/0x{_writeBulkID:X2}; the opened interface {primaryClass:X2}/{primarySubClass:X2}/{primaryProtocol:X2} stays the identity.");
                    adopted = true;
                    return true;
                }

                UsbTrace.LogFormatted(
                    $"WinUSB: associated CDC data interface {descriptor.BInterfaceNumber} could not be bound (native error {bindError}).");
                _winUsbHandle = primary;
                _rootWinUsbHandle = new SafeWinUsbHandle(IntPtr.Zero);
                InterfaceClass = primaryClass;
                InterfaceSubClass = primarySubClass;
                InterfaceProtocol = primaryProtocol;
            }
            finally
            {
                if (!adopted)
                {
                    candidate.Dispose();
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Writes the per-pipe policies shared by handle creation and an alternate-setting switch. Pipe policies
    /// belong to the pipe, and WinUSB forgets them when the binding changes, so the timeout caches are
    /// dropped first and every policy is written again.
    /// <para>写入句柄创建与备用设置切换共用的逐管道策略。管道策略属于管道，WinUSB 在绑定变化后会忘记它们，
    /// 因此先丢弃超时缓存再重新写入全部策略。</para>
    /// </summary>
    private void ApplyPipePolicies()
    {
        _configuredReadPipeTimeoutMs = -1;
        _configuredWritePipeTimeoutMs = -1;
        byte bTrue = 1;
        byte bFalse = 0;

        if (!WinUsb_SetPipePolicy(_winUsbHandle.DangerousGetHandle(), _readBulkID, AUTO_CLEAR_STALL, 1, ref bTrue))
        {
            UsbTrace.LogFormatted($"WinUSB: AUTO_CLEAR_STALL policy on bulk IN pipe 0x{_readBulkID:X2} failed err={Marshal.GetLastWin32Error()}.");
        }

        if (!WinUsb_SetPipePolicy(_winUsbHandle.DangerousGetHandle(), _writeBulkID, AUTO_CLEAR_STALL, 1, ref bTrue))
        {
            UsbTrace.LogFormatted($"WinUSB: AUTO_CLEAR_STALL policy on bulk OUT pipe 0x{_writeBulkID:X2} failed err={Marshal.GetLastWin32Error()}.");
        }

        SetReadPipeTimeout(SessionOptions?.ReadPipeTimeoutMs ?? DefaultTimeoutMs);
        SetWritePipeTimeout(SessionOptions?.WritePipeTimeoutMs ?? DefaultTimeoutMs);

        var readRawIo = RawIoEnabled ? bTrue : bFalse;
        if (!WinUsb_SetPipePolicy(_winUsbHandle.DangerousGetHandle(), _readBulkID, RAW_IO, 1, ref readRawIo))
        {
            UsbTrace.LogFormatted($"WinUSB: RAW_IO policy on bulk IN pipe 0x{_readBulkID:X2} failed err={Marshal.GetLastWin32Error()}.");
        }

        if (!WinUsb_SetPipePolicy(_winUsbHandle.DangerousGetHandle(), _writeBulkID, SHORT_PACKET_TERMINATE, 1, ref bFalse))
        {
            UsbTrace.LogFormatted($"WinUSB: SHORT_PACKET_TERMINATE policy on bulk OUT pipe 0x{_writeBulkID:X2} failed err={Marshal.GetLastWin32Error()}.");
        }
    }

    /// <summary>
    /// Switches the bound interface to another alternate setting through WinUSB's own API, then re-reads the
    /// pipes because the previous setting's pipe information no longer applies.
    /// <para>经 WinUSB 自身的 API 把已绑定接口切换到另一个备用设置，然后重新读取管道，因为旧设置的管道信息不再适用。</para>
    /// </summary>
    /// <param name="interfaceNumber">The interface number requested by the caller; must be the one this handle binds.
    /// <para>调用方请求的接口号；必须是本句柄绑定的那个。</para></param>
    /// <param name="altSetting">The alternate setting to activate. <para>要激活的备用设置。</para></param>
    /// <exception cref="UsbDeviceHandleClosedException">The handle has been closed. <para>句柄已关闭。</para></exception>
    /// <exception cref="NotSupportedException">The interface number is not the one this session binds.
    /// <para>接口号不是本会话绑定的那个。</para></exception>
    /// <exception cref="Win32Exception">WinUSB rejected the setting change. <para>WinUSB 拒绝了该设置切换。</para></exception>
    /// <exception cref="IOException">The new setting does not expose a bulk IN/OUT pair. <para>新设置没有批量 IN/OUT 端点对。</para></exception>
    public override void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting)
    {
        if (!_winUsbHandle.IsInvalid && interfaceNumber != _usbDeviceInterfaceDescriptor.BInterfaceNumber)
        {
            throw new NotSupportedException(
                $"WinUSB binds interface {_usbDeviceInterfaceDescriptor.BInterfaceNumber}; interface {interfaceNumber} is not open in this session.");
        }

        var usb = AcquireWinUsbHandle();
        try
        {
            if (!WinUsb_SetCurrentAlternateSetting(usb, altSetting))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            ReleaseWinUsbHandle();
        }

        var bindError = BindInterface(altSetting);
        if (bindError != 0)
        {
            throw new IOException(
                $"WinUSB alternate setting {altSetting} could not be bound (native error {bindError}); the setting must expose one bulk IN and one bulk OUT pipe.");
        }

        ApplyPipePolicies();
    }

    /// <summary>
    /// WinUSB cannot change the device configuration on an interface handle that is already initialized;
    /// selecting another configuration requires closing and reopening the device.
    /// <para>WinUSB 无法在已初始化的接口句柄上切换设备配置；选择其它配置必须先关闭再重新打开设备。</para>
    /// </summary>
    /// <param name="configuration">The configuration value the caller asked for. <para>调用方请求的配置值。</para></param>
    /// <exception cref="NotSupportedException">Always; reopen the device instead. <para>总是抛出；应重新打开设备。</para></exception>
    public override void SetConfiguration(byte configuration)
        => throw new NotSupportedException(
            "WinUSB cannot change the device configuration on an open interface handle; reopen the device with the target configuration instead.");

    /// <summary>
    /// Adds an explicit reference to the WinUSB interface handle and reports the raw pointer,
    /// or returns <see langword="false"/> when the handle is already invalid or disposed. Every
    /// successful acquisition must be paired with <see cref="ReleaseWinUsbHandle"/> in a finally
    /// block so Dispose cannot free the interface while a synchronous native call is in flight.
    /// <para>为 WinUSB 接口句柄显式加引用并报告裸指针；句柄已失效或已释放时返回
    /// <see langword="false"/>。每次成功获取都必须在 finally 中与 <see cref="ReleaseWinUsbHandle"/>
    /// 配对，使 Dispose 无法在同步原生调用进行中释放接口。</para>
    /// </summary>
    /// <param name="handle">The raw interface handle when the acquisition succeeded. <para>获取成功时的原生接口句柄。</para></param>
    /// <returns><see langword="true"/> when a reference was taken. <para>成功取得引用时为 <see langword="true"/>。</para></returns>
    private bool TryAcquireWinUsbHandle(out IntPtr handle)
    {
        var held = false;
        try
        {
            _winUsbHandle.DangerousAddRef(ref held);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            held = false;
        }

        if (held && !_winUsbHandle.IsInvalid)
        {
            handle = _winUsbHandle.DangerousGetHandle();
            return true;
        }

        if (held)
        {
            _winUsbHandle.DangerousRelease();
        }

        handle = IntPtr.Zero;
        return false;
    }

    /// <summary>
    /// Acquires the WinUSB interface handle for a synchronous native call, converting the
    /// check-then-use window against <see cref="Dispose"/> into an explicit failure instead of
    /// dereferencing a freed interface pointer.
    /// <para>为同步原生调用获取 WinUSB 接口句柄，把与 <see cref="Dispose"/> 之间的
    /// check-then-use 窗口转为显式失败，而不是解引用已释放的接口指针。</para>
    /// </summary>
    /// <returns>The raw interface handle with a reference held. <para>已持有引用的原生接口句柄。</para></returns>
    /// <exception cref="UsbDeviceHandleClosedException">The handle was disposed or became invalid before the reference could be taken. <para>句柄在取得引用前已释放或失效。</para></exception>
    private IntPtr AcquireWinUsbHandle()
        => TryAcquireWinUsbHandle(out var handle)
            ? handle
            : throw new UsbDeviceHandleClosedException("Device handle is closed.");

    /// <summary>
    /// Releases one reference taken by <see cref="TryAcquireWinUsbHandle"/> or
    /// <see cref="AcquireWinUsbHandle"/>.
    /// <para>释放由 <see cref="TryAcquireWinUsbHandle"/> 或 <see cref="AcquireWinUsbHandle"/>
    /// 取得的一个引用。</para>
    /// </summary>
    private void ReleaseWinUsbHandle() => _winUsbHandle.DangerousRelease();

    /// <summary>
    /// Acquires the interface handle used for device-level control transfers: the root handle when bulk
    /// I/O was rebound to an associated interface, otherwise the bound handle.
    /// <para>获取设备级控制传输的接口句柄；批量传输绑定到关联接口时取根句柄，否则取绑定句柄。</para></summary>
    private bool TryAcquireControlWinUsbHandle(out IntPtr handle)
    {
        var owner = _rootWinUsbHandle.IsInvalid ? _winUsbHandle : _rootWinUsbHandle;
        var held = false;
        try
        {
            owner.DangerousAddRef(ref held);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            held = false;
        }

        if (held && !owner.IsInvalid)
        {
            handle = owner.DangerousGetHandle();
            return true;
        }

        if (held)
        {
            owner.DangerousRelease();
        }

        handle = IntPtr.Zero;
        return false;
    }

    private IntPtr AcquireControlWinUsbHandle()
        => TryAcquireControlWinUsbHandle(out var handle)
            ? handle
            : throw new UsbDeviceHandleClosedException("Device handle is closed.");

    private void ReleaseControlWinUsbHandle()
        => (_rootWinUsbHandle.IsInvalid ? _winUsbHandle : _rootWinUsbHandle).DangerousRelease();

    /// <summary>
    /// Applies the PIPE_TRANSFER_TIMEOUT policy to the bulk IN pipe (cached per direction).
    /// <para>向批量 IN 管道应用 PIPE_TRANSFER_TIMEOUT 策略（按方向缓存）。</para>
    /// </summary>
    private void SetReadPipeTimeout(int timeoutMs) => SetPipeTimeout(_readBulkID, timeoutMs, ref _configuredReadPipeTimeoutMs);

    /// <summary>
    /// Applies the PIPE_TRANSFER_TIMEOUT policy to the bulk OUT pipe (cached per direction).
    /// <para>向批量 OUT 管道应用 PIPE_TRANSFER_TIMEOUT 策略（按方向缓存）。</para>
    /// </summary>
    private void SetWritePipeTimeout(int timeoutMs) => SetPipeTimeout(_writeBulkID, timeoutMs, ref _configuredWritePipeTimeoutMs);

    /// <summary>
    /// Normalizes a managed timeout to the PIPE_TRANSFER_TIMEOUT value: the infinite sentinel becomes <c>0</c>
    /// (no timeout), and zero or negative budgets fall back to the session default exactly as every chunk path
    /// does, so a session option of zero cannot silently turn into an unbounded pipe wait.
    /// <para>把托管超时规范化为 PIPE_TRANSFER_TIMEOUT 取值：无限哨兵变为 <c>0</c>（不设超时），
    /// 零或负预算与所有分块路径一样回退到会话默认值，使会话选项取零时不会静默变成无期限管道等待。</para>
    /// </summary>
    /// <param name="timeoutMs">The requested timeout in milliseconds. <para>请求的毫秒超时。</para></param>
    /// <param name="defaultTimeoutMs">The session default timeout. <para>会话默认超时。</para></param>
    /// <returns>The PIPE_TRANSFER_TIMEOUT value in milliseconds. <para>PIPE_TRANSFER_TIMEOUT 的毫秒值。</para></returns>
    internal static int ToPipeTimeoutMs(int timeoutMs, int defaultTimeoutMs)
    {
        var normalized = UsbTransferPolicies.NormalizeTimeout(timeoutMs, defaultTimeoutMs);
        return normalized == UsbTransferPolicies.InfiniteTimeoutMs ? 0 : normalized;
    }

    private void SetPipeTimeout(byte pipeId, int timeoutMs, ref int cache)
    {
        var effective = ToPipeTimeoutMs(timeoutMs, DefaultTimeoutMs);
        if (effective < 0)
        {
            return;
        }

        if (Volatile.Read(ref cache) == effective)
        {
            return;
        }

        if (!TryAcquireWinUsbHandle(out var usb))
        {
            return;
        }

        try
        {
            var timeout = (uint)effective;
            if (!WinUsb_SetPipePolicy(usb, pipeId, PIPE_TRANSFER_TIMEOUT, 4, ref timeout))
            {
                UsbTrace.LogFormatted($"WinUSB: PIPE_TRANSFER_TIMEOUT on pipe 0x{pipeId:X2} ({effective} ms) failed err={Marshal.GetLastWin32Error()}.");
            }

            Volatile.Write(ref cache, effective);
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

    public override void Reset()
    {
        if (!_winUsbHandle.IsInvalid)
        {
            WinUsb_ResetPipe(_winUsbHandle.DangerousGetHandle(), _readBulkID);
            WinUsb_ResetPipe(_winUsbHandle.DangerousGetHandle(), _writeBulkID);
        }
    }

    public override void Dispose()
    {
        _winUsbHandle.Dispose();
        _rootWinUsbHandle.Dispose();
        _fileHandle.Dispose();
    }

    /// <summary>
    /// Closes the WinUSB interface handle and opens the same device path again, which is how the Amlogic SPL
    /// receives one <c>WR_LARGE_MEM</c> control per opened handle.
    /// <para>关闭 WinUSB 接口句柄并在同一设备路径上重新打开，使 Amlogic SPL 每个已打开句柄接收一次
    /// <c>WR_LARGE_MEM</c> 控制。</para>
    /// </summary>
    public void Reopen()
    {
        _winUsbHandle.Dispose();
        _rootWinUsbHandle.Dispose();
        _fileHandle.Dispose();
        var result = CreateHandle();
        if (result != 0)
        {
            throw new Win32Exception(result, OpenFailureDetail);
        }
    }

    /// <summary>
    /// Renders every interface in the device's configuration descriptor with its class triple and endpoints, so a log
    /// shows which interface actually owns the pipes that were bound.
    /// <para>渲染设备配置描述符中的每个接口、其类别三元组与端点，使日志能看出被绑定的管道究竟属于哪个接口。</para>
    /// </summary>
    /// <param name="interfaces">Interfaces parsed from the configuration descriptor; may be empty.
    /// <para>从配置描述符解析出的接口；可能为空。</para></param>
    /// <returns>One-line inventory such as <c>#00 FF/42/01 eps [0x86/02/512B, 0x03/02/512B]</c>.
    /// <para>单行清单，例如 <c>#00 FF/42/01 eps [0x86/02/512B, 0x03/02/512B]</c>。</para></returns>
    private static string DescribeInterfaces(List<UsbInterfaceInfo> interfaces)
    {
        if (interfaces.Count == 0)
        {
            return "none parsed";
        }

        var builder = new System.Text.StringBuilder();
        foreach (var iface in interfaces)
        {
            if (builder.Length > 0)
            {
                builder.Append("; ");
            }

            builder.Append($"#{iface.InterfaceNumber:X2} {iface.Class:X2}/{iface.SubClass:X2}/{iface.Protocol:X2} eps [");
            builder.Append(string.Join(", ", iface.Endpoints.Select(endpoint =>
                $"0x{endpoint.EndpointAddress:X2}/{endpoint.Attributes:X2}/{endpoint.MaxPacketSize}B")));
            builder.Append(']');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Parses a raw USB configuration descriptor buffer into interface/endpoint metadata, so a multi-interface
    /// device reports every interface instead of only the WinUSB-bound one.
    /// <para>将原始 USB 配置描述符缓冲区解析为接口/端点元数据，使多接口设备报告全部接口，而非仅 WinUSB 绑定的接口。</para>
    /// </summary>
    /// <param name="buffer">Pointer to the raw configuration descriptor. <para>原始配置描述符指针。</para></param>
    /// <param name="length">Total bytes available. <para>可用总字节数。</para></param>
    /// <returns>The parsed interfaces with their endpoints. <para>解析出的接口及其端点。</para></returns>
    private static List<UsbInterfaceInfo> ParseConfigurationDescriptor(IntPtr buffer, int length)
        => UsbConfigurationDescriptorParser.Parse(buffer, length);
}