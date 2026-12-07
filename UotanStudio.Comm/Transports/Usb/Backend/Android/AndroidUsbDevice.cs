using System.Runtime.InteropServices;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// A USB device driven through the platform's USB Host API.
/// <para>经平台 USB Host API 驱动的 USB 设备。</para>
/// </summary>
/// <remarks>
/// This adapter owns no transfer machinery of its own: chunking, retries, timeouts, tracing and the timeout
/// semantics of <c>ReadPacket</c> all come from the shared <see cref="UsbDevice"/> base, and this type only
/// answers single bulk chunks and control transfers by calling the platform. The platform performs request
/// serialization per endpoint internally, so a device-level lock is unnecessary here.
/// <para>本适配器不自带传输机制：分块、重试、超时、跟踪与 <c>ReadPacket</c> 的超时语义都来自共享的
/// <see cref="UsbDevice"/> 基类，本类型只用一次平台调用回答单个批量块与控制传输。平台在内部按端点串行化请求，
/// 因此这里不需要设备级锁。</para>
/// <para>The platform connection is created lazily by <see cref="CreateHandle"/>, because discovery must be able to
/// describe a device without permission and without opening it.
/// 平台连接由 <see cref="CreateHandle"/> 延迟创建，因为发现阶段必须能在既无权限、也未打开设备的情况下描述它。</para>
/// </remarks>
internal sealed class AndroidUsbDevice : UsbDevice
{
    /// <summary>The backend tag reported in transfer trace events.
    /// <para>传输跟踪事件中报告的后端标签。</para>
    /// </summary>
    private const string Tag = "android-usb";

    /// <summary>The claim flag that detaches a kernel driver bound to the interface.
    /// <para>摘下绑定在该接口上的内核驱动的申请标志。</para>
    /// </summary>
    private const bool ForceClaim = true;

    /// <summary>Gets or sets the platform record this device was projected from.
    /// <para>获取或设置本设备投影自的平台记录。</para>
    /// </summary>
    internal AndroidUsbDeviceRecord? PlatformRecord { get; set; }

    /// <summary>Gets or sets the canonical protocol token the shared classifier resolved.
    /// <para>获取或设置共享分类器解析出的规范协议标记。</para>
    /// </summary>
    internal string? ProtocolName { get; set; }

    /// <summary>Gets or sets the bulk IN endpoint bound to this device.
    /// <para>获取或设置绑定到本设备的批量 IN 端点。</para>
    /// </summary>
    internal byte Ep_in { get; set; }

    /// <summary>Gets or sets the bulk OUT endpoint bound to this device.
    /// <para>获取或设置绑定到本设备的批量 OUT 端点。</para>
    /// </summary>
    internal byte Ep_out { get; set; }

    /// <summary>Gets or sets the interface the endpoints belong to.
    /// <para>获取或设置这些端点所属的接口。</para>
    /// </summary>
    internal byte InterfaceNumber { get; set; }

    /// <inheritdoc/>
    public override byte EndpointIn => Ep_in;

    /// <inheritdoc/>
    public override byte EndpointOut => Ep_out;

    /// <inheritdoc/>
    protected override string BackendName => Tag;

    /// <inheritdoc/>
    protected override bool IsOpen => _connection != IntPtr.Zero;

    /// <summary>
    /// Gets whether the platform invalidates a connection on reset, requiring the caller to reopen the device.
    /// <para>获取平台复位后是否使连接失效、需要调用方重新打开设备。</para>
    /// </summary>
    /// <remarks>
    /// The platform exposes no device-level reset on a connection: recovering from a stalled pipe means closing
    /// the connection and opening the device again, which is exactly what this value tells the caller to do.
    /// <para>平台在连接上不提供设备级复位：从停顿的管道恢复意味着关闭连接并重新打开设备，这正是该值告诉调用方要做的事。</para>
    /// </remarks>
    public override bool ResetReenumeratesDevice => true;

    private IntPtr _connection;
    private bool _disposed;

