using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Drivers;
using UotanStudio.Paths;

namespace UotanStudio.Services.Devices;

/// <summary>The outcome of a driver-access pre-install that works without an attached device.
/// <para>无需设备接入即可完成的驱动访问预装结果。</para></summary>
public enum UsbSignatureInstallStatus
{
    /// <summary>The package or rule was staged successfully. <para>包或规则已成功暂存。</para></summary>
    Succeeded,

    /// <summary>The operation needs an administrator or elevation prompt. <para>操作需要管理员或提权确认。</para></summary>
    ElevationRequired,

    /// <summary>The operation failed; see the message. <para>操作失败；详见消息。</para></summary>
    Failed
}

/// <summary>The result of a signature pre-install: a status plus an optional message.
/// <para>签名预装结果：状态加可选消息。</para></summary>
/// <param name="Status">The outcome. <para>结果状态。</para></param>
/// <param name="Message">Optional detail. <para>可选细节。</para></param>
public sealed record UsbSignatureInstallResult(UsbSignatureInstallStatus Status, string? Message = null);

/// <summary>
/// Platform-neutral facade over the WinUSB driver installer used by the USB tree view. Every method is
/// safe to call on any platform: on non-Windows systems queries report an absent device and mutating
/// operations fail without touching the system.
/// <para>USB 树视图使用的 WinUSB 驱动安装器平台中立面。所有方法在任意平台都可安全调用：非 Windows
/// 系统上查询上报设备不在位，变更操作直接失败且不触碰系统。</para>
/// </summary>
public interface IUsbDriverConfigService
{
    /// <summary>
    /// Gets whether driver configuration is supported here: Windows with the takeover backend available, or
    /// Linux where the udev access configuration is provided. Elevation availability is checked when an action
    /// runs, so a missing launcher is reported as an operation failure rather than hiding the row action.
    /// <para>获取当前环境是否支持驱动配置：Windows 需驱动后端可用；Linux 提供 udev 访问配置。提权能力在实际操作
    /// 时检查，缺少启动器时按操作失败报告，而不是隐藏条目上的操作按钮。</para>
    /// </summary>
    /// <value><see langword="true"/> on a platform whose configuration backend is available.
    /// <para>平台配置后端可用时为 <see langword="true"/>。</para></value>
    bool IsSupported { get; }

    /// <summary>
    /// Gets whether the current process runs with an administrator token, which the takeover operations
    /// require.
    /// <para>获取当前进程是否持有管理员令牌；接管操作需要该令牌。</para>
    /// </summary>
    /// <value><see langword="true"/> when the process is elevated on Windows.
    /// <para>Windows 上进程已提权时为 <see langword="true"/>。</para></value>
    bool IsElevated { get; }

    /// <summary>
    /// Reads the current driver binding of one device instance without changing anything. The query
    /// never throws; a device that cannot be located reports <see cref="WinUsbDriverState.DevicePresent"/>
    /// as <see langword="false"/>.
    /// <para>读取一个设备实例当前的驱动绑定，不做任何变更。查询绝不抛出；定位不到的设备返回
    /// <see cref="WinUsbDriverState.DevicePresent"/> 为 <see langword="false"/>。</para>
    /// </summary>
    /// <param name="instanceId">The device instance id.<para>设备实例 ID。</para></param>
    /// <returns>The observed driver state; an absent-device state outside Windows.
    /// <para>观测到的驱动状态；非 Windows 下为设备不在位的状态。</para></returns>
    WinUsbDriverState QueryState(string instanceId);

    /// <summary>
    /// Takes over the device by installing a freshly generated self-signed WinUSB package that binds the
    /// in-box <c>WinUSB</c> service to it. The operation always runs in an elevated relaunch of the
    /// application — the UAC prompt appears only when the host is not elevated — because the install may
    /// fall back to the synchronous PnP install API, which is only allowed in the helper and would block
    /// the host process for a long time.
    /// <para>通过安装新生成的自签名 WinUSB 包接管设备，把系统内置 <c>WinUSB</c> 服务绑定到该设备。操作一律在
    /// 应用的提权重启中执行——仅宿主未提权时才出现 UAC 提示——因为安装可能回退到同步 PnP 安装 API，该 API 只
    /// 允许在助手进程中调用，否则会长时间阻塞宿主进程。</para>
    /// </summary>
    /// <param name="request">The takeover parameters.<para>接管参数。</para></param>
    /// <returns>The operation result; never throws and fails outside Windows.
    /// <para>操作结果；绝不抛出，非 Windows 下返回失败。</para></returns>
    WinUsbDriverOperationResult InstallTakeover(WinUsbTakeoverRequest request);

