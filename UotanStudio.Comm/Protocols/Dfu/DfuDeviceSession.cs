using System.ComponentModel;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// USB DFU 1.0/1.1 and DfuSe session over one leased DFU class interface.
/// <para>运行在一个已租用的 DFU 类接口上的 USB DFU 1.0/1.1 与 DfuSe 会话。</para>
/// </summary>
/// <remarks>
/// The session borrows the USB session owned by the caller or the lease and never disposes it. Every request is a
/// class control transfer (<c>bmRequestType</c> 0x21/0xA1, <c>wIndex</c> = interface number) bounded by
/// <see cref="DfuSessionOptions.RequestTimeoutMilliseconds"/>; status polls are bounded by
/// <see cref="DfuSessionOptions.MaximumPollAttempts"/> and each delay by
/// <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/>. Firmware writes, page erases, mass erases and
/// read-unprotect requests are refused before any I/O unless the exact confirmation phrase is presented.
/// <para>会话借用调用方或租约拥有的 USB 会话，绝不释放它。每次请求都是受
/// <see cref="DfuSessionOptions.RequestTimeoutMilliseconds"/> 约束的类控制传输（<c>bmRequestType</c> 0x21/0xA1，
/// <c>wIndex</c> = 接口号）；状态轮询受 <see cref="DfuSessionOptions.MaximumPollAttempts"/> 约束，每次延迟受
/// <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/> 约束。固件写入、擦页、整片擦除与读保护解除在任何
/// I/O 之前要求精确确认短语，否则拒绝。</para>
/// </remarks>
public sealed class DfuDeviceSession : IAsyncDisposable, IDisposable
{
    /// <summary>Exact phrase that must accompany a DfuSe mass erase. <para>DfuSe 整片擦除必须携带的精确短语。</para></summary>
    public const string MassEraseConfirmation = "ERASE";

    /// <summary>Exact phrase that must accompany a DfuSe page erase. <para>DfuSe 擦页必须携带的精确短语。</para></summary>
    public const string ErasePageConfirmation = "ERASE";

    /// <summary>Exact phrase that must accompany a firmware write through DFU or DfuSe. <para>经 DFU 或 DfuSe 写入固件必须携带的精确短语。</para></summary>
    public const string FlashConfirmation = "FLASH";

    /// <summary>Exact phrase that must accompany a DfuSe read-unprotect request. <para>DfuSe 读保护解除必须携带的精确短语。</para></summary>
    public const string ReadUnprotectConfirmation = "UNPROTECT";

    private readonly IUsbDeviceSession _usb;
    private readonly DfuSessionOptions _options;
    private readonly byte _interfaceNumber;
    private readonly int _transferSize;
    private int _disposed;

    private DfuDeviceSession(IUsbDeviceSession usb, DfuSessionOptions options, byte interfaceNumber,
        DfuFunctionalDescriptor? descriptor, int transferSize)
    {
        _usb = usb;
        _options = options;
        _interfaceNumber = interfaceNumber;
        _transferSize = transferSize;
        FunctionalDescriptor = descriptor;
    }

    /// <summary>Gets the interface number used as <c>wIndex</c> in every DFU request.
    /// <para>获取每个 DFU 请求中作为 <c>wIndex</c> 使用的接口号。</para></summary>
    public byte InterfaceNumber => _interfaceNumber;

    /// <summary>Gets the functional descriptor read at open, or <see langword="null"/> when the device exposed none.
    /// <para>获取打开时读取的功能描述符；设备未提供时为 <see langword="null"/>。</para></summary>
    public DfuFunctionalDescriptor? FunctionalDescriptor { get; }

    /// <summary>Gets the negotiated maximum payload size of one <c>DFU_DNLOAD</c> or <c>DFU_UPLOAD</c> request.
    /// <para>获取单次 <c>DFU_DNLOAD</c> 或 <c>DFU_UPLOAD</c> 请求协商得到的最大负载大小。</para></summary>
    public int TransferSize => _transferSize;

    /// <summary>Gets whether the functional descriptor declares the DfuSe 1.1a version.
    /// <para>获取功能描述符是否声明 DfuSe 1.1a 版本。</para></summary>
    public bool IsDfuSe => FunctionalDescriptor?.IsDfuSe == true;

    /// <summary>Gets the most recently decoded status reply, or <see langword="null"/> before the first status read.
    /// <para>获取最近一次解码的状态应答；首次读取状态前为 <see langword="null"/>。</para></summary>
    public DfuStatusResponse? LastStatus { get; private set; }