    /// <summary>
    /// Opens the platform connection and claims the interface the bulk endpoints belong to.
    /// <para>打开平台连接并申请批量端点所属的接口。</para>
    /// </summary>
    /// <returns>Zero on success; otherwise a negative backend error.
    /// <para>成功返回零；否则返回负数后端错误码。</para></returns>
    public override int CreateHandle()
    {
        if (_connection != IntPtr.Zero)
        {
            return 0;
        }

        var record = PlatformRecord;
        if (record is null || record.Handle == IntPtr.Zero)
        {
            OpenFailureDetail = "the platform device record is no longer valid";
            return -1;
        }

        if (!AndroidUsbHost.IsAvailable || !AndroidJni.TryGetEnvironment(out var env))
        {
            OpenFailureDetail = "the process exposes no Android USB host context";
            return -2;
        }

        var manager = AndroidUsbBridge.AcquireManager(env, AndroidUsbHost.ContextHandle);
        if (manager == IntPtr.Zero)
        {
            OpenFailureDetail = "UsbManager is unavailable from the published context";
            return -3;
        }

        var connection = IntPtr.Zero;
        try
        {
            if (!AndroidUsbBridge.HasPermission(env, manager, record))
            {
                AndroidUsbFinder.ReportUnauthorized(DevicePath);
                OpenFailureDetail = $"no USB permission for {DevicePath}; the host must request it";
                return -4;
            }

            if (!AndroidUsbBridge.TryOpenDevice(env, manager, record, out connection))
            {
                OpenFailureDetail = "UsbManager.openDevice returned no connection";
                return -5;
            }

            // The connection outlives this JNI frame, so it must be promoted before the local reference dies.
            _connection = AndroidJniEnv.NewGlobalRef(env, connection);
            AndroidJniEnv.DeleteLocalRef(env, connection);
            connection = IntPtr.Zero;

            if (!AndroidUsbBridge.ClaimInterface(env, _connection, record.Handle, InterfaceNumber, ForceClaim))
            {
                AndroidUsbBridge.CloseConnection(env, _connection);
                AndroidJniEnv.DeleteGlobalRef(env, _connection);
                _connection = IntPtr.Zero;
                OpenFailureDetail = $"claimInterface({InterfaceNumber}) was refused";
                return -6;
            }

            return 0;
        }
        catch (AndroidJniException ex)
        {
            OpenFailureDetail = ex.Message;
            return -7;
        }
        finally
        {
            if (connection != IntPtr.Zero)
            {
                AndroidJniEnv.DeleteLocalRef(env, connection);
            }

            AndroidJniEnv.DeleteGlobalRef(env, manager);
        }
    }

    /// <summary>
    /// Reads data from the device using the default timeout.
    /// <para>使用默认超时从设备读取数据。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <returns>The received data. <para>接收到的数据。</para></returns>
    public override byte[] Read(int length) => Read(length, DefaultTimeoutMs);

    /// <summary>
    /// Reads data from the device with a specified timeout.
    /// <para>使用指定超时从设备读取数据。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The received data. <para>接收到的数据。</para></returns>
    public override byte[] Read(int length, int timeoutMs)
    {
        var buffer = new byte[length];
        var count = ReadPacket(buffer, 0, length, timeoutMs).Count;
        if (count <= 0)
        {
            return [];
        }

        if (count == length)
        {
            return buffer;
        }

        var trimmed = new byte[count];
        Buffer.BlockCopy(buffer, 0, trimmed, 0, count);
        return trimmed;
    }

    /// <summary>
    /// Writes data to the device using the default timeout.
    /// <para>使用默认超时向设备写入数据。</para>
    /// </summary>
    /// <param name="data">The data to write. <para>要写入的数据。</para></param>
    /// <param name="length">The number of bytes to write. <para>要写入的字节数。</para></param>
    /// <returns>The number of bytes written. <para>实际写入的字节数。</para></returns>
    public override long Write(byte[] data, int length) => Write(data, 0, length, DefaultTimeoutMs);

    /// <inheritdoc/>
    public override int GetSerialNumber()
    {
        // The platform publishes no serial number on a device object: its string descriptors are owned by the
        // kernel and are not exposed through the USB Host API.
        SerialNumber = null;
        return 0;
    }

    /// <inheritdoc/>
    protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
        => Transfer(buffer, length, timeoutMs, isRead: true);

    /// <inheritdoc/>
    protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
        => Transfer(buffer, length, timeoutMs, isRead: false);

    /// <summary>
    /// Performs one bulk chunk through the platform and classifies its outcome.
    /// <para>经平台执行一个批量块并对其结果分类。</para>
    /// </summary>
    private UsbChunkResult Transfer(IntPtr buffer, int length, int timeoutMs, bool isRead)
    {
        var record = PlatformRecord;
        if (_connection == IntPtr.Zero || record is null || !AndroidJni.TryGetEnvironment(out var env))
        {
            return UsbChunkResult.Fatal(ErrorNoDevice);
        }

        var endpoint = isRead ? Ep_in : Ep_out;
        if (endpoint == 0)
        {
            return UsbChunkResult.Fatal(ErrorInvalidEndpoint);
        }

        var staging = new byte[length];
        if (!isRead)
        {
            Marshal.Copy(buffer, staging, 0, length);
        }

        var transferred = AndroidUsbBridge.BulkTransfer(
            env,
            _connection,
            record.Handle,
            InterfaceNumber,
            endpoint,
            staging,
            0,
            length,
            timeoutMs,
            isRead);

        if (transferred < 0)
        {
            // The platform reports a stalled transfer and a timeout with the same negative answer, so the
            // caller's deadline decides between them: a read that waited out its timeout surfaces as a timeout,
            // while a write (or an immediate refusal) is an endpoint error.
            return isRead && timeoutMs > 0
                ? UsbChunkResult.Timeout(ErrorTimeout)
                : UsbChunkResult.Fatal(ErrorTransfer);
        }

        if (isRead && transferred > 0)
        {
            Marshal.Copy(staging, 0, buffer, transferred);
        }

        return UsbChunkResult.Success(transferred);
    }

