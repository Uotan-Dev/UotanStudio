using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Read-only Nokia Care Suite JSON-RPC session over one opened NewCombi bulk interface; it reads the Lumia
/// identity and configuration facts and never sends a write-side method.
/// <para>运行在已打开 NewCombi 批量接口上的只读 Nokia Care Suite JSON-RPC 会话；它读取 Lumia 身份与配置事实，
/// 绝不发送写入侧方法。</para>
/// </summary>
/// <remarks>
/// The session borrows the USB session the controller leased and never disposes it. Requests are serialized, message
/// ids start at 0 and increase by one per transmission; a response that errors, lacks a result object, or omits a property
/// leaves only that field empty so one unsupported method never hides the other fields. Transport failures and
/// cancellation still propagate.
/// <para>会话借用控制器租用的 USB 会话，绝不释放它。请求串行执行，消息 ID 从 0 开始且每次发送递增一；应答返回错误、
/// 缺少 result 对象或缺少属性时只让对应字段留空，使单个不受支持的方法不会遮蔽其他字段。传输失败与取消仍向上传播。</para>
/// </remarks>
public sealed class WindowsPhoneDeviceSession : IDisposable
{
    private const int ReplyProbeTimeoutMs = 400;
    private const int RetryWriteTimeoutMs = 1500;
    private readonly IUsbDeviceSession _usb;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _nextMessageId;
    private int _disposed;

    private WindowsPhoneDeviceSession(IUsbDeviceSession usb) => _usb = usb;