    /// <summary>
    /// Opens a DFU session over an already-opened USB interface, optionally reading the DFU functional descriptor
    /// for its transfer size and version.
    /// <para>在已打开的 USB 接口上打开 DFU 会话，并按需读取 DFU 功能描述符以取得传输大小与版本。</para>
    /// </summary>
    /// <param name="usb">The opened USB session; this session never disposes it. <para>已打开的 USB 会话；本会话绝不释放它。</para></param>
    /// <param name="options">Session bounds and overrides, or <see langword="null"/> for defaults. <para>会话边界与覆盖项；默认值时为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the descriptor read. <para>取消描述符读取。</para></param>
    /// <returns>The opened session. <para>已打开的会话。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="usb"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option value is outside its allowed range. <para>某个选项超出允许范围。</para></exception>
    /// <exception cref="DfuProtocolException">The device returned a malformed functional descriptor or the interface is not a DFU interface.</exception>
    /// <exception cref="NotSupportedException">The USB metadata names no unique DFU interface. <para>USB 元数据未指出唯一的 DFU 接口。</para></exception>
    /// <exception cref="TimeoutException">The descriptor request timed out. <para>描述符请求超时。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal static async Task<DfuDeviceSession> OpenAsync(IUsbDeviceSession usb, DfuSessionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(usb);
        cancellationToken.ThrowIfCancellationRequested();
        var effective = (options ?? new DfuSessionOptions()).Clone();
        effective.Validate();
        var interfaceNumber = effective.InterfaceNumber ?? DfuBringUpPolicy.ResolveInterface(usb.DeviceInfo);
        effective.InterfaceNumber = interfaceNumber;
        var descriptor = effective.ReadFunctionalDescriptor
            ? await ReadFunctionalDescriptorAsync(usb, interfaceNumber, effective, cancellationToken).ConfigureAwait(false)
            : null;
        var transferSize = effective.TransferSize
            ?? (descriptor is { TransferSize: > 0 } ? descriptor.TransferSize : DfuConstants.DefaultTransferSize);
        if (transferSize is < 1 or > DfuConstants.MaximumTransferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                $"The DFU transfer size {transferSize} is outside the 1..{DfuConstants.MaximumTransferSize} byte control limit.");
        }

        return new DfuDeviceSession(usb, effective, interfaceNumber, descriptor, transferSize);
    }

    /// <summary>Sends <c>DFU_GETSTATUS</c> and decodes the six-byte reply.
    /// <para>发送 <c>DFU_GETSTATUS</c> 并解码六字节应答。</para></summary>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>The decoded status and state. <para>解码后的状态与状态机值。</para></returns>
    /// <exception cref="DfuProtocolException">The reply was not exactly six bytes. <para>应答不是恰好六字节。</para></exception>
    /// <exception cref="TimeoutException">The request timed out. <para>请求超时。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task<DfuStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var buffer = new byte[DfuConstants.GetStatusLength];
        var transferred = await ControlInAsync(DfuRequest.GetStatus, 0, buffer, cancellationToken).ConfigureAwait(false);
        if (transferred != buffer.Length)
        {
            throw new DfuProtocolException($"The DFU_GETSTATUS reply carried {transferred} bytes; exactly {buffer.Length} are required.");
        }

        var status = DfuStatusResponse.Parse(buffer);
        LastStatus = status;
        return status;
    }

    /// <summary>Sends <c>DFU_CLRSTATUS</c> to leave <c>dfuERROR</c>.
    /// <para>发送 <c>DFU_CLRSTATUS</c> 以离开 <c>dfuERROR</c>。</para></summary>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    public async Task ClearStatusAsync(CancellationToken cancellationToken = default)
    {
        var transferred = await ControlOutAsync(DfuRequest.ClearStatus, 0, null, 0, cancellationToken).ConfigureAwait(false);
        if (transferred != 0)
        {
            throw new DfuProtocolException($"The DFU_CLRSTATUS request transferred {transferred} unexpected data bytes.");
        }
    }

    /// <summary>Sends <c>DFU_ABORT</c> to abandon the current transfer and return to <c>dfuIDLE</c>.
    /// <para>发送 <c>DFU_ABORT</c> 放弃当前传输并返回 <c>dfuIDLE</c>。</para></summary>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    public async Task AbortAsync(CancellationToken cancellationToken = default)
    {
        var transferred = await ControlOutAsync(DfuRequest.Abort, 0, null, 0, cancellationToken).ConfigureAwait(false);
        if (transferred != 0)
        {
            throw new DfuProtocolException($"The DFU_ABORT request transferred {transferred} unexpected data bytes.");
        }
    }

    /// <summary>Sends <c>DFU_GETSTATE</c> and reads the one-byte state value.
    /// <para>发送 <c>DFU_GETSTATE</c> 并读取一字节状态值。</para></summary>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>The reported DFU state. <para>上报的 DFU 状态。</para></returns>
    /// <exception cref="DfuProtocolException">The reply was not one byte. <para>应答不是一个字节。</para></exception>
    public async Task<DfuState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var buffer = new byte[1];
        var transferred = await ControlInAsync(DfuRequest.GetState, 0, buffer, cancellationToken).ConfigureAwait(false);
        if (transferred != 1)
        {
            throw new DfuProtocolException($"The DFU_GETSTATE reply carried {transferred} bytes; exactly 1 is required.");
        }

        return (DfuState)buffer[0];
    }

    /// <summary>Sends <c>DFU_DETACH</c> with the detachment timeout in <c>wValue</c>; the device may re-enumerate.
    /// <para>发送 <c>DFU_DETACH</c>，在 <c>wValue</c> 中携带分离超时；设备可能重新枚举。</para>
    /// </summary>
    /// <param name="timeoutMilliseconds">The detachment timeout in milliseconds. <para>分离超时（毫秒）。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    public async Task DetachAsync(ushort timeoutMilliseconds, CancellationToken cancellationToken = default)
    {
        var transferred = await ControlOutAsync(DfuRequest.Detach, timeoutMilliseconds, null, 0, cancellationToken).ConfigureAwait(false);
        if (transferred != 0)
        {
            throw new DfuProtocolException($"The DFU_DETACH request transferred {transferred} unexpected data bytes.");
        }
    }

    /// <summary>Sends one raw <c>DFU_DNLOAD</c> block without polling the status.
    /// <para>发送一个原始 <c>DFU_DNLOAD</c> 数据块，不轮询状态。</para>
    /// </summary>
    /// <param name="blockNumber">The <c>wValue</c> block / transaction number. <para><c>wValue</c> 块号或事务号。</para></param>
    /// <param name="data">Block payload; at most <see cref="TransferSize"/> bytes, empty for the zero-length end packet.
    /// <para>数据块负载；最多 <see cref="TransferSize"/> 字节，空表示零长结束包。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>The number of payload bytes accepted. <para>已接受的负载字节数。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The payload exceeds the negotiated transfer size. <para>负载超过协商的传输大小。</para></exception>
    /// <exception cref="IOException">The backend transferred fewer bytes than requested. <para>后端传输字节数少于请求量。</para></exception>
    public async Task<int> DownloadAsync(ushort blockNumber, ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        if (data.Length > _transferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(data),
                $"A DFU_DNLOAD block cannot exceed the negotiated transfer size of {_transferSize} bytes.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var buffer = data.IsEmpty ? null : data.ToArray();
        var transferred = await ControlOutAsync(DfuRequest.Download, blockNumber, buffer, data.Length, cancellationToken)
            .ConfigureAwait(false);
        if (transferred != data.Length)
        {
            throw new IOException($"The DFU_DNLOAD request transferred {transferred} of {data.Length} bytes.");
        }

        return transferred;
    }

    /// <summary>Sends one raw <c>DFU_UPLOAD</c> request and returns the bytes the device sent.
    /// <para>发送一个原始 <c>DFU_UPLOAD</c> 请求并返回设备发送的字节。</para>
    /// </summary>
    /// <param name="blockNumber">The <c>wValue</c> block / transaction number. <para><c>wValue</c> 块号或事务号。</para></param>
    /// <param name="length">Requested byte count, between 1 and <see cref="TransferSize"/> inclusive.
    /// <para>请求字节数，介于 1 与 <see cref="TransferSize"/> 之间（含端点）。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>The bytes actually received, possibly fewer than requested. <para>实际收到的字节，可能少于请求量。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The length is outside 1..<see cref="TransferSize"/>.</exception>
    public async Task<byte[]> UploadAsync(ushort blockNumber, int length, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        if (length < 1 || length > _transferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(length),
                $"A DFU_UPLOAD request length must be between 1 and the negotiated transfer size of {_transferSize} bytes.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var buffer = new byte[length];
        var transferred = await ControlInAsync(DfuRequest.Upload, blockNumber, buffer, cancellationToken).ConfigureAwait(false);
        if (transferred < 0 || transferred > length)
        {
            throw new DfuProtocolException($"The DFU_UPLOAD report of {transferred} bytes is outside the requested {length} bytes.");
        }

        return transferred == length ? buffer : buffer[..transferred];
    }

    /// <summary>
    /// Polls status until a download block settles in <c>dfuDNLOAD-IDLE</c>, <c>dfuIDLE</c>, a manifestation state
    /// or an error.
    /// <para>轮询状态直到下载块稳定于 <c>dfuDNLOAD-IDLE</c>、<c>dfuIDLE</c>、生效状态或错误状态。</para>
    /// </summary>
    /// <remarks>
    /// While the device reports <c>dfuDNBUSY</c> or <c>dfuDNLOAD-SYNC</c> the loop waits the reported
    /// <c>bwPollTimeout</c> capped at <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/> and re-reads
    /// status, up to <see cref="DfuSessionOptions.MaximumPollAttempts"/> times. A non-OK <c>bStatus</c>, the
    /// <c>dfuERROR</c> state or a runtime-mode state throws <see cref="DfuProtocolException"/>.
    /// <para>设备报告 <c>dfuDNBUSY</c> 或 <c>dfuDNLOAD-SYNC</c> 时，循环等待上报的 <c>bwPollTimeout</c>（受
    /// <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/> 限制）并重新读取状态，最多
    /// <see cref="DfuSessionOptions.MaximumPollAttempts"/> 次。非 OK 的 <c>bStatus</c>、<c>dfuERROR</c> 状态或
    /// 运行时模式状态会抛出 <see cref="DfuProtocolException"/>。</para>
    /// </remarks>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns>The settled status and state. <para>稳定后的状态与状态机值。</para></returns>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected state. <para>设备上报错误或意外状态。</para></exception>
    /// <exception cref="TimeoutException">The poll limit was exhausted. <para>轮询上限已耗尽。</para></exception>
    public async Task<DfuStatusResponse> WaitForDownloadSettledAsync(CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        for (var attempt = 0; attempt < _options.MaximumPollAttempts; attempt++)
        {
            var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            if (status.Status != DfuStatus.Ok)
            {
                throw new DfuProtocolException(status);
            }

            switch (status.State)
            {
                case DfuState.DownloadIdle:
                case DfuState.Idle:
                case DfuState.Manifest:
                case DfuState.ManifestSync:
                case DfuState.ManifestWaitReset:
                    return status;
                case DfuState.Error:
                    throw new DfuProtocolException(status);
                case DfuState.AppIdle:
                case DfuState.AppDetach:
                    throw new DfuProtocolException("The DFU device is still in runtime mode; detach it before a DFU transfer.", status);
                case DfuState.UploadIdle:
                    throw new DfuProtocolException("The DFU device reported an upload state while a download was pending.", status);
                default:
                    await DelayPollAsync(status.PollTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        throw new TimeoutException(
            $"The DFU device did not settle within {_options.MaximumPollAttempts} status polls (last state {LastStatus?.State}, status {LastStatus?.Status}).");
    }

    /// <summary>
    /// Polls status after the zero-length completion packet until manifestation ends in <c>dfuIDLE</c> or
    /// <c>dfuMANIFEST-WAIT-RESET</c>.
    /// <para>零长结束包之后轮询状态，直到生效过程结束于 <c>dfuIDLE</c> 或 <c>dfuMANIFEST-WAIT-RESET</c>。</para>
    /// </summary>
    /// <remarks>
    /// <c>dfuMANIFEST-SYNC</c> and <c>dfuMANIFEST</c> wait the reported <c>bwPollTimeout</c>, or
    /// <see cref="DfuSessionOptions.ManifestRetryDelayMilliseconds"/> when it is zero, capped at
    /// <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/>. <c>dfuMANIFEST-WAIT-RESET</c> is returned
    /// as a successful terminal state because the device now requires a USB reset; the caller decides whether to
    /// reset.
    /// <para><c>dfuMANIFEST-SYNC</c> 与 <c>dfuMANIFEST</c> 等待上报的 <c>bwPollTimeout</c>；为零时等待
    /// <see cref="DfuSessionOptions.ManifestRetryDelayMilliseconds"/>，并受
    /// <see cref="DfuSessionOptions.MaximumPollTimeoutMilliseconds"/> 限制。<c>dfuMANIFEST-WAIT-RESET</c> 作为
    /// 成功终态返回，因为设备此时需要 USB 复位，由调用方决定是否复位。</para>
    /// </remarks>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns>The final status and state. <para>最终状态与状态机值。</para></returns>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected state. <para>设备上报错误或意外状态。</para></exception>
    /// <exception cref="TimeoutException">The poll limit was exhausted. <para>轮询上限已耗尽。</para></exception>
    public async Task<DfuStatusResponse> WaitForManifestAsync(CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        for (var attempt = 0; attempt < _options.MaximumPollAttempts; attempt++)
        {
            var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            if (status.Status != DfuStatus.Ok)
            {
                throw new DfuProtocolException(status);
            }

            switch (status.State)
            {
                case DfuState.Idle:
                case DfuState.ManifestWaitReset:
                    return status;
                case DfuState.Error:
                    throw new DfuProtocolException(status);
                case DfuState.AppIdle:
                case DfuState.AppDetach:
                    throw new DfuProtocolException("The DFU device returned to runtime mode before manifestation completed.", status);
                case DfuState.ManifestSync:
                case DfuState.Manifest:
                case DfuState.DownloadIdle:
                case DfuState.DownloadSync:
                case DfuState.DownloadBusy:
                    await DelayManifestAsync(status.PollTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new DfuProtocolException("The DFU device reported an unexpected state during manifestation.", status);
            }
        }

        throw new TimeoutException(
            $"The DFU device did not finish manifestation within {_options.MaximumPollAttempts} status polls (last state {LastStatus?.State}, status {LastStatus?.Status}).");
    }

    /// <summary>
    /// Downloads a standard DFU firmware image: chunks of <see cref="TransferSize"/> with ascending block numbers,
    /// each followed by a bounded status poll, then a zero-length completion packet and the manifestation wait.
    /// <para>下载标准 DFU 固件镜像：以 <see cref="TransferSize"/> 分块并递增块号，每块后执行有界状态轮询，随后发送
    /// 零长结束包并等待生效过程。</para>
    /// </summary>
    /// <param name="firmware">Payload bytes, excluding any file suffix. <para>负载字节，不含文件后缀。</para></param>
    /// <param name="confirmation">The exact confirmation phrase <see cref="FlashConfirmation"/>; a mismatch throws before any device I/O.
    /// <para>精确确认短语 <see cref="FlashConfirmation"/>；不匹配时在任何设备 I/O 之前抛出。</para></param>
    /// <param name="progress">Optional sink receiving cumulative payload bytes after each block. <para>可选的进度接收器，每块后接收累计负载字节数。</para></param>
    /// <param name="cancellationToken">Cancels the download between blocks and during polls. <para>在块之间及轮询期间取消下载。</para></param>
    /// <returns>The status that ended manifestation. <para>结束生效过程时的状态。</para></returns>
    /// <exception cref="InvalidOperationException">The confirmation phrase does not match; no I/O occurred.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The payload needs more than 65535 data blocks. <para>负载需要超过 65535 个数据块。</para></exception>
    /// <exception cref="DfuProtocolException">A block failed or the device reported an unexpected state. <para>某块失败或设备上报意外状态。</para></exception>
    /// <exception cref="TimeoutException">A status poll or manifest wait exhausted its limit. <para>状态轮询或生效等待耗尽其上限。</para></exception>
    public async Task<DfuStatusResponse> WriteFirmwareAsync(ReadOnlyMemory<byte> firmware, string confirmation,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        EnsureConfirmation(confirmation, FlashConfirmation, nameof(WriteFirmwareAsync));
        cancellationToken.ThrowIfCancellationRequested();
        var maximumLength = (long)_transferSize * ushort.MaxValue;
        if (firmware.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(nameof(firmware),
                $"The payload exceeds the {maximumLength}-byte block-number space of the negotiated transfer size.");
        }

        var block = 0;
        var sent = 0;
        while (sent < firmware.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkLength = Math.Min(_transferSize, firmware.Length - sent);
            await DownloadAsync((ushort)block, firmware.Slice(sent, chunkLength), cancellationToken).ConfigureAwait(false);
            block++;
            var settled = await WaitForDownloadSettledAsync(cancellationToken).ConfigureAwait(false);
            sent += chunkLength;
            progress?.Report(sent);
            if (settled.State is DfuState.Manifest or DfuState.ManifestSync or DfuState.ManifestWaitReset)
            {
                if (sent < firmware.Length)
                {
                    throw new DfuProtocolException("The DFU device entered the manifest phase before all payload bytes were sent.", settled);
                }

                return await WaitForManifestAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await DownloadAsync((ushort)block, ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);
        return await WaitForManifestAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a standard DFU upload: ascending blocks from block 0 until <paramref name="length"/> bytes arrive or a
    /// short block ends the transfer, then verifies the status and returns the device to <c>dfuIDLE</c>.
    /// <para>读取标准 DFU 上传：从块 0 开始递增块号，直到收到 <paramref name="length"/> 字节或短块结束传输，随后校验
    /// 状态并使设备返回 <c>dfuIDLE</c>。</para>
    /// </summary>
    /// <param name="length">Maximum byte count to read; zero returns an empty array without device I/O.
    /// <para>要读取的最大字节数；为零时不做设备 I/O 并返回空数组。</para></param>
    /// <param name="progress">Optional sink receiving cumulative bytes received. <para>可选的进度接收器，接收累计已收字节数。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>The bytes received, possibly fewer than requested after a short block. <para>收到的字节，短块后可能少于请求量。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The length is negative, exceeds the configured maximum or needs more block numbers than 16 bits provide.</exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected state. <para>设备上报错误或意外状态。</para></exception>
    public Task<byte[]> ReadFirmwareAsync(int length, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
        => UploadCoreAsync(length, 0, progress, cancellationToken);

    /// <summary>
    /// Sends a DfuSe <c>SET_ADDRESS</c> special command and returns the device to <c>dfuIDLE</c> after it completes.
    /// <para>发送 DfuSe <c>SET_ADDRESS</c> 特殊命令，并在完成后使设备返回 <c>dfuIDLE</c>。</para>
    /// </summary>
    /// <param name="address">The address pointer to set. <para>要设置的地址指针。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    public Task SetAddressAsync(uint address, CancellationToken cancellationToken = default)
        => ExecuteSpecialCommandAsync(DfuSeCommandFrames.SetAddress(address), false, cancellationToken);

    /// <summary>
    /// Erases the DfuSe page containing <paramref name="address"/> through an <c>ERASE_PAGE</c> special command.
    /// <para>通过 <c>ERASE_PAGE</c> 特殊命令擦除包含 <paramref name="address"/> 的 DfuSe 页。</para>
    /// </summary>
    /// <param name="address">The page address to erase. <para>要擦除的页地址。</para></param>
    /// <param name="confirmation">The exact confirmation phrase <see cref="ErasePageConfirmation"/>; a mismatch throws before any device I/O.
    /// <para>精确确认短语 <see cref="ErasePageConfirmation"/>；不匹配时在任何设备 I/O 之前抛出。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <exception cref="InvalidOperationException">The confirmation phrase does not match; no I/O occurred.</exception>
    public Task ErasePageAsync(uint address, string confirmation, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        EnsureConfirmation(confirmation, ErasePageConfirmation, nameof(ErasePageAsync));
        return ErasePageCoreAsync(address, cancellationToken);
    }

    private Task ErasePageCoreAsync(uint address, CancellationToken cancellationToken)
        => ExecuteSpecialCommandAsync(DfuSeCommandFrames.ErasePage(address), false, cancellationToken);

    /// <summary>
    /// Sends the one-byte DfuSe mass-erase frame. The call throws before any device I/O unless
    /// <paramref name="confirmation"/> equals <see cref="MassEraseConfirmation"/>.
    /// <para>发送单字节 DfuSe 整片擦除帧。除非 <paramref name="confirmation"/> 等于
    /// <see cref="MassEraseConfirmation"/>，否则在任何设备 I/O 之前抛出。</para>
    /// </summary>
    /// <param name="confirmation">The exact confirmation phrase <see cref="MassEraseConfirmation"/>.
    /// <para>精确确认短语 <see cref="MassEraseConfirmation"/>。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <exception cref="InvalidOperationException">The confirmation phrase does not match; no I/O occurred.</exception>
    public Task MassEraseAsync(string confirmation, CancellationToken cancellationToken = default)
    {
        EnsureConfirmation(confirmation, MassEraseConfirmation, nameof(MassEraseAsync));
        return ExecuteSpecialCommandAsync(DfuSeCommandFrames.MassErase(), false, cancellationToken);
    }

    /// <summary>
    /// Sends the one-byte DfuSe read-unprotect frame, which erases the flash and resets the device. The call throws
    /// before any device I/O unless <paramref name="confirmation"/> equals <see cref="ReadUnprotectConfirmation"/>.
    /// <para>发送单字节 DfuSe 读保护解除帧，该命令会擦除闪存并复位设备。除非 <paramref name="confirmation"/> 等于
    /// <see cref="ReadUnprotectConfirmation"/>，否则在任何设备 I/O 之前抛出。</para>
    /// </summary>
    /// <remarks>
    /// After the command the device erases and resets, so it may disconnect before or after the status read. The
    /// method does not send <c>DFU_ABORT</c> for this command.
    /// <para>命令发出后设备会擦除并复位，因此可能在状态读取前后断开连接。本方法不会为该命令发送 <c>DFU_ABORT</c>。</para>
    /// </remarks>
    /// <param name="confirmation">The exact confirmation phrase <see cref="ReadUnprotectConfirmation"/>.
    /// <para>精确确认短语 <see cref="ReadUnprotectConfirmation"/>。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <exception cref="InvalidOperationException">The confirmation phrase does not match; no I/O occurred.</exception>
    public Task ReadUnprotectAsync(string confirmation, CancellationToken cancellationToken = default)
    {
        EnsureConfirmation(confirmation, ReadUnprotectConfirmation, nameof(ReadUnprotectAsync));
        return ExecuteSpecialCommandAsync(DfuSeCommandFrames.ReadUnprotect(), true, cancellationToken);
    }

    /// <summary>
    /// Downloads a raw binary payload to a DfuSe address: erases each touched page (when enabled), sets the address
    /// for every chunk, downloads chunk data with block number 2 and polls status after each chunk.
    /// <para>把原始二进制负载下载到 DfuSe 地址：擦除每个触及的页（启用时）、为每个分块设置地址、以块号 2 下
    /// 载分块并在每块后轮询状态。</para>
    /// </summary>
    /// <remarks>
    /// The confirmation gate covers the whole write, including every page erase this method performs; internal page
    /// erases are never issued without that gate, and the public <see cref="ErasePageAsync"/> keeps its own
    /// <see cref="ErasePageConfirmation"/> gate.
    /// <para>确认门覆盖整次写入（包括本方法执行的每次擦页）；未经该确认绝不发出内部擦页，公共
    /// <see cref="ErasePageAsync"/> 保留自己的 <see cref="ErasePageConfirmation"/> 确认门。</para>
    /// </remarks>
    /// <param name="address">Destination address of the first payload byte. <para>首个负载字节的目标地址。</para></param>
    /// <param name="data">Payload bytes; must not be empty. <para>负载字节；不能为空。</para></param>
    /// <param name="options">Page size and whether pages are erased; <see langword="null"/> uses defaults (page erase required).
    /// <para>页大小与是否擦页；<see langword="null"/> 使用默认值（要求提供页大小）。</para></param>
    /// <param name="confirmation">The exact confirmation phrase <see cref="FlashConfirmation"/>; a mismatch throws before any device I/O.
    /// <para>精确确认短语 <see cref="FlashConfirmation"/>；不匹配时在任何设备 I/O 之前抛出。</para></param>
    /// <param name="progress">Optional sink receiving cumulative payload bytes after each chunk. <para>可选进度接收器，每块后接收累计负载字节数。</para></param>
    /// <param name="cancellationToken">Cancels the download. <para>取消下载。</para></param>
    /// <returns>The status that settled the last chunk. <para>最后一块稳定后的状态。</para></returns>
    /// <exception cref="InvalidOperationException">The confirmation phrase does not match; no I/O occurred.</exception>
    /// <exception cref="ArgumentException">The payload is empty or the page size option is invalid. <para>负载为空或页大小选项无效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The address range exceeds 32 bits. <para>地址范围超出 32 位。</para></exception>
    /// <exception cref="DfuProtocolException">A DfuSe command or chunk failed. <para>某条 DfuSe 命令或分块失败。</para></exception>
    public async Task<DfuStatusResponse> WriteDfuSeAsync(uint address, ReadOnlyMemory<byte> data, string confirmation,
        DfuSeDownloadOptions? options = null, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        EnsureConfirmation(confirmation, FlashConfirmation, nameof(WriteDfuSeAsync));
        options ??= new DfuSeDownloadOptions();
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        if (data.IsEmpty)
        {
            throw new ArgumentException("The DfuSe download payload must not be empty.", nameof(data));
        }

        var rangeEnd = (ulong)address + (ulong)data.Length;
        if (rangeEnd > 0x1_0000_0000UL)
        {
            throw new ArgumentOutOfRangeException(nameof(address), "The DfuSe download range exceeds the 32-bit address space.");
        }

        var pageSize = (ulong)options.PageSize;
        ulong erasedThrough = 0;
        var hasErased = false;
        var settled = default(DfuStatusResponse);
        var offset = 0;
        while (offset < data.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkLength = Math.Min(_transferSize, data.Length - offset);
            var chunkAddress = checked(address + (uint)offset);
            if (options.ErasePages)
            {
                var firstPage = (ulong)chunkAddress & ~(pageSize - 1);
                var exclusiveEnd = ((ulong)chunkAddress + (ulong)chunkLength + pageSize - 1) & ~(pageSize - 1);
                var page = hasErased ? Math.Max(firstPage, erasedThrough) : firstPage;
                for (; page < exclusiveEnd; page += pageSize)
                {
                    await ErasePageCoreAsync((uint)page, cancellationToken).ConfigureAwait(false);
                }

                if (!hasErased || exclusiveEnd > erasedThrough)
                {
                    erasedThrough = exclusiveEnd;
                }

                hasErased = true;
            }

            await SetAddressAsync(chunkAddress, cancellationToken).ConfigureAwait(false);
            await DownloadAsync(DfuConstants.DfuSeDataTransaction, data.Slice(offset, chunkLength), cancellationToken)
                .ConfigureAwait(false);
            settled = await WaitForDownloadSettledAsync(cancellationToken).ConfigureAwait(false);
            offset += chunkLength;
            progress?.Report(offset);
        }

        return settled;
    }

    /// <summary>
    /// Uploads a DfuSe memory range: sets the address pointer, then reads ascending blocks starting at block 2 until
    /// <paramref name="length"/> bytes arrive or a short block ends the transfer, and returns the device to
    /// <c>dfuIDLE</c>.
    /// <para>上传 DfuSe 内存范围：设置地址指针后从块 2 开始按递增块号读取，直到收到 <paramref name="length"/> 字节或短块
    /// 结束传输，并使设备返回 <c>dfuIDLE</c>。</para>
    /// </summary>
    /// <param name="address">Start address of the memory range. <para>内存范围的起始地址。</para></param>
    /// <param name="length">Byte count to read; zero returns an empty array without device I/O.
    /// <para>要读取的字节数；为零时不做设备 I/O 并返回空数组。</para></param>
    /// <param name="progress">Optional sink receiving cumulative bytes received. <para>可选进度接收器，接收累计已收字节数。</para></param>
    /// <param name="cancellationToken">Cancels the upload. <para>取消上传。</para></param>
    /// <returns>The bytes received, possibly fewer than requested after a short block. <para>收到的字节，短块后可能少于请求量。</para></returns>
    /// <exception cref="ArgumentException">The length is negative or the range exceeds 32 bits. <para>长度无效或范围超出 32 位。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected state. <para>设备上报错误或意外状态。</para></exception>
    public async Task<byte[]> ReadDfuSeAsync(uint address, int length, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The DfuSe upload length must not be negative.");
        }

        if ((ulong)address + (ulong)length > 0x1_0000_0000UL)
        {
            throw new ArgumentException("The DfuSe upload range exceeds the 32-bit address space.", nameof(length));
        }

        ValidateUploadLength(length, DfuConstants.DfuSeDataTransaction);
        cancellationToken.ThrowIfCancellationRequested();
        if (length == 0)
        {
            return [];
        }

        await SetAddressAsync(address, cancellationToken).ConfigureAwait(false);
        return await UploadCoreAsync(length, DfuConstants.DfuSeDataTransaction, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Leaves DfuSe download mode by sending a zero-length <c>DFU_DNLOAD</c> with block number 2 and polling status
    /// until the device reports a manifestation state or returns to idle.
    /// <para>发送块号为 2 的零长 <c>DFU_DNLOAD</c> 并轮询状态，直到设备报告生效状态或返回空闲。
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <returns>The status that settled the leave request. <para>离开请求稳定后的状态。</para></returns>
    public async Task<DfuStatusResponse> LeaveDfuSeAsync(CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        await DownloadAsync(DfuConstants.DfuSeDataTransaction, ReadOnlyMemory<byte>.Empty, cancellationToken)
            .ConfigureAwait(false);
        return await WaitForDownloadSettledAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Releases this session; the borrowed USB session stays owned by the caller or the lease.
    /// <para>释放本会话；借用的 USB 会话仍归调用方或租约所有。</para></summary>
    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

    /// <summary>Releases this session; the borrowed USB session stays owned by the caller or the lease.
    /// <para>释放本会话；借用的 USB 会话仍归调用方或租约所有。</para></summary>
    /// <returns>A completed task. <para>已完成的任务。</para></returns>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private static async Task<DfuFunctionalDescriptor?> ReadFunctionalDescriptorAsync(IUsbDeviceSession usb,
        byte interfaceNumber, DfuSessionOptions options, CancellationToken cancellationToken)
    {
        var buffer = new byte[DfuConstants.FunctionalDescriptorVersionLength];
        var setup = new UsbSetupPacket
        {
            RequestType = DfuConstants.StandardDeviceInRequestType,
            Request = DfuConstants.StandardGetDescriptorRequest,
            Value = (ushort)(DfuConstants.FunctionalDescriptorType << 8),
            Index = interfaceNumber,
            Length = (ushort)buffer.Length
        };
        var timeoutMs = options.RequestTimeoutMilliseconds;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);
        int transferred;
        try
        {
            transferred = await usb.ControlTransferAsync(setup, buffer, 0, buffer.Length, timeoutMs, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Reading the DFU functional descriptor timed out after {timeoutMs} ms.", exception);
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or NotSupportedException)
        {
            return null;
        }

        if (transferred <= 0)
        {
            return null;
        }

        if (transferred > buffer.Length)
        {
            throw new DfuProtocolException($"The DFU functional descriptor returned {transferred} bytes; at most {buffer.Length} were requested.");
        }

        if (!DfuFunctionalDescriptor.TryParse(buffer.AsSpan(0, transferred), out var descriptor))
        {
            var typeByte = transferred > 1 ? buffer[1] : (byte)0;
            throw new DfuProtocolException($"The device returned an invalid DFU functional descriptor ({transferred} bytes, type 0x{typeByte:X2}).");
        }

        return descriptor;
    }

    private async Task<byte[]> UploadCoreAsync(int length, ushort firstBlock, IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        EnsureOpen();
        ValidateUploadLength(length, firstBlock);
        cancellationToken.ThrowIfCancellationRequested();
        if (length == 0)
        {
            return [];
        }

        var result = new byte[length];
        var written = 0;
        var block = (int)firstBlock;
        while (written < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = Math.Min(_transferSize, length - written);
            var data = await UploadAsync((ushort)block, chunk, cancellationToken).ConfigureAwait(false);
            block++;
            data.CopyTo(result, written);
            written += data.Length;
            progress?.Report(written);
            if (data.Length < chunk)
            {
                break;
            }
        }

        await CompleteUploadAsync(cancellationToken).ConfigureAwait(false);
        return written == length ? result : result[..written];
    }

    private void ValidateUploadLength(int length, ushort firstBlock)
    {
        if (length < 0 || length > _options.MaximumTransferLength)
        {
            throw new ArgumentOutOfRangeException(nameof(length),
                $"The upload length must be between 0 and {_options.MaximumTransferLength} bytes.");
        }

        var availableBlocks = ushort.MaxValue - firstBlock + 1;
        if ((long)length > (long)_transferSize * availableBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(length),
                "The upload length exceeds the block-number space of the negotiated transfer size.");
        }
    }

    private async Task CompleteUploadAsync(CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status.Status != DfuStatus.Ok)
        {
            throw new DfuProtocolException(status);
        }

        switch (status.State)
        {
            case DfuState.Idle:
                return;
            case DfuState.UploadIdle:
                await AbortAsync(cancellationToken).ConfigureAwait(false);
                await WaitForIdleAsync(cancellationToken).ConfigureAwait(false);
                return;
            case DfuState.Error:
                throw new DfuProtocolException(status);
            case DfuState.AppIdle:
            case DfuState.AppDetach:
                throw new DfuProtocolException("The DFU device is in runtime mode after the upload.", status);
            default:
                throw new DfuProtocolException("The DFU device reported an unexpected state after the upload.", status);
        }
    }

    private async Task ExecuteSpecialCommandAsync(byte[] frame, bool readUnprotect, CancellationToken cancellationToken)
    {
        EnsureOpen();
        if (frame.Length > _transferSize)
        {
            throw new DfuProtocolException(
                $"The DfuSe command frame is {frame.Length} bytes, larger than the negotiated transfer size {_transferSize}.");
        }

        await DownloadAsync(0, frame, cancellationToken).ConfigureAwait(false);
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status.Status != DfuStatus.Ok)
        {
            throw new DfuProtocolException(status);
        }

        if (status.State == DfuState.Error)
        {
            throw new DfuProtocolException(status);
        }

        if (status.State is DfuState.AppIdle or DfuState.AppDetach)
        {
            throw new DfuProtocolException("The DFU device is still in runtime mode; detach it before a DfuSe command.", status);
        }

        if (readUnprotect)
        {
            if (status.State is DfuState.DownloadBusy or DfuState.DownloadSync)
            {
                await DelayPollAsync(status.PollTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        await WaitForCommandCompletionAsync(status, cancellationToken).ConfigureAwait(false);
        await AbortAsync(cancellationToken).ConfigureAwait(false);
        await WaitForIdleAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<DfuStatusResponse> WaitForCommandCompletionAsync(DfuStatusResponse status,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < _options.MaximumPollAttempts; attempt++)
        {
            switch (status.State)
            {
                case DfuState.DownloadIdle:
                case DfuState.Idle:
                    return status;
                case DfuState.Error:
                    throw new DfuProtocolException(status);
                case DfuState.AppIdle:
                case DfuState.AppDetach:
                    throw new DfuProtocolException("The DFU device is still in runtime mode; detach it before a DfuSe command.", status);
                case DfuState.Manifest:
                case DfuState.ManifestSync:
                case DfuState.ManifestWaitReset:
                case DfuState.UploadIdle:
                    throw new DfuProtocolException("The DFU device reported an unexpected state after a DfuSe command.", status);
                default:
                    await DelayPollAsync(status.PollTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
                    status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
                    if (status.Status != DfuStatus.Ok)
                    {
                        throw new DfuProtocolException(status);
                    }

                    break;
            }
        }

        throw new TimeoutException(
            $"The DfuSe command did not complete within {_options.MaximumPollAttempts} status polls (last state {LastStatus?.State}, status {LastStatus?.Status}).");
    }

    private async Task<DfuStatusResponse> WaitForIdleAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < _options.MaximumPollAttempts; attempt++)
        {
            var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            if (status.Status != DfuStatus.Ok)
            {
                throw new DfuProtocolException(status);
            }

            switch (status.State)
            {
                case DfuState.Idle:
                    return status;
                case DfuState.Error:
                    throw new DfuProtocolException(status);
                case DfuState.AppIdle:
                case DfuState.AppDetach:
                    throw new DfuProtocolException("The DFU device is still in runtime mode; detach it before a DfuSe command.", status);
                case DfuState.Manifest:
                case DfuState.ManifestSync:
                case DfuState.ManifestWaitReset:
                case DfuState.UploadIdle:
                    throw new DfuProtocolException("The DFU device reported an unexpected state while returning to DfuSe idle.", status);
                default:
                    await DelayPollAsync(status.PollTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        throw new TimeoutException(
            $"The DFU device did not return to dfuIDLE within {_options.MaximumPollAttempts} status polls (last state {LastStatus?.State}, status {LastStatus?.Status}).");
    }

    private Task<int> ControlInAsync(DfuRequest request, ushort value, byte[] buffer, CancellationToken cancellationToken)
        => TransferAsync(DfuConstants.RequestTypeIn, request, value, buffer, buffer.Length, cancellationToken);

    private Task<int> ControlOutAsync(DfuRequest request, ushort value, byte[]? buffer, int length,
        CancellationToken cancellationToken)
        => TransferAsync(DfuConstants.RequestTypeOut, request, value, buffer, length, cancellationToken);

    private async Task<int> TransferAsync(byte requestType, DfuRequest request, ushort value, byte[]? buffer, int length,
        CancellationToken cancellationToken)
    {
        EnsureOpen();
        cancellationToken.ThrowIfCancellationRequested();
        var timeoutMs = _options.RequestTimeoutMilliseconds;
        var setup = new UsbSetupPacket
        {
            RequestType = requestType,
            Request = (byte)request,
            Value = value,
            Index = _interfaceNumber,
            Length = (ushort)length
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);
        try
        {
            return await _usb.ControlTransferAsync(setup, buffer, 0, length, timeoutMs, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The DFU_{request} control request timed out after {timeoutMs} ms.", exception);
        }
    }

    private async Task DelayPollAsync(int pollTimeoutMilliseconds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capped = Math.Min(Math.Max(pollTimeoutMilliseconds, 0), _options.MaximumPollTimeoutMilliseconds);
        if (capped > 0)
        {
            await Task.Delay(capped, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DelayManifestAsync(int pollTimeoutMilliseconds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requested = pollTimeoutMilliseconds > 0 ? pollTimeoutMilliseconds : _options.ManifestRetryDelayMilliseconds;
        var capped = Math.Min(Math.Max(requested, 0), _options.MaximumPollTimeoutMilliseconds);
        if (capped > 0)
        {
            await Task.Delay(capped, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void EnsureConfirmation(string confirmation, string required, string method)
    {
        if (!string.Equals(confirmation, required, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"DfuDeviceSession.{method} requires the exact confirmation phrase '{required}' before any device I/O.");
        }
    }

    private void EnsureOpen() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}