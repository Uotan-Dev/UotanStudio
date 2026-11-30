using System.ComponentModel;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using static UotanStudio.Comm.Transports.Usb.Backend.Windows.WinUSBAPI;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal partial class WinUSBDevice
{
    public override byte[] Read(int length) => Read(length, DefaultTimeoutMs);

    public override byte[] Read(int length, int timeoutMs)
    {
        if (length <= 0)
        {
            return [];
        }

        var data = new byte[length];
        var totalBytesRead = ReadInto(data, 0, length, timeoutMs);
        if (totalBytesRead == length)
        {
            return data;
        }

        if (totalBytesRead == 0)
        {
            return [];
        }

        var realData = new byte[totalBytesRead];
        Buffer.BlockCopy(data, 0, realData, 0, totalBytesRead);
        return realData;
    }

    public override int ReadInto(byte[] buffer, int offset, int length) => ReadInto(buffer, offset, length, DefaultTimeoutMs);

    protected override string BackendName => "winusb";

    protected override bool IsOpen => !_winUsbHandle.IsInvalid;

    /// <inheritdoc/>
    internal override bool IsHandleOpen => !_winUsbHandle.IsInvalid;

    protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
    {
        var clampedLength = ClampRawIoReadLength(length);
        var usb = AcquireWinUsbHandle();
        try
        {
            SetReadPipeTimeout(timeoutMs);
            if (WinUsb_ReadPipe(usb, _readBulkID, buffer, (uint)clampedLength, out var bytesRead, IntPtr.Zero))
            {
                return UsbChunkResult.Success((int)bytesRead);
            }

            var err = Marshal.GetLastWin32Error();

            return err == ERROR_NO_DATA && RawIoEnabled
                ? UsbChunkResult.Success(0)
                : err is ERROR_SEM_TIMEOUT or ERROR_TIMEOUT ? UsbChunkResult.Timeout(err) : UsbChunkResult.Fatal(err);
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

    protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
    {
        var usb = AcquireWinUsbHandle();
        try
        {
            SetWritePipeTimeout(timeoutMs);
            var retryPolicy = UsbTransferPolicies.DefaultRetryPolicy;
            var retryCount = 0;
            while (true)
            {
                if (WinUsb_WritePipe(usb, _writeBulkID, buffer, (uint)length, out var bytesWritten, IntPtr.Zero))
                {
                    return retryCount == 0
                        ? UsbChunkResult.Success((int)bytesWritten)
                        : new UsbChunkResult(UsbChunkStatus.Success, (int)bytesWritten, 0, retryCount);
                }

                var err = Marshal.GetLastWin32Error();
                if (err is ERROR_SEM_TIMEOUT or ERROR_TIMEOUT)
                {
                    return UsbChunkResult.Timeout(err);
                }

                // WinUSB reports ERROR_CRC when another host briefly owns the interface (for example an
                // adb/hdc server racing the debug endpoint). It is transient on real cables; retry within
                // the shared policy instead of tearing down a healthy session.
                // 当另一主机短暂占用接口（如 adb/hdc server 与调试端点竞争）时 WinUSB 会报 ERROR_CRC；
                // 真实线缆上它是瞬态错误，按共享策略重试，不要拆掉健康会话。
                if (err == ERROR_CRC && retryCount < Math.Min(retryPolicy.MaxRetries, 3))
                {
                    retryCount++;
                    if (retryPolicy.RetryDelayMs > 0)
                    {
                        Thread.Sleep(retryPolicy.RetryDelayMs);
                    }

                    continue;
                }

                return retryCount == 0
                    ? UsbChunkResult.Fatal(err)
                    : new UsbChunkResult(UsbChunkStatus.FatalError, 0, err, retryCount);
            }
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

    protected override bool IsDisconnectionError(int nativeError)
        => nativeError is ERROR_DEVICE_NOT_CONNECTED or ERROR_NO_SUCH_DEVICE or ERROR_DEVICE_REMOVED;

    protected override Exception CreateReadFatalException(int nativeError)
        => IsDisconnectionError(nativeError) ? base.CreateReadFatalException(nativeError) : new Win32Exception(nativeError);

    protected override Exception CreateWriteFatalException(int nativeError)
    {
        if (IsDisconnectionError(nativeError))
        {
            return base.CreateWriteFatalException(nativeError);
        }

        if (nativeError == ERROR_CRC)
        {
            return new Win32Exception(nativeError,
                "USB write CRC failure. Check the cable/port, or avoid sharing the ADB interface with an adb server.");
        }

        return new Win32Exception(nativeError);
    }

    public override long Write(byte[] data, int length) => Write(data, length, DefaultTimeoutMs);

    public override void WriteZlp(int timeoutMs)
    {
        var usb = AcquireWinUsbHandle();
        try
        {
            SetWritePipeTimeout(timeoutMs);
            if (!WinUsb_WritePipe(usb, _writeBulkID, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                var err = Marshal.GetLastWin32Error();
                if (err is not ERROR_SEM_TIMEOUT and not ERROR_TIMEOUT)
                {
                    throw new Win32Exception(err);
                }
            }
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

    public override UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
    {
        var usb = AcquireWinUsbHandle();
        try
        {
            if (length <= 0)
            {
                return new UsbReadResult(0, false, false);
            }

            ValidateBufferRange(buffer, offset, length);

            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                if (WinUsb_ReadPipe(usb, endpointAddress,
                    new IntPtr(handle.AddrOfPinnedObject().ToInt64() + offset), (uint)length, out var bytesRead, IntPtr.Zero))
                {
                    return new UsbReadResult((int)bytesRead, isTimeout: false, isShortPacket: bytesRead < length);
                }

                var err = Marshal.GetLastWin32Error();
                return err is ERROR_SEM_TIMEOUT or ERROR_TIMEOUT
                    ? new UsbReadResult(0, isTimeout: true, isShortPacket: false)
                    : new UsbReadResult(0, isTimeout: false, isShortPacket: false);
            }
            finally
            {
                handle.Free();
            }
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

    public override long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
    {
        var usb = AcquireWinUsbHandle();
        try
        {
            ValidateWriteData(data, offset, length);
            if (length == 0)
            {
                return 0;
            }

            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                return WinUsb_WritePipe(usb, endpointAddress,
                    new IntPtr(handle.AddrOfPinnedObject().ToInt64() + offset), (uint)length, out var bytesWritten, IntPtr.Zero)
                    ? bytesWritten
                    : 0;
            }
            finally
            {
                handle.Free();
            }
        }
        finally
        {
            ReleaseWinUsbHandle();
        }
    }

}