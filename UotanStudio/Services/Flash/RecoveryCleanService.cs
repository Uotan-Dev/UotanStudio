using System.Text;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>Runs a booted recovery's destructive wipe entry points over ADB.
/// <para>通过 ADB 运行已启动 recovery 的破坏性清除入口点。</para>
/// </summary>
public static class RecoveryCleanService
{
    /// <summary>Per-read wait for the wipe command. A recovery wipe stays silent for long stretches, so the budget
    /// matches the unbounded stream path this replaces instead of the thirty-second default.
    /// <para>清除命令的单次读取等待。recovery 清除会在很长时间内没有输出，因此该预算与被替代的无期限流路径一致，而不是
    /// 三十秒的默认值。</para></summary>
    private const int CleanReadTimeoutMs = 600_000;

    /// <summary>Maps a clean mode to the recovery command and executes it, returning the recovery output.
    /// <para>把清除模式映射为 recovery 命令并执行，返回 recovery 的输出。</para>
    /// </summary>
    /// <param name="device">The ADB recovery target device.<para>作为 ADB recovery 目标的设备。</para></param>
    /// <param name="mode">The clean mode to run.<para>要运行的清除模式。</para></param>
    /// <param name="ct">Cancellation for the command exchange.<para>用于命令交换的取消令牌。</para></param>
    /// <returns>The recovery command output text, with the device's standard error appended in the order the legacy
    /// merged service stream reported it.<para>recovery 命令的输出文本；设备的标准错误按旧合并服务流上报的顺序追加在
    /// 其后。</para></returns>
    /// <exception cref="ArgumentException">The target is not an ADB device.
    /// <para>目标不是 ADB 设备。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a supported clean mode.
    /// <para><paramref name="mode"/> 不是受支持的清除模式。</para></exception>
    public static async Task<string> CleanAsync(DetectedDevice device, string mode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.Adb)
        {
            throw new ArgumentException("An ADB recovery target is required.", nameof(device));
        }
        var command = mode switch
        {
            "factoryreset" => "factory_reset",
            "formatdata" => "format data",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Supported modes: factoryreset, formatdata.")
        };

        if (await DeviceFileSystemService.TryRunSettledAdbCommandAsync(device, "twrp " + command, CleanReadTimeoutMs, ct)
                .ConfigureAwait(false) is { Succeeded: true } submitted)
        {
            return submitted.StandardOutput + submitted.StandardError;
        }

        return await App.DeviceMonitor.RunAdbAsync(device,
            session => AdbFileOperations.ReadShellChannelTextAsync(session, "twrp " + command, ct),
            ct).ConfigureAwait(false);
    }
}