    /// <summary>
    /// Pre-installs driver access for a device interface before any device is attached. On Windows this
    /// stages a signed WinUSB package matching the interface's hardware ids in an elevated helper; on Linux
    /// it installs the shipped udev rule that covers every supported download port. Both paths make a
    /// short-lived boot/download port bind on its next appearance. Other platforms report a failure.
    /// <para>在设备尚未接入时为某设备接口预装驱动访问。Windows 上经提权助手暂存匹配该接口硬件 ID 的签名 WinUSB 包；
    /// Linux 上安装覆盖所有受支持下载端口的随包 udev 规则。两条路径都让短暂出现的启动/下载端口在下次出现时即可绑定。
    /// 其它平台返回失败。</para>
    /// </summary>
    /// <param name="deviceName">The description the staged package publishes. <para>暂存包发布的设备描述。</para></param>
    /// <param name="hardwareIds">The USB hardware ids to match; ignored on Linux. <para>要匹配的 USB 硬件 ID；Linux 上忽略。</para></param>
    /// <returns>The operation result; never throws. <para>操作结果；绝不抛出。</para></returns>
    UsbSignatureInstallResult InstallInterfaceSignature(string deviceName, IReadOnlyList<string> hardwareIds);

    /// <summary>
    /// Ends the takeover of a device: uninstalls the self-signed package from the devices using it, deletes
    /// the takeover certificate and lets the device fall back to a system driver. The operation always runs
    /// in an elevated relaunch of the application because the driver uninstall can block device enumeration.
    /// <para>结束设备接管：从使用该自签名包的设备上卸载它、删除接管证书，并让设备回退系统驱动。驱动卸载可能
    /// 长时间占用设备枚举，因此操作一律在应用的提权重启中执行。</para>
    /// </summary>
    /// <param name="instanceId">The device instance id.<para>设备实例 ID。</para></param>
    /// <returns>
    /// The operation result; never throws and fails outside Windows. A device that still runs the takeover
    /// driver reports <see cref="WinUsbDriverOperationStatus.RestartRequired"/>.
    /// <para>操作结果；绝不抛出，非 Windows 下返回失败。设备仍在运行接管驱动时返回
    /// <see cref="WinUsbDriverOperationStatus.RestartRequired"/>。</para>
    /// </returns>
    WinUsbDriverOperationResult UninstallTakeover(string instanceId);

    /// <summary>
    /// Reports whether the shipped udev rule is currently installed. The check is read-only, needs no
    /// elevation, and reports <see langword="false"/> outside Linux.
    /// <para>报告随包 udev 规则当前是否已安装。检查只读、无需提权，Linux 之外返回
    /// <see langword="false"/>。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the installed rule matches the shipped text.
    /// <para>已安装规则与随包文本一致时为 <see langword="true"/>。</para></returns>
    bool IsUdevRuleInstalled();

    /// <summary>
    /// Installs the shipped udev rule through an elevated child process, which writes the rule file and
    /// re-applies udev. Fails outside Linux.
    /// <para>通过提权子进程安装随包 udev 规则：写入规则文件并重新应用 udev。Linux 之外返回失败。</para>
    /// </summary>
    /// <returns>The operation result; never throws. <para>操作结果；绝不抛出。</para></returns>
    LinuxDeviceAccessResult InstallUdevRule();

    /// <summary>
    /// Removes the installed udev rule through an elevated child process and re-applies udev. Fails outside
    /// Linux.
    /// <para>通过提权子进程移除已安装的 udev 规则并重新应用 udev。Linux 之外返回失败。</para>
    /// </summary>
    /// <returns>The operation result; never throws. <para>操作结果；绝不抛出。</para></returns>
    LinuxDeviceAccessResult UninstallUdevRule();
}

/// <summary>
/// Default <see cref="IUsbDriverConfigService"/> implementation wrapping the single
/// <see cref="WinUsbDriverInstaller"/> instance. Windows-only members are attributed so the installer
/// is only reached through guarded paths, while the class itself stays constructible on every platform.
/// Taking over a device and ending that takeover both run through an elevated relaunch of the same
/// executable, because the install may fall back to the synchronous PnP install API and the uninstall can
/// block device enumeration.
/// <para><see cref="IUsbDriverConfigService"/> 的默认实现，内部唯一持有
/// <see cref="WinUsbDriverInstaller"/> 实例。Windows 专属成员带平台标注，安装器只经守卫路径触达，
/// 类本身在任何平台都可构造。接管安装与解除接管一律通过以管理员身份重启同一个可执行文件完成：安装可能回退到
/// 同步 PnP 安装 API，卸载可能阻塞设备枚举。</para>
/// </summary>
public sealed class UsbDriverConfigService : IUsbDriverConfigService
{
    private const int ErrorCancelled = 1223;

