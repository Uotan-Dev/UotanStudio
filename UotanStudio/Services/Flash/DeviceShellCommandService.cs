using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>Executes one declared shell command on an ADB target.<para>在 ADB 目标上执行一条已声明的 Shell 命令。</para></summary>
public static class DeviceShellCommandService
{
    private const int CommandReadTimeoutMs = 600_000;

    /// <summary>Runs the command over the exact routed ADB target and returns its UTF-8 output.<para>在精确路由的 ADB 目标上运行命令并返回其 UTF-8 输出。</para></summary>
    /// <param name="device">Target ADB device.<para>目标 ADB 设备。</para></param>
    /// <param name="command">Declared shell command.<para>已声明的 Shell 命令。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The command output decoded as UTF-8, with the device's standard error appended in the order the service
    /// stream reports it.<para>以 UTF-8 解码的命令输出；设备的标准错误按服务流上报的顺序追加在
    /// 其后。</para></returns>
    /// <exception cref="ArgumentException">The target is not an ADB device, or the command is blank.
    /// <para>目标不是 ADB 设备，或命令为空白。</para></exception>
    public static async Task<string> ExecuteAsync(DetectedDevice device, string command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (device.Protocol != DeviceProtocolKind.Adb)
        {
            throw new ArgumentException("An ADB target is required.", nameof(device));
        }

        ct.ThrowIfCancellationRequested();
        if (await DeviceFileSystemService.TryRunSettledAdbCommandAsync(device, command, CommandReadTimeoutMs, ct)
                .ConfigureAwait(false) is { Succeeded: true } submitted)
        {
            return submitted.StandardOutput + submitted.StandardError;
        }

        return await App.DeviceMonitor.RunAdbAsync(device,
            session => AdbFileOperations.ReadShellChannelTextAsync(session, command, ct), ct).ConfigureAwait(false);
    }
}