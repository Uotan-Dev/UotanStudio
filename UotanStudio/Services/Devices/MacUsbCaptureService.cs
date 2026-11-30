using System.Diagnostics;

namespace UotanStudio.Services.Devices;

/// <summary>
/// Prototype bridge to the macOS deviceCapture helper. The helper runs as root through an osascript
/// administrator prompt and keeps the claimed USB device alive until the process ends.
/// <para>macOS deviceCapture 助手的原型桥接。助手经 osascript 管理员授权以 root 运行，并在进程结束前
/// 持续独占指定的 USB 设备。</para>
/// </summary>
internal sealed class MacUsbCaptureService
{
    private const string HelperFileName = "uotan-usbcapture";
    private const string OsascriptPath = "/usr/bin/osascript";

    private readonly Lock _gate = new();
    private Process? _active;

    /// <summary>The shared service instance.<para>共享服务实例。</para></summary>
    public static MacUsbCaptureService Default { get; } = new();

    /// <summary>The resolved helper path; an environment override wins for development builds.
    /// <para>解析出的助手路径；开发构建可由环境变量覆盖。</para></summary>
    public string HelperPath =>
        Environment.GetEnvironmentVariable("UOTAN_USB_CAPTURE_HELPER") is { Length: > 0 } overridePath
            ? overridePath
            : Path.Combine(AppContext.BaseDirectory, HelperFileName);

    /// <summary>Whether a macOS host can run the helper.<para>当前 macOS 主机能否运行该助手。</para></summary>
    public bool IsSupported => OperatingSystem.IsMacOS() &&
        File.Exists(OsascriptPath) && File.Exists(HelperPath);

    /// <summary>
    /// Claims one device by its IORegistry path. Only one device can be held at a time; the returned task
    /// completes when the helper reported success or failure.
    /// <para>按 IORegistry 路径独占一台设备。同一时间只能独占一台；任务在助手报告成功或失败时完成。</para>
    /// </summary>
    /// <param name="instanceId">The IORegistry service path.<para>IORegistry 服务路径。</para></param>
    /// <param name="cancellationToken">Cancels the wait for the authorization prompt.<para>取消等待授权提示。</para></param>
    /// <returns>Whether the capture succeeded and a short status message.
    /// <para>独占是否成功，以及简短状态文本。</para></returns>
    public async Task<(bool Ok, string Message)> CaptureAsync(string instanceId, CancellationToken cancellationToken)
    {
        if (!IsSupported)
        {
            return (false, "The macOS USB capture helper is not available.");
        }

        if (!IsValidServicePath(instanceId))
        {
            return (false, "The USB device path is not a valid IORegistry service path.");
        }

        if (HelperPath.Contains('\'', StringComparison.Ordinal))
        {
            return (false, "The helper path contains a quote and cannot be passed to the shell.");
        }

        lock (_gate)
        {
            if (_active is { HasExited: false })
            {
                return (false, "A device is already captured by this application.");
            }

            _active?.Dispose();
            _active = null;
        }

        var start = new ProcessStartInfo(OsascriptPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add(BuildScript(HelperPath, instanceId));

        var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start())
            {
                return (false, "Could not start the macOS authorization prompt.");
            }

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            if (process.ExitCode == 0 && output.TrimStart().StartsWith("OK", StringComparison.Ordinal))
            {
                lock (_gate)
                {
                    _active = process;
                }

                return (true, output.Trim());
            }

            process.Dispose();
            var detail = output.Trim().Length > 0 ? output.Trim() : error.Trim();
            return (false, detail.Length > 0 ? detail : "The device could not be captured.");
        }
        catch (OperationCanceledException)
        {
            TryTerminate(process);
            throw;
        }
        catch (Exception ex)
        {
            TryTerminate(process);
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Ends the helper so the captured device is released when the application shuts down.
    /// <para>结束助手，使应用退出时释放独占的设备。</para>
    /// </summary>
    public void Release()
    {
        Process? process;
        lock (_gate)
        {
            process = _active;
            _active = null;
        }

        TryTerminate(process);
    }

    private static string BuildScript(string helperPath, string servicePath)
    {
        var command = "'" + helperPath + "' '" + servicePath + "'";
        var escaped = command.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return "do shell script \"" + escaped + "\" with administrator privileges";
    }

    private static bool IsValidServicePath(string path)
    {
        if (path.Length is 0 or > 1024 || !path.StartsWith("IOService:/", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var character in path)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('@' or '_' or '/' or ':' or '.' or '-' or '\"' or ' '))
            {
                return false;
            }
        }

        return true;
    }

    private static void TryTerminate(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "UsbTree", $"macOS capture helper release failed: {ex.Message}");
        }
        finally
        {
            process.Dispose();
        }
    }
}