    /// <summary>The longest the host waits for the elevated helper before it terminates it.
    /// <para>宿主等待提权助手的最长时间，超时后终止该子进程。</para></summary>
    private static readonly TimeSpan ElevatedTimeout = TimeSpan.FromSeconds(180);

    private static WinUsbDriverInstaller? _installer;

    /// <summary>
    /// Gets the shared default service instance used when no implementation is injected.
    /// <para>获取未注入实现时使用的共享默认服务实例。</para>
    /// </summary>
    /// <value>The default service instance.<para>默认服务实例。</para></value>
    public static IUsbDriverConfigService Default { get; } = new UsbDriverConfigService();

    [SupportedOSPlatform("windows")]
    private static WinUsbDriverInstaller Installer => _installer ??= new WinUsbDriverInstaller();

    /// <summary>Whether driver configuration is supported here. <para>当前环境是否支持驱动配置。</para></summary>
    public bool IsSupported =>
        (OperatingSystem.IsWindows() && WinUsbDriverInstaller.IsSupported) ||
        OperatingSystem.IsLinux();

    /// <summary>Whether the process runs with an administrator token. <para>进程是否持有管理员令牌。</para></summary>
    public bool IsElevated => OperatingSystem.IsWindows() && WinUsbDriverInstaller.IsElevated;

    /// <inheritdoc cref="IUsbDriverConfigService.QueryState" />
    [SupportedOSPlatform("windows")]
    public WinUsbDriverState QueryState(string instanceId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new WinUsbDriverState { DevicePresent = false };
        }

