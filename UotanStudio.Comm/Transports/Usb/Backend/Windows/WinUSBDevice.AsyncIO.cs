using System.ComponentModel;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.Win32API;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.WinUSBAPI;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal partial class WinUSBDevice
{
    /// <summary>Asynchronously reads one bulk IN chunk through overlapped I/O.
    /// <para>通过重叠 I/O 异步读取一个批量 IN 分块。</para></summary>
    /// <remarks>A disconnection, an aborted overlapped transfer and every other native failure are all fatal: none of them can
    /// be resumed on the same pipe, and reporting any of them as a short transfer collapsed the failure into a zero-byte idle
    /// read that a protocol loop kept waiting on, spinning hundreds of failed bulk transfers per second until the device
    /// re-enumerated. The synchronous <c>ReadChunk</c> already raises <c>UsbChunkStatus.FatalError</c> for the same errors, so
    /// both paths now agree and the session is rebuilt instead. The native error is logged before that report.
    /// <para>断连、重叠传输被中止以及其它所有原生失败都按致命错误上报：它们都无法在同一管道上继续；此前把其中任何一种
    /// 报成短传输，会让失败折叠成零字节的空闲读取，协议循环因此持续等待，并在每秒内空转数百次失败的批量传输，直到设备
    /// 重新枚举。同步 <c>ReadChunk</c> 对同样的错误已经上报 <c>UsbChunkStatus.FatalError</c>，两条路径现在一致，改为重建
    /// 会话。上报前记录原生错误码。</para></remarks>
    protected override async Task<UsbChunkResult> ReadChunkAsync(IntPtr buffer, int length, int timeoutMs, CancellationToken cancellationToken)
    {
        if (_winUsbHandle.IsInvalid)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }

        var effectiveTimeoutMs = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
        try
        {
            var clampedLength = ClampRawIoReadLength(length);
            var transferred = await OverlappedTransferAsync(buffer, clampedLength, _readBulkID, effectiveTimeoutMs, cancellationToken).ConfigureAwait(false);
            if (transferred > 0)
            {
                return UsbChunkResult.Success((int)transferred);
            }

            return RawIoEnabled
                ? UsbChunkResult.Success(0)
                : UsbChunkResult.Timeout(ERROR_SEM_TIMEOUT);
        }
        catch (Win32Exception ex)
        {
            if (IsDisconnectionError(ex.NativeErrorCode))
            {
                return UsbChunkResult.Fatal(ex.NativeErrorCode);
            }

            if (IsAbortedTransferError(ex.NativeErrorCode))
            {
                return ReportAbortedTransfer(ex.NativeErrorCode, _readBulkID);
            }

            UsbTrace.LogError(
                $"WinUSB: async bulk IN chunk failed with native error {ex.NativeErrorCode}; reporting a fatal transfer so the " +
                "session is rebuilt instead of collapsing it into an empty read that the protocol loop keeps waiting on.");
            return UsbChunkResult.Fatal(ex.NativeErrorCode);
        }
    }

    /// <summary>Asynchronously writes one bulk OUT chunk through overlapped I/O.
    /// <para>通过重叠 I/O 异步写入一个批量 OUT 分块。</para></summary>
    /// <remarks>A disconnection, an aborted overlapped transfer and every other native failure are all fatal, matching the
    /// synchronous <c>WriteChunk</c>: reporting one as a short write made it indistinguishable from a device-side short
    /// completion, so the caller could neither retry deliberately nor rebuild the session. The native error is logged before
    /// that report.
    /// <para>断连、重叠传输被中止以及其它所有原生失败都按致命失败上报，与同步 <c>WriteChunk</c> 一致：此前报成短写会使其与
    /// 设备侧短完成无法区分，调用方既无法有意识地重试，也无法重建会话。上报前记录原生错误码。</para></remarks>
    protected override async Task<UsbChunkResult> WriteChunkAsync(IntPtr buffer, int length, int timeoutMs, CancellationToken cancellationToken)
    {
        if (_winUsbHandle.IsInvalid)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }

        var effectiveTimeoutMs = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
        try
        {
            var transferred = await OverlappedTransferAsync(buffer, length, _writeBulkID, effectiveTimeoutMs, cancellationToken).ConfigureAwait(false);
            return transferred > 0
                ? UsbChunkResult.Success((int)transferred)
                : UsbChunkResult.Timeout(ERROR_SEM_TIMEOUT);
        }
        catch (Win32Exception ex)
        {
            if (IsDisconnectionError(ex.NativeErrorCode))
            {
                return UsbChunkResult.Fatal(ex.NativeErrorCode);
            }

            if (IsAbortedTransferError(ex.NativeErrorCode))
            {
                return ReportAbortedTransfer(ex.NativeErrorCode, _writeBulkID);
            }

            UsbTrace.LogError(
                $"WinUSB: async bulk OUT chunk failed with native error {ex.NativeErrorCode}; reporting a fatal transfer so the " +
                "session is rebuilt instead of collapsing it into a short write the caller cannot distinguish from a device short completion.");
            return UsbChunkResult.Fatal(ex.NativeErrorCode);
        }
    }

    public override async Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
    {
        if (_winUsbHandle.IsInvalid)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }

        var effectiveTimeoutMs = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
        await OverlappedTransferAsync(IntPtr.Zero, 0, _writeBulkID, effectiveTimeoutMs, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
    {
        if (_winUsbHandle.IsInvalid)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }
        if (length <= 0)
        {
            return new UsbReadResult(0, false, false);
        }

        ValidateBufferRange(buffer, offset, length);

        var effectiveTimeoutMs = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var ptr = new IntPtr(handle.AddrOfPinnedObject().ToInt64() + offset);
            var transferred = await OverlappedTransferAsync(ptr, length, endpointAddress, effectiveTimeoutMs, cancellationToken).ConfigureAwait(false);
            return transferred == 0
                ? new UsbReadResult(0, isTimeout: true, isShortPacket: false)
                : new UsbReadResult((int)transferred, isTimeout: false, isShortPacket: transferred < length);
        }
        finally
        {
            handle.Free();
        }
    }

    public override async Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
    {
        if (_winUsbHandle.IsInvalid)
        {
            throw new UsbDeviceHandleClosedException("Device handle is closed.");
        }
        ValidateWriteData(data, offset, length);
        if (length == 0)
        {
            return 0;
        }

        var effectiveTimeoutMs = UsbTransferPolicies.NormalizeTimeout(timeoutMs, DefaultTimeoutMs);
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var ptr = new IntPtr(handle.AddrOfPinnedObject().ToInt64() + offset);
            var transferred = await OverlappedTransferAsync(ptr, length, endpointAddress, effectiveTimeoutMs, cancellationToken).ConfigureAwait(false);
            return transferred;
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>
    /// Reports one bulk transfer that the driver aborted on its own as fatal instead of retrying it.
    /// <para>把驱动自行中止的一次批量传输按致命错误上报，而不是重试。</para>
    /// </summary>
    /// <remarks>
    /// An abort means the URB was torn down under us: the endpoint no longer has a defined byte position, and anything
    /// the endpoint still held for the transfer being assembled is gone. Resetting the pipe cannot restore that
    /// position — <c>WinUsb_ResetPipe</c> clears the halt and the data toggle, so the very next read continues from
    /// wherever the device happens to be in its stream. Reporting the abort as a retryable timeout invited exactly that:
    /// the protocol loop re-issued a transfer it could never complete, and a framed link read the middle of a payload as
    /// a frame header, which then faulted the session anyway. A closed handle and a live link fail the same way, so both
    /// paths report the fatal result and let the caller rebuild the session on a clean handle.
    /// <para>中止意味着 URB 被从下方拆除：端点已没有确定的字节位置，端点当时仍持有的、属于正在组装的这次传输的字节也已丢失。
    /// 复位管道无法恢复该位置——<c>WinUsb_ResetPipe</c> 清除 halt 与数据翻转，下一次读取会从设备当前所处的位置继续。
    /// 把中止报成可重试超时正是这样做的后果：协议循环重新发起一次永远无法完成的传输，帧式链路把负载中段读成帧头，
    /// 最终仍然让会话失败。句柄已关闭与链路仍在时结果相同，因此两条路径都上报致命结果，由调用方用干净句柄重建会话。</para>
    /// </remarks>
    /// <param name="nativeError">Native abort error code. <para>中止的原生错误码。</para></param>
    /// <param name="pipeId">Bulk pipe that was aborted. <para>被中止的批量管道。</para></param>
    /// <returns>Always a fatal chunk result. <para>始终为致命的块结果。</para></returns>
    private static UsbChunkResult ReportAbortedTransfer(int nativeError, byte pipeId)
    {
        UsbTrace.LogError(
            $"WinUSB: bulk pipe 0x{pipeId:X2} was aborted by the driver (native error {nativeError}); the endpoint has no " +
            "defined byte position any more, so the transfer is reported as fatal and the session is rebuilt on a clean " +
            "handle instead of resuming a frame whose remaining bytes the abort already discarded.");
        return UsbChunkResult.Fatal(nativeError);
    }

    /// <summary>Whether a native bulk error means the overlapped transfer was aborted rather than left pending.
    /// <para>判断批量传输的原生错误是否表示重叠传输被中止，而不是仍在等待。</para></summary>
    /// <remarks>An aborted overlapped transfer cannot be resumed on the same pipe, so it must reach the caller as a
    /// fault; treating it as a short transfer instead turns it into a zero-byte idle read that a protocol loop keeps
    /// waiting on. The timeout path is classified separately because it aborts its own transfer on purpose.
    /// <para>被中止的重叠传输无法在同一管道上继续，因此必须以故障形式上报；把它当成短传输会让协议循环把它
    /// 读作零字节空闲并继续等待。超时路径单独分类，因为它是主动中止自己的传输。</para></remarks>
    /// <param name="nativeError">Native Win32 error code from the bulk transfer.
    /// <para>批量传输返回的 Win32 原生错误码。</para></param>
    /// <returns><see langword="true"/> for <c>ERROR_OPERATION_ABORTED</c>.
    /// <para>错误为 <c>ERROR_OPERATION_ABORTED</c> 时返回 <see langword="true"/>。</para></returns>
    internal static bool IsAbortedTransferError(int nativeError) => nativeError == ERROR_OPERATION_ABORTED;

    /// <summary>
    /// Performs a single chunk transfer with native overlapped (asynchronous) I/O.
    /// <para>使用原生重叠（异步）I/O 执行单次分块传输。</para>
    /// The OVERLAPPED is freed only after the kernel signals completion; on cancellation or
    /// timeout the driver is asked to abort and we wait for the abort to be acknowledged so
    /// the pinned OVERLAPPED is never freed while the kernel still references it (UAF guard).
    /// <para>OVERLAPPED 只在内核发出完成信号后释放；取消或超时时先要求驱动中止并等待
    /// 中止被确认，绝不释放仍被内核引用的固定 OVERLAPPED（UAF 防护）。</para>
    /// </summary>
    private async Task<uint> OverlappedTransferAsync(IntPtr buffer, int length, byte pipeId, int timeoutMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var evt = new EventWaitHandle(false, EventResetMode.ManualReset);
        var ovHandle = GCHandle.Alloc(new OVERLAPPED { HEvent = evt.SafeWaitHandle.DangerousGetHandle() }, GCHandleType.Pinned);
        var fileHeld = false;
        var usbHeld = false;
        var quarantined = false;
        RegisteredWaitHandle? waiter = null;
        try
        {
            _fileHandle.DangerousAddRef(ref fileHeld);
            _winUsbHandle.DangerousAddRef(ref usbHeld);
            var file = _fileHandle.DangerousGetHandle();
            var usb = _winUsbHandle.DangerousGetHandle();
            var pointer = ovHandle.AddrOfPinnedObject();
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiter = ThreadPool.RegisterWaitForSingleObject(evt,
                (_, _) => completed.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
            var ok = pipeId == _readBulkID
                ? WinUsb_ReadPipe(usb, pipeId, buffer, (uint)length, out var transferred, pointer)
                : WinUsb_WritePipe(usb, pipeId, buffer, (uint)length, out transferred, pointer);
            if (ok)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return transferred;
            }
            var error = Marshal.GetLastWin32Error();
            if (error != ERROR_IO_PENDING)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (error == ERROR_SEM_TIMEOUT || (error == ERROR_NO_DATA && RawIoEnabled)) return 0;
                throw new Win32Exception(error);
            }

            var timedOut = false;
            try
            {
                await completed.Task.WaitAsync(timeoutMs < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(timeoutMs),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                timedOut = ex is TimeoutException;
                if (!CancelIoEx(file, pointer))
                {
                    var cancelError = Marshal.GetLastWin32Error();
                    if (cancelError == ERROR_NOT_FOUND)
                    {
                        UsbTrace.Log(
                            "WinUSB: CancelIoEx found no pending operation to cancel; the overlapped transfer completed before the cancel reached the driver, so its completion is read immediately.");
                    }
                    else
                    {
                        UsbTrace.LogError(
                            $"WinUSB: CancelIoEx failed with native error {cancelError}; waiting up to {AbortAcknowledgementTimeout.TotalMilliseconds} ms for the driver to acknowledge the abort.");
                    }
                }

                try
                {
                    await completed.Task.WaitAsync(AbortAcknowledgementTimeout, CancellationToken.None).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    UsbTrace.LogError(
                        "WinUSB: the driver did not acknowledge the aborted overlapped transfer; quarantining the OVERLAPPED (never freed while the kernel may reference it) and faulting the session so its device endpoint is released instead of being held forever.");
                    QuarantinedTransfers.Adopt(evt, ovHandle);
                    quarantined = true;
                    throw new Win32Exception(ERROR_OPERATION_ABORTED);
                }
            }
            ok = WinUsb_GetOverlappedResult(usb, pointer, out transferred, false);
            error = ok ? 0 : Marshal.GetLastWin32Error();
            cancellationToken.ThrowIfCancellationRequested();
            if (ok) return transferred;
            if (error == ERROR_SEM_TIMEOUT || timedOut && IsAbortedTransferError(error)) return 0;
            throw new Win32Exception(error);
        }
        finally
        {
            waiter?.Unregister(null);
            if (!quarantined)
            {
                ovHandle.Free();
                evt.Dispose();
            }

            if (usbHeld) _winUsbHandle.DangerousRelease();
            if (fileHeld) _fileHandle.DangerousRelease();
        }
    }

    /// <summary>How long the driver may take to acknowledge <c>CancelIoEx</c> before the transfer is quarantined.
    /// <para>驱动确认 <c>CancelIoEx</c> 的允许时长；超时后该传输被隔离。</para></summary>
    private static readonly TimeSpan AbortAcknowledgementTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Keeps aborted transfers whose completion never arrived alive for the life of the process. The kernel may still
    /// reference the pinned <c>OVERLAPPED</c> and its event, so freeing them would be a use-after-free; the transfer is
    /// abandoned instead, which costs one pinned block per stalled abort and lets the owning session fault so the
    /// exclusive device endpoint returns to the pool.
    /// <para>把完成信号始终未到达的中止传输保留到进程结束。内核仍可能引用固定的 <c>OVERLAPPED</c> 及其事件，
    /// 释放它们会造成释放后使用；因此改为放弃该传输，每次卡住的中止只占一块固定内存，并使所属会话失败，
    /// 让独占设备端点回到可用状态。</para>
    /// </summary>
    private static class QuarantinedTransfers
    {
        private static readonly List<(EventWaitHandle Event, GCHandle Overlapped)> Held = [];
        private static readonly Lock Sync = new();

        internal static void Adopt(EventWaitHandle wait, GCHandle overlapped)
        {
            lock (Sync)
            {
                Held.Add((wait, overlapped));
            }
        }
    }
}