    /// <summary>Opens a session over an already-opened NewCombi USB interface.
    /// <para>在已打开的 NewCombi USB 接口上打开会话。</para>
    /// </summary>
    /// <param name="usb">The opened USB session; this session never disposes it.
    /// <para>已打开的 USB 会话；本会话绝不释放它。</para></param>
    /// <param name="cancellationToken">Checked before the session is created. <para>创建会话前检查。</para></param>
    /// <returns>The ready session. <para>就绪的会话。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="usb"/> is <see langword="null"/>.
    /// <para><paramref name="usb"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal static Task<WindowsPhoneDeviceSession> OpenAsync(IUsbDeviceSession usb,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(usb);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new WindowsPhoneDeviceSession(usb));
    }

    /// <summary>
    /// Reads the read-only identity and configuration facts one method at a time. A method that answers with a JSON-RPC
    /// error, malformed JSON, or no result object leaves its fields at their defaults instead of failing the whole read.
    /// <para>逐个方法读取只读身份与配置事实。某个方法以 JSON-RPC 错误、畸形 JSON 或缺少 result 对象应答时，只让其字段保持
    /// 默认值，而不是使整次读取失败。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the transfers. <para>取消传输。</para></param>
    /// <returns>The collected facts. <para>收集到的事实。</para></returns>
    /// <exception cref="IOException">A request was not fully accepted, a read reported an invalid length or no bytes,
    /// or the device disconnected. <para>请求未被完整接受、读取返回非法长度或零字节，或设备断开。</para></exception>
    /// <exception cref="TimeoutException">A transfer timed out. <para>传输超时。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task<WindowsPhoneDeviceInfo> ReadInfoAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var info = new WindowsPhoneDeviceInfo();
        info.OperatorName = await ReadStringAsync("ReadOperatorName", "OperatorName", null, cancellationToken)
            .ConfigureAwait(false);
        info.ManufacturerModelName = await ReadStringAsync("ReadManufacturerModelName", "ManufacturerModelName", null,
            cancellationToken).ConfigureAwait(false);
        info.ProductCode = await ReadStringAsync("ReadProductCode", "ProductCode", null, cancellationToken)
            .ConfigureAwait(false);
        info.SoftwareVersion = await ReadStringAsync("ReadSwVersion", "SwVersion", null, cancellationToken)
            .ConfigureAwait(false);
        info.HardwareVersion = await ReadStringAsync("ReadHwVersion", "HWVersion", null, cancellationToken)
            .ConfigureAwait(false);
        info.SerialNumber = await ReadStringAsync("ReadSerialNumber", "SerialNumber", 0, cancellationToken)
            .ConfigureAwait(false);
        info.SecondarySerialNumber = await ReadStringAsync("ReadSerialNumber", "SerialNumber", 1, cancellationToken)
            .ConfigureAwait(false);
        info.PublicId = await ReadBytesAsync("ReadPublicId", "PublicId", null, cancellationToken)
            .ConfigureAwait(false);
        info.BluetoothAddress = await ReadBytesAsync("ReadBtId", "BtId", WindowsPhoneConstants.MacAddressLength,
            cancellationToken).ConfigureAwait(false);
        info.WlanMacAddresses = await ReadWlanMacAddressesAsync(cancellationToken).ConfigureAwait(false);
        info.ProductionDone = await ReadBooleanAsync("ReadProductionDoneState", "ProductionDone", cancellationToken)
            .ConfigureAwait(false);
        info.SecurityMode = await ReadStringAsync("GetSecurityMode", "SecMode", null, cancellationToken)
            .ConfigureAwait(false);
        info.SimLockActive = await ReadBooleanAsync("ReadSimlockActive", "SimLockActive", cancellationToken)
            .ConfigureAwait(false);
        await ReadUefiCertificateStatusAsync(info, cancellationToken).ConfigureAwait(false);
        return info;
    }

    /// <summary>Marks the session disposed; the borrowed USB session stays owned by its transport.
    /// <para>将会话标记为已释放；借用的 USB 会话仍归其传输所有。</para>
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _gate.Dispose();
        }
    }

    private async Task<string> ReadStringAsync(string method, string property, int? subscriptionId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ExchangeAsync(method, subscriptionId, cancellationToken).ConfigureAwait(false);
            if (response.TryGetString(property, out var value))
            {
                return value;
            }

            LogMissingProperty(method, property);
            return string.Empty;
        }
        catch (NokiaCareSuiteProtocolException exception)
        {
            LogMethodFailure(method, property, exception);
            return string.Empty;
        }
    }

    private async Task<bool?> ReadBooleanAsync(string method, string property, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ExchangeAsync(method, null, cancellationToken).ConfigureAwait(false);
            if (response.TryGetBoolean(property, out var value))
            {
                return value;
            }

            LogMissingProperty(method, property);
            return null;
        }
        catch (NokiaCareSuiteProtocolException exception)
        {
            LogMethodFailure(method, property, exception);
            return null;
        }
    }

    private async Task<byte[]?> ReadBytesAsync(string method, string property, int? expectedLength,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ExchangeAsync(method, null, cancellationToken).ConfigureAwait(false);
            if (!response.TryGetBytes(property, out var value))
            {
                LogMissingProperty(method, property);
                return null;
            }

            if (expectedLength is int length && value.Length != length)
            {
                CommTrace.Debug("windowsphone",
                    $"Method '{method}' returned {value.Length} bytes for '{property}'; expected {length}.");
                return null;
            }

            return value;
        }
        catch (NokiaCareSuiteProtocolException exception)
        {
            LogMethodFailure(method, property, exception);
            return null;
        }
    }

    private async Task<IReadOnlyList<byte[]>> ReadWlanMacAddressesAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ExchangeAsync("ReadWlanMacAddress", null, cancellationToken).ConfigureAwait(false);
            var addresses = new List<byte[]>(4);
            for (var index = 1; index <= 4; index++)
            {
                var property = "WlanMacAddress" + index;
                if (!response.TryGetBytes(property, out var value))
                {
                    continue;
                }

                if (value.Length != WindowsPhoneConstants.MacAddressLength)
                {
                    CommTrace.Debug("windowsphone",
                        $"Method 'ReadWlanMacAddress' returned {value.Length} bytes for '{property}'; expected "
                        + $"{WindowsPhoneConstants.MacAddressLength}.");
                    continue;
                }

                addresses.Add(value);
            }

            return addresses;
        }
        catch (NokiaCareSuiteProtocolException exception)
        {
            LogMethodFailure("ReadWlanMacAddress", "WlanMacAddress1..4", exception);
            return [];
        }
    }

    private async Task ReadUefiCertificateStatusAsync(WindowsPhoneDeviceInfo info, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ExchangeAsync("GetUefiCertificateStatus", null, cancellationToken)
                .ConfigureAwait(false);
            info.BootPolicy = ReadStringProperty(response, "BootPolicy");
            info.Db = ReadStringProperty(response, "Db");
            info.Dbx = ReadStringProperty(response, "Dbx");
            info.Kek = ReadStringProperty(response, "Kek");
            info.Pk = ReadStringProperty(response, "Pk");
        }
        catch (NokiaCareSuiteProtocolException exception)
        {
            LogMethodFailure("GetUefiCertificateStatus", "BootPolicy/Db/Dbx/Kek/Pk", exception);
        }
    }

    private static string ReadStringProperty(NokiaCareSuiteResponse response, string property)
        => response.TryGetString(property, out var value) ? value : string.Empty;

    private async Task<NokiaCareSuiteResponse> ExchangeAsync(string method, int? subscriptionId,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            for (var attempt = 0; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var id = _nextMessageId++;
                var request = NokiaCareSuiteProtocol.BuildRequest(id, method, subscriptionId);
                var writeTimeout = attempt == 0 ? WindowsPhoneConstants.TransferTimeoutMs : RetryWriteTimeoutMs;
                var written = await _usb.WriteAsync(request, 0, request.Length, writeTimeout,
                    cancellationToken).ConfigureAwait(false);
                if (written == request.Length || written == 0)
                {
                    var response = await ReadResponseAsync(method, id, written == 0, attempt != 0, cancellationToken)
                        .ConfigureAwait(false);
                    if (response is not null)
                    {
                        return response;
                    }

                    if (attempt == 0)
                    {
                        CommTrace.Debug("windowsphone", $"No reply after zero-byte write for {method}; retrying once.");
                        continue;
                    }
                }

                var device = _usb.DeviceInfo;
                throw new IOException(
                    $"The USB backend accepted {written} of {request.Length} bytes of the Nokia Care Suite request "
                    + $"'{method}' (attempt {attempt + 1}, {device.ApiName}/{device.SourceDeviceType}, "
                    + $"{device.VendorId:X4}:{device.ProductId:X4}, OUT 0x{_usb.EndpointOut:X2}, IN 0x{_usb.EndpointIn:X2}).");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NokiaCareSuiteResponse?> ReadResponseAsync(string method, int id, bool probing, bool retried,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[WindowsPhoneConstants.ReadBufferBytes];
        using var collected = new MemoryStream();
        for (var attempt = 0; attempt < WindowsPhoneConstants.MaximumResponseReads; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = WindowsPhoneConstants.MaximumResponseBytes - (int)collected.Length;
            if (remaining <= 0)
            {
                break;
            }

            var limit = Math.Min(buffer.Length, remaining);
            var timeout = probing && collected.Length == 0 ? ReplyProbeTimeoutMs : WindowsPhoneConstants.TransferTimeoutMs;
            var read = await _usb.ReadIntoAsync(buffer, 0, limit, timeout,
                cancellationToken).ConfigureAwait(false);
            if (read < 0 || read > limit)
            {
                throw new IOException(
                    $"The USB backend reported an invalid read length {read} for the Nokia Care Suite response to "
                    + $"'{method}'.");
            }

            if (read == 0)
            {
                if (collected.Length == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (probing)
                    {
                        return null;
                    }

                    throw new IOException(
                        $"The device returned no bytes for the Nokia Care Suite method '{method}'.");
                }

                throw new NokiaCareSuiteProtocolException(
                    $"The Nokia Care Suite response to '{method}' ended before its JSON document was complete.");
            }

            collected.Write(buffer, 0, read);
            var partial = collected.ToArray();
            if (!NokiaCareSuiteProtocol.IsIncompleteResponse(partial))
            {
                var response = NokiaCareSuiteProtocol.ParseResponse(partial, id, probing || retried);
                if (response is not null)
                {
                    return response;
                }

                collected.SetLength(0);
            }
        }

        throw new NokiaCareSuiteProtocolException(
            $"The Nokia Care Suite response to '{method}' exceeded the {WindowsPhoneConstants.MaximumResponseReads} "
            + "read budget.");
    }

    private static void LogMissingProperty(string method, string property)
        => CommTrace.Debug("windowsphone",
            $"Nokia Care Suite method '{method}' returned no usable '{property}'.");

    private static void LogMethodFailure(string method, string property, NokiaCareSuiteProtocolException exception)
        => CommTrace.Debug("windowsphone",
            $"Nokia Care Suite method '{method}' left '{property}' empty: {exception.Message}");
}