        return Installer.QueryState(instanceId);
    }


    /// <inheritdoc cref="IUsbDriverConfigService.InstallTakeover" />
    [SupportedOSPlatform("windows")]
    public WinUsbDriverOperationResult InstallTakeover(WinUsbTakeoverRequest request)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed, "Windows only");
        }

        List<string> arguments =
        [
            UsbDriverElevatedCommand.TakeoverSwitch, request.InstanceId, request.HardwareId
        ];
        if (request.DeviceName is { Length: > 0 } deviceName)
        {
            arguments.Add(deviceName);
        }

        return RunElevated(arguments);
    }

    /// <inheritdoc cref="IUsbDriverConfigService.InstallInterfaceSignature" />
    public UsbSignatureInstallResult InstallInterfaceSignature(string deviceName,
        IReadOnlyList<string> hardwareIds)
    {
        if (OperatingSystem.IsWindows())
        {
            List<string> arguments = [UsbDriverElevatedCommand.InstallSignatureSwitch, deviceName];
            arguments.AddRange(hardwareIds);
            var result = RunElevated(arguments);
            var status = result.Status switch
            {
                WinUsbDriverOperationStatus.Succeeded => UsbSignatureInstallStatus.Succeeded,
                WinUsbDriverOperationStatus.ElevationRequired => UsbSignatureInstallStatus.ElevationRequired,
                _ => UsbSignatureInstallStatus.Failed
            };
            return new UsbSignatureInstallResult(status, result.Message);
        }

        if (OperatingSystem.IsLinux())
        {
            var result = InstallUdevRule();
            var status = result.Status switch
            {
                LinuxDeviceAccessStatus.Succeeded => UsbSignatureInstallStatus.Succeeded,
                LinuxDeviceAccessStatus.ElevationRequired => UsbSignatureInstallStatus.ElevationRequired,
                _ => UsbSignatureInstallStatus.Failed
            };
            return new UsbSignatureInstallResult(status, result.Message);
        }

        return new UsbSignatureInstallResult(UsbSignatureInstallStatus.Failed,
            "Pre-installing driver access is only supported on Windows and Linux.");
    }

    /// <inheritdoc cref="IUsbDriverConfigService.UninstallTakeover" />
    [SupportedOSPlatform("windows")]
    public WinUsbDriverOperationResult UninstallTakeover(string instanceId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed, "Windows only");
        }

        return RunElevated([UsbDriverElevatedCommand.ReleaseSwitch, instanceId]);
    }

    /// <inheritdoc cref="IUsbDriverConfigService.IsUdevRuleInstalled" />
    public bool IsUdevRuleInstalled() => LinuxUdevDeviceAccess.IsInstalled();

    /// <inheritdoc cref="IUsbDriverConfigService.InstallUdevRule" />
    public LinuxDeviceAccessResult InstallUdevRule()
        => OperatingSystem.IsLinux()
            ? LinuxUdevDeviceAccess.Install()
            : new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Failed, "Linux only");

    /// <inheritdoc cref="IUsbDriverConfigService.UninstallUdevRule" />
    public LinuxDeviceAccessResult UninstallUdevRule()
        => OperatingSystem.IsLinux()
            ? LinuxUdevDeviceAccess.Uninstall()
            : new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Failed, "Linux only");

    /// <summary>
    /// Relaunches the application with <c>runas</c>, waits for the elevated child to finish the driver
    /// operation, and returns the outcome the child reported through the result file. The wait is bounded by
    /// <see cref="ElevatedTimeout"/>, which covers a forced PnP install of a USB devnode: a helper that PnP
    /// leaves blocked past that bound is terminated, so a stuck device can never freeze the caller.
    /// <para>以 <c>runas</c> 重启应用，等待提权子进程完成驱动操作，并返回子进程经结果文件上报的结果。等待受
    /// <see cref="ElevatedTimeout"/> 限制，该上限覆盖 USB 设备节点的一次强制 PnP 安装：超过上限仍被 PnP
    /// 阻塞的助手会被终止，卡住的设备因此不会冻结调用方。</para>
    /// </summary>
    /// <param name="arguments">The helper arguments describing the operation.
    /// <para>描述该操作的助手参数。</para></param>
    /// <returns>
    /// The child's result; <see cref="WinUsbDriverOperationStatus.ElevationRequired"/> when the UAC prompt
    /// is cancelled or the host process cannot relaunch itself.
    /// <para>子进程的结果；UAC 提示被取消或宿主进程无法重启自身时为
    /// <see cref="WinUsbDriverOperationStatus.ElevationRequired"/>。</para>
    /// </returns>
    [SupportedOSPlatform("windows")]
    private static WinUsbDriverOperationResult RunElevated(IReadOnlyList<string> arguments)
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executablePath) ||
            string.Equals(Path.GetFileNameWithoutExtension(executablePath), "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.ElevationRequired,
                "The driver operation requires an administrator token and this host cannot relaunch itself; " +
                "start the application as administrator.");
        }

        var resultPath = Path.Combine(PathRoots.TempRoot, "UotanStudio.DriverInstall",
            Path.GetRandomFileName() + ".result");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(resultPath)!);
            var startInfo = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add(UsbDriverElevatedCommand.ResultSwitch);
            startInfo.ArgumentList.Add(resultPath);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                    "The elevated driver operation could not be started.");
            }

            if (!process.WaitForExit((int)ElevatedTimeout.TotalMilliseconds))
            {
                var killed = TryKillElevated(process);
                return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                    $"The elevated driver operation did not finish within {ElevatedTimeout.TotalSeconds:0} seconds " +
                    $"and was {(killed ? "terminated" : "left running because it could not be terminated")}; " +
                    "the device state may be incomplete.");
            }

            return ReadElevatedResult(resultPath, process.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.ElevationRequired,
                "The administrator prompt was cancelled; the driver operation did not run.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException
            or UnauthorizedAccessException)
        {
            return new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                $"The elevated driver operation could not be completed: {ex.Message}");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryKillElevated(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static WinUsbDriverOperationResult ReadElevatedResult(string resultPath, int exitCode)
    {
        try
        {
            if (File.Exists(resultPath))
            {
                var text = File.ReadAllText(resultPath);
                var separator = text.IndexOf('\n');
                var statusText = (separator < 0 ? text : text[..separator]).Trim();
                var message = separator < 0 ? null : text[(separator + 1)..].Trim();
                if (ParseStatus(statusText) is { } status)
                {
                    return new WinUsbDriverOperationResult(status,
                        string.IsNullOrEmpty(message) ? null : message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return exitCode == 0
            ? new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Succeeded,
                "The driver operation completed in the elevated process.")
            : new WinUsbDriverOperationResult(WinUsbDriverOperationStatus.Failed,
                $"The elevated driver operation exited with code {exitCode} without reporting a result.");
    }

    [SupportedOSPlatform("windows")]
    private static WinUsbDriverOperationStatus? ParseStatus(string statusText) => statusText switch
    {
        nameof(WinUsbDriverOperationStatus.Succeeded) => WinUsbDriverOperationStatus.Succeeded,
        nameof(WinUsbDriverOperationStatus.ElevationRequired) => WinUsbDriverOperationStatus.ElevationRequired,
        nameof(WinUsbDriverOperationStatus.DeviceNotFound) => WinUsbDriverOperationStatus.DeviceNotFound,
        nameof(WinUsbDriverOperationStatus.RestartRequired) => WinUsbDriverOperationStatus.RestartRequired,
        nameof(WinUsbDriverOperationStatus.Failed) => WinUsbDriverOperationStatus.Failed,
        _ => null
    };

    private static void TryDeleteResultFile(string resultPath)
    {
        try
        {
            if (File.Exists(resultPath))
            {
                File.Delete(resultPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}