    /// <summary>
    /// Performs one control transfer through the platform's connection object.
    /// <para>经平台连接对象执行一次控制传输。</para>
    /// </summary>
    /// <param name="setupPacket">The setup packet. <para>setup 包。</para></param>
    /// <param name="buffer">The data buffer, or <see langword="null"/> for a zero-length transfer.
    /// <para>数据缓冲区；零长度传输时为 <see langword="null"/>。</para></param>
    /// <param name="offset">The buffer offset. <para>缓冲区偏移。</para></param>
    /// <param name="length">The transfer length. <para>传输长度。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The number of bytes transferred. <para>实际传输字节数。</para></returns>
    public override int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
    {
        if (_connection == IntPtr.Zero || !AndroidJni.TryGetEnvironment(out var env))
        {
            throw new UsbDeviceDisconnectedException("The Android USB connection is not open.", ErrorNoDevice);
        }

        var payload = length > 0 ? new byte[length] : [];
        if (length > 0 && buffer is not null && (setupPacket.RequestType & 0x80) == 0)
        {
            Buffer.BlockCopy(buffer, offset, payload, 0, length);
        }

        var staging = AndroidJniEnv.NewByteArray(env, Math.Max(length, 1));
        AndroidJniEnv.ThrowIfPending(env, "NewByteArray");
        try
        {
            if (length > 0 && (setupPacket.RequestType & 0x80) == 0)
            {
                var pinned = GCHandle.Alloc(payload, GCHandleType.Pinned);
                try
                {
                    AndroidJniEnv.SetByteArrayRegion(env, staging, 0, length, pinned.AddrOfPinnedObject());
                }
                finally
                {
                    pinned.Free();
                }
            }

            var transferred = AndroidJniEnv.CallInt(
                env,
                _connection,
                AndroidUsbBridge.ControlTransferMethodId(env),
                JniValue.Int(setupPacket.RequestType),
                JniValue.Int(setupPacket.Request),
                JniValue.Int(setupPacket.Value),
                JniValue.Int(setupPacket.Index),
                JniValue.Object(staging),
                JniValue.Int(length));
            AndroidJniEnv.ThrowIfPending(env, "UsbDeviceConnection.controlTransfer");
            if (transferred < 0)
            {
                throw new IOException($"The Android control transfer failed with platform error {transferred}.");
            }

            if (transferred > 0 && buffer is not null && (setupPacket.RequestType & 0x80) != 0)
            {
                var pinned = GCHandle.Alloc(payload, GCHandleType.Pinned);
                try
                {
                    AndroidJniEnv.GetByteArrayRegion(env, staging, 0, Math.Min(transferred, length), pinned.AddrOfPinnedObject());
                }
                finally
                {
                    pinned.Free();
                }

                Buffer.BlockCopy(payload, 0, buffer, offset, Math.Min(transferred, length));
            }

            return transferred;
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, staging);
        }
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        // The platform has no pipe-level reset: closing the connection is the reset, and the caller reopens the
        // device because ResetReenumeratesDevice is true.
        ReleasePlatformConnection();
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleasePlatformConnection();
    }

    private void ReleasePlatformConnection()
    {
        var record = PlatformRecord;
        if (_connection != IntPtr.Zero)
        {
            if (AndroidJni.TryGetEnvironment(out var env))
            {
                if (record is not null && record.Handle != IntPtr.Zero)
                {
                    _ = AndroidUsbBridge.ReleaseInterface(env, _connection, record.Handle, InterfaceNumber);
                }

                AndroidUsbBridge.CloseConnection(env, _connection);
                AndroidJniEnv.DeleteGlobalRef(env, _connection);
            }

            _connection = IntPtr.Zero;
        }

        if (record is not null && AndroidJni.TryGetEnvironment(out var releaseEnv))
        {
            AndroidUsbBridge.ReleaseDevice(releaseEnv, record);
        }

        PlatformRecord = null;
    }

    private const int ErrorNoDevice = 19;
    private const int ErrorInvalidEndpoint = 22;
    private const int ErrorTimeout = 110;
    private const int ErrorTransfer = 5;
}
