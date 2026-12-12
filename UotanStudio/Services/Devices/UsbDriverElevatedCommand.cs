using System.Runtime.Versioning;
using UotanStudio.Comm.Transports.Usb.Drivers;

namespace UotanStudio.Services.Devices;

/// <summary>
/// The elevated-helper command line used by the USB takeover: the running process relaunches the
/// application with <c>runas</c>, and the new process parses these arguments, runs the takeover or release,
/// and writes the outcome to the result file for the parent to read.
/// <para>USB 接管使用的提权助手命令行：当前进程以 <c>runas</c> 重启应用，新进程解析这些参数，执行接管或
/// 解除接管，并把结果写入父进程读取的结果文件。</para>
/// </summary>
public static class UsbDriverElevatedCommand
{
    /// <summary>
    /// The switch selecting the device takeover; followed by the instance id, the hardware id and the
    /// optional device description the generated INF publishes.
    /// <para>选择设备接管的开关；后接实例 ID、硬件 ID，以及生成的 INF 发布的可选设备描述。</para>
    /// </summary>
    public const string TakeoverSwitch = "--usb-driver-takeover";

    /// <summary>
    /// The switch selecting a signature pre-install; followed by the device description and one or more
    /// hardware ids. No device needs to be present.
    /// <para>选择签名预装的开关；后接设备描述与一个或多个硬件 ID，无需设备在位。</para>
    /// </summary>
    public const string InstallSignatureSwitch = "--usb-driver-install-signature";

    /// <summary>
    /// The switch selecting the end of a device takeover; followed by the instance id.
    /// <para>选择结束设备接管的开关；后接实例 ID。</para>
    /// </summary>
    public const string ReleaseSwitch = "--usb-driver-release";

    /// <summary>
    /// The switch carrying the file the helper writes its outcome to.
    /// <para>携带助手写入结果文件路径的开关。</para>
    /// </summary>
    public const string ResultSwitch = "--usb-driver-result";

    /// <summary>
    /// Gets whether the arguments select the elevated driver helper mode.
    /// <para>获取参数是否选择提权驱动助手模式。</para>
    /// </summary>
    /// <param name="args">The process arguments. <para>进程参数。</para></param>
    /// <returns>
    /// <see langword="true"/> when the first argument selects a takeover or release.
    /// <para>首个参数选择接管或解除接管时为 <see langword="true"/>。</para>
    /// </returns>
    public static bool IsRequested(string[] args) =>
        args is [TakeoverSwitch or ReleaseSwitch or InstallSignatureSwitch, ..];

    /// <summary>
    /// Runs the requested driver operation in this process and writes its outcome to the result file.
    /// <para>在本进程执行请求的驱动操作，并把结果写入结果文件。</para>
    /// </summary>
    /// <param name="args">The process arguments. <para>进程参数。</para></param>
    /// <returns>0 when the operation succeeded, 1 otherwise. <para>操作成功时为 0，否则为 1。</para></returns>
    public static int Run(string[] args) => OperatingSystem.IsWindows()
        ? RunWindows(args)
        : ReportUnsupported(FindValue(args, ResultSwitch));

    [SupportedOSPlatform("windows")]
    private static int RunWindows(string[] args)
    {
        var result = ExecuteSafely(args);
        WriteResult(FindValue(args, ResultSwitch), result);
        return result.Status == WinUsbDriverOperationStatus.Succeeded ? 0 : 1;
    }

    /// <summary>
    /// Runs the requested operation and converts any escaping exception into a failure result, so the
    /// helper always writes the outcome file the parent waits for instead of terminating without one.
    /// <para>执行请求的操作，并把逃逸的异常转换为失败结果，使助手始终写出父进程等待的结果文件，而不会在
    /// 没有结果的情况下终止。</para>
    /// </summary>
    /// <param name="args">The process arguments.<para>进程参数。</para></param>
    /// <returns>The operation result.<para>操作结果。</para></returns>
    [SupportedOSPlatform("windows")]
    private static WinUsbDriverOperationResult ExecuteSafely(string[] args)
    {
        try
        {
            return Execute(args);
        }
        catch (Exception ex)
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                $"The elevated driver operation failed: {ex.GetType().FullName}: {ex.Message}");
        }
    }

    private static int ReportUnsupported(string? resultPath)
    {
        WriteResultText(resultPath, WinUsbDriverOperationStatus.Failed,
            "WinUSB driver operations are only supported on Windows.");
        return 1;
    }

    [SupportedOSPlatform("windows")]
    private static WinUsbDriverOperationResult Execute(string[] args)
    {
        var installer = new WinUsbDriverInstaller();
        var values = SelectPositional(args);
        if (args[0] == TakeoverSwitch)
        {
            if (values.Count < 2)
            {
                return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                    "The elevated takeover requires an instance id and a hardware id.");
            }

            return installer.InstallTakeover(new WinUsbTakeoverRequest
            {
                InstanceId = values[0],
                HardwareId = values[1],
                DeviceName = values.Count > 2 ? values[2] : null
            });
        }

        if (args[0] == InstallSignatureSwitch)
        {
            return values.Count < 2
                ? new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                    "Pre-installing a signature requires a device description and at least one hardware id.")
                : installer.InstallInterfaceSignature(values[0], values[1..]);
        }

        if (args[0] == ReleaseSwitch)
        {
            return values.Count < 1
                ? new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                    "Ending the takeover requires a device instance id.")
                : installer.UninstallTakeover(values[0]);
        }

        return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
            "The elevated helper does not recognise the requested driver operation.");
    }

    private static List<string> SelectPositional(string[] args)
    {
        List<string> values = [];
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is ResultSwitch)
            {
                index++;
                continue;
            }

            values.Add(argument);
        }

        return values;
    }

    [SupportedOSPlatform("windows")]
    private static void WriteResult(string? resultPath, WinUsbDriverOperationResult result)
        => WriteResultText(resultPath, result.Status, result.Message);

    private static void WriteResultText(string? resultPath, WinUsbDriverOperationStatus status, string? message)
    {
        if (string.IsNullOrWhiteSpace(resultPath))
        {
            return;
        }

        try
        {
            File.WriteAllText(resultPath, $"{status}\n{message ?? string.Empty}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string? FindValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}