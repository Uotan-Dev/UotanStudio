using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.Win32API;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

/// <summary>
/// Drives an interface bound to <c>libusb0.sys</c> (the system USB driver-win32) through its documented IOCTL protocol, with no
/// external native DLL dependency. This is the backend used by Amlogic's WorldCup Device driver on Windows, which
/// registers the generic USB device interface GUID and therefore cannot be opened through WinUSB.
/// <para>通过系统 USB 驱动-win32 公开的 IOCTL 协议直接驱动绑定在 <c>libusb0.sys</c> 上的接口，不依赖外部原生 DLL。
/// Amlogic 的 WorldCup Device 驱动在 Windows 上注册的是通用 USB 设备接口 GUID，无法经 WinUSB 打开，正是本后端的服务对象。</para>
/// </summary>
internal sealed class Libusb0Device : UsbDevice, IUsbDeviceReopenable
{
    /// <summary>Size of the shared <c>libusb_request</c> header: timeout plus the 20-byte union.</summary>
    /// <para>共享 <c>libusb_request</c> 头的大小：超时字段加 20 字节联合体。</para>
    private const int RequestSize = 24;

    /// <summary><c>LIBUSB_MAX_READ_WRITE</c> imposed by the system USB driver on a single bulk transfer.</summary>
    /// <para>系统 USB 驱动对单次批量传输施加的 <c>LIBUSB_MAX_READ_WRITE</c> 上限。</para>
    private const int MaxTransferBytes = 0x10000;

    private const int DefaultIoTimeoutMs = 1000;
    private const int ErrorSemTimeout = 121;
    private const int ErrorTimeout = 146;
    private const int ErrorBusy = 170;
    private const int ErrorOperationAborted = 995;
    private const int ErrorDeviceNotConnected = 1167;
    private const int ErrorNoSuchDevice = 433;
    private const int ErrorDeviceRemoved = 1617;

    private const uint MethodInDirect = 1;
    private const uint MethodOutDirect = 2;
    private const uint FileAnyAccess = 0;

    private const byte DescriptorTypeDevice = 1;
    private const byte DescriptorTypeConfiguration = 2;
    private const byte DescriptorTypeString = 3;
    private const byte EndpointTypeBulk = 2;
    private const byte EndpointDirectionIn = 0x80;

