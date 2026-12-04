using System.IO.Ports;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

/// <summary>
/// Opens the one port arbitration proved to belong to the endpoint. The port is held exclusively by the
/// returned transport; a failed open never triggers a native USB fallback.
/// <para>打开仲裁已证明确属该端点的唯一端口。端口由返回的传输独占持有；打开失败绝不触发原生 USB 回退。</para>
/// </summary>
internal static class DownloadSerialPortLease
{
    /// <summary>Line speed used by every download protocol that runs over a VCOM/CDC pipe.
    /// <para>所有经 VCOM/CDC 管道运行的下载协议使用的线路速度。</para></summary>
    internal const int DefaultBaudRate = 115200;

    private const int OpenAttempts = 4;
    private const int RetryDelayMs = 150;

    /// <summary>Opens the exact port with bounded retries, then hands over an exclusive lease.
    /// <para>以有界重试打开精确端口，随后交出独占租约。</para></summary>
    /// <param name="portName">The exact port name from arbitration. <para>仲裁得出的精确端口名。</para></param>
    /// <param name="cancellationToken">Cancels the remaining retries. <para>取消剩余重试。</para></param>
    /// <param name="baudRate">Line speed to open with; <see cref="DefaultBaudRate"/> when omitted so a caller that
    /// negotiated a faster download rate keeps it. <para>打开使用的线路速度；省略时取
    /// <see cref="DefaultBaudRate"/>，使已协商更快速率的调用方保持该速率。</para></param>
    /// <returns>A connected transport, or <see langword="null"/> when the port stayed unopenable.
    /// <para>已连接的传输；端口始终无法打开时为 <see langword="null"/>。</para></returns>
    internal static SerialTransport? TryOpen(string portName, CancellationToken cancellationToken,
        int baudRate = DefaultBaudRate)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transport = new SerialTransport(portName, baudRate, Parity.None, 8, StopBits.One,
                Handshake.None);
            try
            {
                transport.Connect();
                UsbTrace.LogFormatted(
                    $"Download arbitration: leased '{portName}' exclusively at {baudRate} baud (attempt {attempt}).");
                return transport;
            }
            catch (Exception error)
            {
                transport.Dispose();
                if (attempt >= OpenAttempts)
                {
                    UsbTrace.LogFormatted($"Download arbitration: opening '{portName}' failed after {attempt} attempts: {error.GetType().Name}: {error.Message}");
                    return null;
                }

                Thread.Sleep(RetryDelayMs);
            }
        }
    }
}