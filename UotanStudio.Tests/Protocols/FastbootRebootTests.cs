using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Fastboot reboot handling when the bootloader resets its USB link before sending OKAY: a full command frame
/// followed by a disconnect is a successful reboot, while a write that never delivered the frame is still an error.
/// <para>当 bootloader 在发送 OKAY 前复位 USB 链路时的 fastboot 重启处理：完整写入命令帧后断开视为重启成功，
/// 而未送达命令帧的写入失败仍是错误。</para>
/// </summary>
public sealed class FastbootRebootTests
{
    [Fact]
    public void Reboot_DisconnectDuringResponse_IsReportedAsSuccess()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: true, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var response = session.Reboot();

        Assert.True(response.IsSuccess);
        Assert.Equal("reboot", transport.LastCommand);
        Assert.False(session.IsConnected);
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public void Reboot_TransportLosesConnectionAfterWrite_IsReportedAsSuccess()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: false, disconnectDuringWrite: false,
            dropConnectionOnWrite: true);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var response = session.Reboot();

        Assert.True(response.IsSuccess);
        Assert.Equal("reboot", transport.LastCommand);
    }

    [Fact]
    public void Reboot_DisconnectBeforeCommandWritten_IsNotSwallowed()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: false, disconnectDuringWrite: true);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Throws<UsbDeviceDisconnectedException>(() => session.Reboot());
    }

    [Fact]
    public void GetVariable_DisconnectDuringResponse_StillPropagates()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: true, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Throws<UsbDeviceDisconnectedException>(() => session.GetVariable("product", useCache: false));
    }

    [Fact]
    public void Reboot_WithExplicitTimeout_AppliesItToWriteAndResponseWait()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: false, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var response = session.Reboot("recovery", TimeSpan.FromMilliseconds(50));

        Assert.Equal(FastbootResponseState.Timeout, response.State);
        Assert.Equal("reboot-recovery", transport.LastCommand);
        Assert.Equal(50, transport.LastWriteTimeoutMs);
        Assert.InRange(transport.LastReadTimeoutMs, 1, 50);
    }

    [Fact]
    public void Reboot_WithoutExplicitTimeout_KeepsSessionTimeout()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: false, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 50);

        var response = session.Reboot();

        Assert.Equal(FastbootResponseState.Timeout, response.State);
        Assert.Equal("reboot", transport.LastCommand);
        Assert.Equal(50, transport.LastWriteTimeoutMs);
        Assert.InRange(transport.LastReadTimeoutMs, 1, 50);
    }

    [Fact]
    public void Reboot_WithExplicitTimeout_DisconnectDuringResponse_IsReportedAsSuccess()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: true, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var response = session.Reboot("fastboot", TimeSpan.FromSeconds(1));

        Assert.True(response.IsSuccess);
        Assert.Equal("reboot-fastboot", transport.LastCommand);
        Assert.False(session.IsConnected);
    }

    [Fact]
    public void Reboot_WithNonPositiveTimeout_IsRejectedBeforeWriting()
    {
        var transport = new RebootDisconnectTransport(disconnectDuringRead: false, disconnectDuringWrite: false);
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Reboot(null, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Reboot(null, TimeSpan.FromMilliseconds(-1)));
        Assert.Null(transport.LastCommand);
    }

    /// <summary>
    /// Reproduces the reboot reset seen on a real bootloader: the command frame is accepted and the USB link then
    /// disappears with no OKAY frame.
    /// <para>复现真实 bootloader 上观察到的重启复位：命令帧被接受，随后 USB 链路消失且没有 OKAY 帧。</para>
    /// </summary>
    private sealed class RebootDisconnectTransport(bool disconnectDuringRead, bool disconnectDuringWrite,
        bool dropConnectionOnWrite = false) : ICommTransport
    {
        public bool IsConnected { get; private set; } = true;

        public string? LastCommand { get; private set; }

        public int LastReadTimeoutMs { get; private set; }

        public int LastWriteTimeoutMs { get; private set; }

        public void Connect() => IsConnected = true;

        public void Disconnect() => IsConnected = false;

        public void Dispose()
        {
        }

        public void Reset()
        {
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            LastWriteTimeoutMs = timeoutMs;
            if (disconnectDuringWrite)
            {
                throw new UsbDeviceDisconnectedException("USB device disconnected during write (native error: 0x13).", 19);
            }

            LastCommand = Encoding.UTF8.GetString(data, offset, length);
            if (dropConnectionOnWrite)
            {
                IsConnected = false;
            }

            return length;
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            LastReadTimeoutMs = timeoutMs;
            if (disconnectDuringRead)
            {
                throw new UsbDeviceDisconnectedException("USB device disconnected during read (native error: 0x6C).", 108);
            }

            return 0;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Read(buffer, offset, length, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Write(data, offset, length, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }
}