    private static readonly uint IoSetConfiguration = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x801, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoGetConfiguration = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x802, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoSetInterface = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x803, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoGetInterface = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x804, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoSetFeature = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x805, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoClearFeature = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x806, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoGetStatus = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x807, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoSetDescriptor = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x808, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoGetDescriptor = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x809, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoBulkWrite = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x80A, MethodInDirect, FileAnyAccess);
    private static readonly uint IoBulkRead = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x80B, MethodOutDirect, FileAnyAccess);
    private static readonly uint IoVendorWrite = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x80C, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoVendorRead = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x80D, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoResetEndpoint = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x80E, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoClaimInterface = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x815, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoReleaseInterface = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x816, METHOD_BUFFERED, FileAnyAccess);
    private static readonly uint IoGetCachedConfiguration = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x902, METHOD_BUFFERED, FileAnyAccess);

    private SafeFileHandle _fileHandle = new(new IntPtr(-1), ownsHandle: true);
    private byte _interfaceNumber;
    private byte _endpointIn;
    private byte _endpointOut;
    private byte _serialIndex;
    private bool _interfaceClaimed;
    private bool _disposed;

    /// <inheritdoc/>
    public override int DefaultTimeoutMs => DefaultIoTimeoutMs;

    /// <inheritdoc/>
    protected override int MaxChunkSize => MaxTransferBytes;

    /// <inheritdoc/>
    protected override string BackendName => "libusb0";

    /// <inheritdoc/>
    protected override bool IsOpen => IsHandleOpen;

    /// <inheritdoc/>
    internal override bool IsHandleOpen => !_disposed && !_fileHandle.IsInvalid;

    /// <inheritdoc/>
    public override byte EndpointIn => _endpointIn;

    /// <inheritdoc/>
    public override byte EndpointOut => _endpointOut;

    /// <summary>
    /// Opens the exact the system USB driver-win32 interface path, reads its descriptors, claims the interface and binds a bulk
    /// IN/OUT pair. A non-the system USB driver node fails its cached-configuration or descriptor query and reports the native
    /// error so the finder can fall back to the other backends. When another handle already claimed the interface,
    /// the claim is shared rather than failed: <c>libusb0.sys</c> tracks the claim per interface, not per handle,
    /// so this handle can still transfer while the original owner keeps the claim.
    /// <para>打开精确的系统 USB 驱动-win32 接口路径，读取描述符、声明接口并绑定一对批量 IN/OUT 端点。
    /// 非系统 USB 驱动节点会在缓存配置或描述符查询上失败并上报原生错误，使查找器可以回退到其它后端。
    /// 当其它句柄已经声明该接口时不判失败而复用该声明：<c>libusb0.sys</c> 按接口而非按句柄记录声明，
    /// 因此本句柄在原先的持有者保留声明期间仍能正常传输。</para>
    /// </summary>
    /// <returns>Zero on success; otherwise the Win32 error code or -1 when descriptors lack a bulk pair.
    /// <para>成功返回 0；否则返回 Win32 错误码，描述符缺少批量端点对时返回 -1。</para></returns>
    public override int CreateHandle()
    {
        int Fail(string step, int error)
        {
            OpenFailureDetail = $"The system USB driver {step} failed with native error {error}.";
            UsbTrace.LogFormatted($"Libusb0Device: open of [{DevicePath}] failed at {step} with native error {error}.");
            Dispose();
            return error;
        }

        var raw = CreateFileW(DevicePath, 0, 0, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (raw == INVALID_HANDLE_VALUE)
        {
            return Fail("CreateFileW", Marshal.GetLastWin32Error());
        }

        _fileHandle = new SafeFileHandle(raw, ownsHandle: true);

        var request = new byte[RequestSize];
        WriteTimeout(request, DefaultIoTimeoutMs);
        var cachedConfig = new byte[RequestSize];
        var cached = Ioctl(IoGetCachedConfiguration, request, cachedConfig, cachedConfig.Length);
        if (!cached.Success || cached.Transferred < 1 || cachedConfig[0] == 0)
        {
            return Fail("GET_CACHED_CONFIGURATION", cached.Error);
        }

        var deviceDescriptor = new byte[18];
        var deviceResult = Ioctl(IoGetDescriptor, BuildDescriptorRequest(DescriptorTypeDevice, 0, 0, 0),
            deviceDescriptor, deviceDescriptor.Length);
        if (!deviceResult.Success || deviceResult.Transferred < deviceDescriptor.Length)
        {
            return Fail("GET_DESCRIPTOR(device)", deviceResult.Error);
        }

        VendorId = BinaryPrimitives.ReadUInt16LittleEndian(deviceDescriptor.AsSpan(8));
        ProductId = BinaryPrimitives.ReadUInt16LittleEndian(deviceDescriptor.AsSpan(10));
        BcdUsb = BinaryPrimitives.ReadUInt16LittleEndian(deviceDescriptor.AsSpan(2));
        _serialIndex = deviceDescriptor[16];

        var configurationLength = 64;
        byte[]? configuration = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var buffer = new byte[configurationLength];
            var result = Ioctl(IoGetDescriptor, BuildDescriptorRequest(DescriptorTypeConfiguration, 0, 0, 0),
                buffer, buffer.Length);
            if (!result.Success || result.Transferred < 9)
            {
                return Fail("GET_DESCRIPTOR(configuration)", result.Error);
            }

            configuration = buffer;
            var declared = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(2));
            if (declared <= result.Transferred)
            {
                configurationLength = (int)result.Transferred;
                break;
            }

            configurationLength = declared;
        }

        var parsed = UsbConfigurationDescriptorParser.Parse(configuration!.AsSpan(0, configurationLength));
        EnumeratedInterfaces = parsed;
        var interfaceNumber = ResolveInterfaceNumber(parsed);
        var bound = parsed.FirstOrDefault(candidate => candidate.InterfaceNumber == interfaceNumber);
        if (bound is null)
        {
            return Fail("interface lookup", -1);
        }

        var claimRequest = new byte[RequestSize];
        WriteTimeout(claimRequest, DefaultIoTimeoutMs);
        BinaryPrimitives.WriteUInt32LittleEndian(claimRequest.AsSpan(4), interfaceNumber);
        var claim = Ioctl(IoClaimInterface, claimRequest, null, 0);
        if (!claim.Success && claim.Error != ErrorBusy)
        {
            return Fail("CLAIM_INTERFACE", claim.Error);
        }

        _interfaceClaimed = claim.Success;
        if (claim.Error == ErrorBusy)
        {
            UsbTrace.LogFormatted($"Libusb0Device: interface {interfaceNumber} of [{DevicePath}] is already claimed; sharing the existing claim.");
        }

        _interfaceNumber = interfaceNumber;
        _endpointIn = 0;
        _endpointOut = 0;
        foreach (var endpoint in bound.Endpoints)
        {
            if (endpoint.Attributes != EndpointTypeBulk)
            {
                continue;
            }

            if ((endpoint.EndpointAddress & EndpointDirectionIn) != 0)
            {
                if (_endpointIn == 0)
                {
                    _endpointIn = endpoint.EndpointAddress;
                }
            }
            else if (_endpointOut == 0)
            {
                _endpointOut = endpoint.EndpointAddress;
            }
        }

        if (_endpointIn == 0 || _endpointOut == 0)
        {
            return Fail("bulk endpoint pair", -1);
        }

        InterfaceClass = bound.Class;
        InterfaceSubClass = bound.SubClass;
        InterfaceProtocol = bound.Protocol;
        InterfaceMetadataObserved = true;
        Interfaces = [bound];
        UsbDeviceType = UsbDeviceType.Libusb0;

        if (_serialIndex != 0)
        {
            _ = GetSerialNumber();
        }

        return 0;
    }

    /// <inheritdoc/>
    public override int GetSerialNumber()
    {
        if (!IsOpen)
        {
            return -1;
        }

        var buffer = new byte[256];
        var result = Ioctl(IoGetDescriptor, BuildDescriptorRequest(DescriptorTypeString, _serialIndex, 0x0409, 0),
            buffer, buffer.Length);
        if (!result.Success || result.Transferred <= 2)
        {
            return result.Error;
        }

        var text = Encoding.Unicode.GetString(buffer, 2, (int)result.Transferred - 2).TrimEnd('\0');
        if (!string.IsNullOrWhiteSpace(text))
        {
            SerialNumber = text;
        }

        return 0;
    }

    /// <inheritdoc/>
    public override int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
    {
        var handle = AcquireHandle();
        try
        {
            if (buffer is null)
            {
                ArgumentOutOfRangeException.ThrowIfNotEqual(length, 0);
            }
            else
            {
                ValidateBufferRange(buffer, offset, length);
            }

            var request = new byte[RequestSize];
            var effectiveTimeout = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
            WriteTimeout(request, effectiveTimeout == UsbTransferPolicies.InfiniteTimeoutMs ? 0 : effectiveTimeout);

            var type = (uint)((setupPacket.RequestType >> 5) & 0x03);
            var recipient = (uint)(setupPacket.RequestType & 0x1F);
            var isIn = (setupPacket.RequestType & 0x80) != 0;
            uint code;

            if (type is 1 or 2)
            {
                WriteUnion(request, 4, type, recipient, setupPacket.Request, setupPacket.Value, setupPacket.Index);
                code = isIn ? IoVendorRead : IoVendorWrite;
            }
            else
            {
                switch (setupPacket.Request)
                {
                    case 0x00:
                        WriteUnion(request, 4, recipient, setupPacket.Index);
                        code = IoGetStatus;
                        break;
                    case 0x01:
                        WriteUnion(request, 4, recipient, setupPacket.Value, setupPacket.Index);
                        code = IoClearFeature;
                        break;
                    case 0x03:
                        WriteUnion(request, 4, recipient, setupPacket.Value, setupPacket.Index);
                        code = IoSetFeature;
                        break;
                    case 0x06:
                        WriteUnion(request, 4, (uint)(setupPacket.Value >> 8), (uint)(setupPacket.Value & 0xFF),
                            setupPacket.Index, recipient);
                        code = IoGetDescriptor;
                        break;
                    case 0x07:
                        WriteUnion(request, 4, (uint)(setupPacket.Value >> 8), (uint)(setupPacket.Value & 0xFF),
                            setupPacket.Index, recipient);
                        code = IoSetDescriptor;
                        break;
                    case 0x08:
                        code = IoGetConfiguration;
                        break;
                    case 0x09:
                        WriteUnion(request, 4, setupPacket.Value);
                        code = IoSetConfiguration;
                        break;
                    case 0x0A:
                        WriteUnion(request, 4, setupPacket.Index);
                        code = IoGetInterface;
                        break;
                    case 0x0B:
                        WriteUnion(request, 4, setupPacket.Index, setupPacket.Value);
                        code = IoSetInterface;
                        break;
                    default:
                        throw new NotSupportedException(
                            $"The system USB driver does not expose a dedicated IOCTL for standard request 0x{setupPacket.Request:X2}.");
                }
            }

            if (!isIn)
            {
                var payload = RequestSize + length;
                var combined = new byte[payload];
                request.CopyTo(combined, 0);
                if (length > 0 && buffer is not null)
                {
                    Buffer.BlockCopy(buffer, offset, combined, RequestSize, length);
                }

                var write = Ioctl(code, combined, null, 0);
                if (!write.Success)
                {
                    throw new Win32Exception(write.Error);
                }

                return length;
            }

            if (length == 0)
            {
                var empty = Ioctl(code, request, null, 0);
                if (!empty.Success)
                {
                    throw new Win32Exception(empty.Error);
                }

                return (int)empty.Transferred;
            }

            var destination = new byte[length];
            var read = Ioctl(code, request, destination, destination.Length);
            if (!read.Success)
            {
                throw new Win32Exception(read.Error);
            }

            var transferred = Math.Min((int)read.Transferred, length);
            if (buffer is not null && transferred > 0)
            {
                Buffer.BlockCopy(destination, 0, buffer, offset, transferred);
            }

            return transferred;
        }
        finally
        {
            ReleaseHandle();
        }
    }

    /// <inheritdoc/>
    protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
    {
        var handle = AcquireHandle();
        try
        {
            var request = BuildEndpointRequest(_endpointIn, timeoutMs);
            var result = Ioctl(IoBulkRead, request, buffer, length);
            if (result.Success)
            {
                return UsbChunkResult.Success((int)result.Transferred);
            }

            return result.Error is ErrorSemTimeout or ErrorTimeout
                ? UsbChunkResult.Timeout(result.Error)
                : UsbChunkResult.Fatal(result.Error);
        }
        finally
        {
            ReleaseHandle();
        }
    }

    /// <inheritdoc/>
    protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
    {
        var handle = AcquireHandle();
        try
        {
            var request = BuildEndpointRequest(_endpointOut, timeoutMs);
            var result = Ioctl(IoBulkWrite, request, buffer, length);
            if (result.Success)
            {
                return UsbChunkResult.Success((int)result.Transferred);
            }

            return result.Error is ErrorSemTimeout or ErrorTimeout
                ? UsbChunkResult.Timeout(result.Error)
                : UsbChunkResult.Fatal(result.Error);
        }
        finally
        {
            ReleaseHandle();
        }
    }

    /// <inheritdoc/>
    protected override bool IsDisconnectionError(int nativeError)
        => nativeError is ErrorDeviceNotConnected or ErrorNoSuchDevice or ErrorDeviceRemoved or ErrorOperationAborted;

    /// <inheritdoc/>
    protected override Exception CreateReadFatalException(int nativeError)
        => IsDisconnectionError(nativeError)
            ? base.CreateReadFatalException(nativeError)
            : new Win32Exception(nativeError);

    /// <inheritdoc/>
    protected override Exception CreateWriteFatalException(int nativeError)
        => IsDisconnectionError(nativeError)
            ? base.CreateWriteFatalException(nativeError)
            : new Win32Exception(nativeError);

    /// <inheritdoc/>
    public override long Write(byte[] data, int length) => Write(data, length, DefaultTimeoutMs);

    /// <inheritdoc/>
    public override byte[] Read(int length) => Read(length, DefaultTimeoutMs);

    /// <inheritdoc/>
    public override void Reset()
    {
        if (!IsOpen)
        {
            return;
        }

        var handle = AcquireHandle();
        try
        {
            foreach (var endpoint in new[] { _endpointIn, _endpointOut })
            {
                var request = BuildEndpointRequest(endpoint, DefaultIoTimeoutMs);
                _ = Ioctl(IoResetEndpoint, request, null, 0);
            }
        }
        finally
        {
            ReleaseHandle();
        }
    }

    /// <inheritdoc/>
    public void Reopen()
    {
        if (_disposed)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }

        Dispose();
        _disposed = false;
        var result = CreateHandle();
        if (result != 0)
        {
            throw new Win32Exception(result);
        }
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        var shouldRelease = _interfaceClaimed && !_disposed && !_fileHandle.IsInvalid;
        _disposed = true;
        if (shouldRelease)
        {
            var handle = AcquireHandle();
            try
            {
                var request = new byte[RequestSize];
                WriteTimeout(request, DefaultIoTimeoutMs);
                BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), _interfaceNumber);
                _ = Ioctl(IoReleaseInterface, request, null, 0);
            }
            finally
            {
                ReleaseHandle();
            }
        }

        _interfaceClaimed = false;
        _fileHandle.Dispose();
        GC.SuppressFinalize(this);
    }

    private byte ResolveInterfaceNumber(List<UsbInterfaceInfo> interfaces)
    {
        var marker = DevicePath.IndexOf("mi_", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0 && marker + 5 <= DevicePath.Length &&
            byte.TryParse(DevicePath.AsSpan(marker + 3, 2), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var pathInterface) &&
            interfaces.Any(candidate => candidate.InterfaceNumber == pathInterface))
        {
            return pathInterface;
        }

        if (InterfaceClass is { } expectedClass)
        {
            var matching = interfaces.FirstOrDefault(candidate =>
                candidate.Class == expectedClass &&
                (InterfaceSubClass is not { } sub || candidate.SubClass == sub) &&
                (InterfaceProtocol is not { } proto || candidate.Protocol == proto));
            if (matching is not null)
            {
                return matching.InterfaceNumber;
            }
        }

        return interfaces.Count > 0 ? interfaces[0].InterfaceNumber : (byte)0;
    }

    private static byte[] BuildDescriptorRequest(byte type, byte index, ushort languageId, byte recipient)
    {
        var request = new byte[RequestSize];
        WriteTimeout(request, DefaultIoTimeoutMs);
        WriteUnion(request, 4, type, index, languageId, recipient);
        return request;
    }

    private static byte[] BuildEndpointRequest(byte endpoint, int timeoutMs)
    {
        var request = new byte[RequestSize];
        var effectiveTimeout = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultIoTimeoutMs);
        WriteTimeout(request, effectiveTimeout == UsbTransferPolicies.InfiniteTimeoutMs ? 0 : effectiveTimeout);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), endpoint);
        return request;
    }

    private static void WriteTimeout(byte[] request, int timeoutMs)
        => BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(0), (uint)timeoutMs);

    private static void WriteUnion(byte[] request, int offset, params uint[] fields)
    {
        for (var index = 0; index < fields.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(offset + index * sizeof(uint)), fields[index]);
        }
    }

    private IntPtr AcquireHandle()
    {
        var held = false;
        try
        {
            _fileHandle.DangerousAddRef(ref held);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            held = false;
        }

        if (held && !_fileHandle.IsInvalid)
        {
            return _fileHandle.DangerousGetHandle();
        }

        if (held)
        {
            _fileHandle.DangerousRelease();
        }

        throw new UsbDeviceHandleClosedException("Device handle is closed.");
    }

    private void ReleaseHandle() => _fileHandle.DangerousRelease();

    /// <summary>
    /// Executes one overlapped the system USB driver IOCTL with a bounded completion wait. The driver enforces the transfer timeout
    /// carried in <c>libusb_request</c>; the overlapped event keeps every call cancel-safe against handle disposal.
    /// <para>执行一条重叠的系统 USB 驱动 IOCTL 并做有界等待。驱动依据 <c>libusb_request</c> 中的超时字段约束传输，
    /// 重叠事件则保证每次调用在句柄释放面前可安全收尾。</para>
    /// </summary>
    private (bool Success, uint Transferred, int Error) Ioctl(uint code, byte[]? inBuffer, IntPtr outBuffer, int outLength)
    {
        var raw = AcquireHandle();
        var completionEvent = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        if (completionEvent == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            ReleaseHandle();
            return (false, 0, error);
        }

        var overlapped = new OVERLAPPED { HEvent = completionEvent };
        var input = IntPtr.Zero;
        try
        {
            if (inBuffer is { Length: > 0 })
            {
                input = Marshal.AllocHGlobal(inBuffer.Length);
                Marshal.Copy(inBuffer, 0, input, inBuffer.Length);
            }

            var ok = DeviceIoControl(raw, code, input, (uint)(inBuffer?.Length ?? 0),
                outBuffer, (uint)Math.Max(0, outLength), IntPtr.Zero, ref overlapped);
            var error = Marshal.GetLastWin32Error();
            if (!ok && error != ERROR_IO_PENDING)
            {
                return (false, 0, error);
            }

            if (!GetOverlappedResult(raw, ref overlapped, out var transferred, wait: true))
            {
                return (false, 0, Marshal.GetLastWin32Error());
            }

            return (true, transferred, 0);
        }
        finally
        {
            if (input != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(input);
            }

            _ = CloseHandle(completionEvent);
            ReleaseHandle();
        }
    }

    private (bool Success, uint Transferred, int Error) Ioctl(uint code, byte[]? inBuffer, byte[]? outBuffer, int outLength)
    {
        if (outBuffer is null || outLength == 0)
        {
            return Ioctl(code, inBuffer, IntPtr.Zero, 0);
        }

        var pinned = GCHandle.Alloc(outBuffer, GCHandleType.Pinned);
        try
        {
            return Ioctl(code, inBuffer, pinned.AddrOfPinnedObject(), outLength);
        }
        finally
        {
            pinned.Free();
        }
    }
}
