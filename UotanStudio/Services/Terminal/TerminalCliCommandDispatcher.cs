using System.Globalization;
using System.Text;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Paths;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Terminal;

/// <summary>
/// Device execution seam consumed by <see cref="TerminalCliCommandDispatcher"/> so command parsing
/// and routing can be unit-tested without real USB or debug-bridge hardware.
/// <para><see cref="TerminalCliCommandDispatcher"/> 消费的设备执行接缝，使命令解析与路由可在无真实
/// USB 或调试桥硬件的情况下进行单元测试。</para>
/// </summary>
internal interface ITerminalDeviceGateway
{
    IReadOnlyList<DetectedDevice> ScanDevices();

    Task<(string Stdout, string Stderr, int ExitCode)> RunAdbShellCommandAsync(
        DetectedDevice device, string command, CancellationToken cancellationToken);

    Task RunInteractiveShellAsync(
        DetectedDevice device, Stream input, Stream output, CancellationToken cancellationToken);

    Task PushAdbFileAsync(
        DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken);

    Task PullAdbFileAsync(
        DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken);

    Task ClearAdbLogcatAsync(DetectedDevice device, CancellationToken cancellationToken);

    Task<bool> RebootAsync(DetectedDevice device, string mode, CancellationToken cancellationToken);

    Task ConnectNetworkDeviceAsync(
        DeviceProtocolKind protocol, string address, CancellationToken cancellationToken);

    Task DisconnectAdbAsync(DetectedDevice device, CancellationToken cancellationToken);

    Task<string> PairAdbWithCodeAsync(string address, string code, CancellationToken cancellationToken);

    Task StopAdbServerAsync(CancellationToken cancellationToken);

    Task<string> GetFastbootVariableAsync(
        DetectedDevice device, string name, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> GetAllFastbootVariablesAsync(
        DetectedDevice device, CancellationToken cancellationToken);

    Task<FastbootResponse> FlashFastbootPartitionAsync(
        DetectedDevice device, string partition, string imagePath, CancellationToken cancellationToken);

    Task<FastbootResponse> EraseFastbootPartitionAsync(
        DetectedDevice device, string partition, CancellationToken cancellationToken);

    Task<FastbootResponse> BootFastbootImageAsync(
        DetectedDevice device, string imagePath, CancellationToken cancellationToken);

    Task<FastbootResponse> RunFastbootCommandAsync(
        DetectedDevice device, Func<FastbootSession, FastbootResponse> operation, CancellationToken cancellationToken);

    Task<string> RunHdcShellAsync(DetectedDevice device, string command, CancellationToken cancellationToken);

    Task<string> HdcSendFileAsync(
        DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken);

    Task<string> HdcReceiveFileAsync(
        DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken);

    Task<string> HdcInstallAsync(DetectedDevice device, string localPath, CancellationToken cancellationToken);

    Task<string> HdcUninstallAsync(DetectedDevice device, string bundle, CancellationToken cancellationToken);

    Task<string> HdcDisconnectAsync(DetectedDevice device, CancellationToken cancellationToken);

    Task StopHdcServerAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Production gateway forwarding intercepted terminal commands to <see cref="DeviceMonitorService"/>
/// and the native <c>UotanStudio.Comm</c> stack.
/// <para>生产环境网关：把拦截到的终端命令转发至 <see cref="DeviceMonitorService"/> 与原生
/// <c>UotanStudio.Comm</c> 通信栈。</para>
/// </summary>
internal sealed class HostTerminalDeviceGateway(DeviceMonitorService monitor) : ITerminalDeviceGateway
{
    private const int AdbShellTimeoutMilliseconds = 120_000;

    public IReadOnlyList<DetectedDevice> ScanDevices() => monitor.Scan();

    public Task<(string Stdout, string Stderr, int ExitCode)> RunAdbShellCommandAsync(
        DetectedDevice device, string command, CancellationToken cancellationToken)
        => monitor.RunAdbAsync(device, async session =>
        {
            var result = await AdbFileOperations.RunShellAsync(
                session, command, AdbShellTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            var stdout = result.Stdout.Length > 0 ? Encoding.UTF8.GetString(result.Stdout) : string.Empty;
            var stderr = result.Stderr.Length > 0 ? Encoding.UTF8.GetString(result.Stderr) : string.Empty;
            return (stdout, stderr, result.ExitCode);
        }, cancellationToken);

    public Task RunInteractiveShellAsync(
        DetectedDevice device, Stream input, Stream output, CancellationToken cancellationToken)
        => monitor.RunInteractiveShellAsync(device, input, output, cancellationToken);

    public Task PushAdbFileAsync(
        DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        => monitor.PushAdbFileAsync(device, localPath, remotePath, cancellationToken);

    public Task PullAdbFileAsync(
        DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
        => monitor.PullAdbFileAsync(device, remotePath, localPath, cancellationToken);

    public Task ClearAdbLogcatAsync(DetectedDevice device, CancellationToken cancellationToken)
        => monitor.ClearLogcatBuffersAsync(device, cancellationToken);

    public Task<bool> RebootAsync(DetectedDevice device, string mode, CancellationToken cancellationToken)
        => monitor.RebootAsync(device, mode, cancellationToken);

    public Task ConnectNetworkDeviceAsync(
        DeviceProtocolKind protocol, string address, CancellationToken cancellationToken)
        => monitor.ConnectNetworkDeviceAsync(protocol, address, cancellationToken);

    public Task DisconnectAdbAsync(DetectedDevice device, CancellationToken cancellationToken)
        => monitor.DisconnectAdbAsync(device, cancellationToken);

    public async Task<string> PairAdbWithCodeAsync(
        string address, string code, CancellationToken cancellationToken)
    {
        var outcome = await monitor.PairWithCodeAsync(
            address, code, progress: null, cancellationToken: cancellationToken).ConfigureAwait(false);
        return $"Successfully paired to {outcome.Address} ({outcome.Route}).";
    }

    public Task StopAdbServerAsync(CancellationToken cancellationToken)
        => monitor.StopAdbServerAsync(cancellationToken);

    public Task<string> GetFastbootVariableAsync(
        DetectedDevice device, string name, CancellationToken cancellationToken)
        => Task.Run(() => monitor.RunFastboot(device, session => session.GetVariable(name, useCache: false), cancellationToken),
            cancellationToken);

    public Task<IReadOnlyDictionary<string, string>> GetAllFastbootVariablesAsync(
        DetectedDevice device, CancellationToken cancellationToken)
        => Task.Run<IReadOnlyDictionary<string, string>>(
            () => monitor.RunFastboot(device, session => session.GetAllVariables(), cancellationToken),
            cancellationToken);

    public Task<FastbootResponse> FlashFastbootPartitionAsync(
        DetectedDevice device, string partition, string imagePath, CancellationToken cancellationToken)
        => Task.Run(() => monitor.RunFastboot(device, session =>
        {
            using var stream = File.OpenRead(imagePath);
            return session.FlashPartition(partition, stream, stream.Length, cancellationToken: cancellationToken);
        }, cancellationToken), cancellationToken);

    public Task<FastbootResponse> EraseFastbootPartitionAsync(
        DetectedDevice device, string partition, CancellationToken cancellationToken)
        => Task.Run(() => monitor.RunFastboot(device, session => session.ErasePartition(partition), cancellationToken),
            cancellationToken);

    public Task<FastbootResponse> BootFastbootImageAsync(
        DetectedDevice device, string imagePath, CancellationToken cancellationToken)
        => Task.Run(() => monitor.RunFastboot(device,
            session => session.BootFromFile(imagePath, cancellationToken: cancellationToken), cancellationToken),
            cancellationToken);

    public Task<FastbootResponse> RunFastbootCommandAsync(
        DetectedDevice device, Func<FastbootSession, FastbootResponse> operation, CancellationToken cancellationToken)
        => Task.Run(() => monitor.RunFastboot(device, operation, cancellationToken), cancellationToken);

    public Task<string> RunHdcShellAsync(
        DetectedDevice device, string command, CancellationToken cancellationToken)
        => monitor.HdcShellAsync(device, command, cancellationToken);

    public Task<string> HdcSendFileAsync(
        DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        => monitor.HdcSendFileAsync(device, localPath, remotePath, cancellationToken);

    public Task<string> HdcReceiveFileAsync(
        DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
        => monitor.HdcReceiveFileAsync(device, remotePath, localPath, cancellationToken);

    public Task<string> HdcInstallAsync(
        DetectedDevice device, string localPath, CancellationToken cancellationToken)
        => monitor.HdcInstallAsync(device, localPath, cancellationToken);

    public Task<string> HdcUninstallAsync(
        DetectedDevice device, string bundle, CancellationToken cancellationToken)
        => monitor.HdcUninstallAsync(device, bundle, cancellationToken);

    public Task<string> HdcDisconnectAsync(DetectedDevice device, CancellationToken cancellationToken)
        => monitor.HdcDisconnectAsync(device, cancellationToken);

    public Task StopHdcServerAsync(CancellationToken cancellationToken)
        => monitor.StopHdcServerAsync(cancellationToken);
}

/// <summary>
/// Parses intercepted <c>adb</c>, <c>fastboot</c>, and <c>hdc</c> command lines and dispatches them
/// to <see cref="ITerminalDeviceGateway"/>.
/// <para>解析被拦截的 <c>adb</c>、<c>fastboot</c> 与 <c>hdc</c> 命令行并分发至
/// <see cref="ITerminalDeviceGateway"/>。</para>
/// </summary>
internal static class TerminalCliCommandDispatcher
{
    internal static Task<int> ExecuteAsync(
        ITerminalDeviceGateway gateway,
        TerminalCliInvocation invocation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(invocation);

        return invocation.Tool.ToLowerInvariant() switch
        {
            "adb" => ExecuteAdbAsync(gateway, invocation, cancellationToken),
            "fastboot" => ExecuteFastbootAsync(gateway, invocation, cancellationToken),
            "hdc" => ExecuteHdcAsync(gateway, invocation, cancellationToken),
            _ => UnknownToolAsync(invocation, cancellationToken),
        };
    }

    private static async Task<int> UnknownToolAsync(TerminalCliInvocation invocation, CancellationToken ct)
    {
        await invocation.WriteStderrLineAsync(
            $"Unsupported UotanStudio terminal bridge tool '{invocation.Tool}'.", ct).ConfigureAwait(false);
        return 1;
    }

    private static async Task<int> ExecuteAdbAsync(
        ITerminalDeviceGateway gateway, TerminalCliInvocation invocation, CancellationToken ct)
    {
        var args = invocation.Arguments;
        string? serial = null;
        DeviceTransportKind? transportFilter = null;
        var index = 0;

        while (index < args.Count)
        {
            var arg = args[index];
            if (arg == "-s")
            {
                if (index + 1 >= args.Count)
                {
                    await invocation.WriteStderrLineAsync("adb: option '-s' requires a serial argument.", ct)
                        .ConfigureAwait(false);
                    return 1;
                }

                serial = args[index + 1];
                index += 2;
            }
            else if (arg == "-d")
            {
                transportFilter = DeviceTransportKind.Usb;
                index++;
            }
            else if (arg == "-e")
            {
                transportFilter = DeviceTransportKind.Tcp;
                index++;
            }
            else if (arg is "version" or "--version")
            {
                await invocation.WriteStdoutLineAsync(
                    "Android Debug Bridge (UotanStudio Native Comm Bridge)", ct).ConfigureAwait(false);
                return 0;
            }
            else if (arg is "help" or "--help" or "-h")
            {
                await WriteAdbHelpAsync(invocation, ct).ConfigureAwait(false);
                return 0;
            }
            else
            {
                break;
            }
        }

        if (index >= args.Count)
        {
            await WriteAdbHelpAsync(invocation, ct).ConfigureAwait(false);
            return 0;
        }

        var subcommand = args[index];
        var rest = SliceArgs(args, index + 1);

        switch (subcommand)
        {
            case "devices":
                {
                    var longFormat = rest.Contains("-l");
                    var devices = gateway.ScanDevices()
                        .Where(d => d.Protocol == DeviceProtocolKind.Adb)
                        .ToArray();
                    await invocation.WriteStdoutLineAsync("List of devices attached", ct).ConfigureAwait(false);
                    foreach (var device in devices)
                    {
                        var state = string.IsNullOrWhiteSpace(device.State) ? "device" : device.State;
                        var line = longFormat
                            ? $"{device.Serial,-22} {state} transport:{device.Transport.ToString().ToLowerInvariant()} key:{device.Key}"
                            : $"{device.Serial}\t{state}";
                        await invocation.WriteStdoutLineAsync(line, ct).ConfigureAwait(false);
                    }

                    return 0;
                }

            case "connect":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("adb connect: usage: adb connect <host[:port]>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    await gateway.ConnectNetworkDeviceAsync(DeviceProtocolKind.Adb, rest[0], ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync($"connected to {rest[0]}", ct).ConfigureAwait(false);
                    return 0;
                }

            case "pair":
                {
                    if (rest.Count < 2)
                    {
                        await invocation.WriteStderrLineAsync("adb pair: usage: adb pair <host:port> <code>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var message = await gateway.PairAdbWithCodeAsync(rest[0], rest[1], ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync(message, ct).ConfigureAwait(false);
                    return 0;
                }

            case "disconnect":
                {
                    var targets = gateway.ScanDevices()
                        .Where(d => d.Protocol == DeviceProtocolKind.Adb && d.Transport == DeviceTransportKind.Tcp)
                        .Where(d => rest.Count == 0
                            || string.Equals(d.Serial, rest[0], StringComparison.OrdinalIgnoreCase)
                            || string.Equals(d.NetworkAlias, rest[0], StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    if (targets.Length == 0)
                    {
                        await invocation.WriteStdoutLineAsync("disconnected everything", ct).ConfigureAwait(false);
                        return 0;
                    }

                    foreach (var target in targets)
                    {
                        await gateway.DisconnectAdbAsync(target, ct).ConfigureAwait(false);
                        await invocation.WriteStdoutLineAsync($"disconnected {target.Serial}", ct).ConfigureAwait(false);
                    }

                    return 0;
                }

            case "kill-server":
                {
                    await gateway.StopAdbServerAsync(ct).ConfigureAwait(false);
                    return 0;
                }

            case "start-server":
                {
                    await invocation.WriteStdoutLineAsync(
                        "UotanStudio uses native direct/routed ADB transport; no external daemon started.", ct)
                        .ConfigureAwait(false);
                    return 0;
                }

            case "get-state":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    await invocation.WriteStdoutLineAsync(
                        string.IsNullOrWhiteSpace(device.State) ? "device" : device.State, ct).ConfigureAwait(false);
                    return 0;
                }

            case "get-serialno":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    await invocation.WriteStdoutLineAsync(device.Serial, ct).ConfigureAwait(false);
                    return 0;
                }

            case "shell":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    if (rest.Count == 0)
                    {
                        await gateway.RunInteractiveShellAsync(device, invocation.StandardInput, invocation.StandardOutput, ct)
                            .ConfigureAwait(false);
                        return 0;
                    }

                    var command = string.Join(' ', rest);
                    var (stdout, stderr, exitCode) = await gateway.RunAdbShellCommandAsync(device, command, ct)
                        .ConfigureAwait(false);
                    await invocation.WriteStdoutAsync(stdout, ct).ConfigureAwait(false);
                    await invocation.WriteStderrAsync(stderr, ct).ConfigureAwait(false);
                    return exitCode;
                }

            case "push":
                {
                    if (rest.Count < 2)
                    {
                        await invocation.WriteStderrLineAsync("adb push: usage: adb push <local> <remote>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    var localPath = ResolveLocalPath(invocation.WorkingDirectory, rest[0]);
                    var remotePath = rest[1];
                    await gateway.PushAdbFileAsync(device, localPath, remotePath, ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync($"{localPath}: 1 file pushed to {remotePath}.", ct)
                        .ConfigureAwait(false);
                    return 0;
                }

            case "pull":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("adb pull: usage: adb pull <remote> [local]", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    var remotePath = rest[0];
                    var defaultName = remotePath.TrimEnd('/').Split('/').LastOrDefault();
                    var localArg = rest.Count >= 2 ? rest[1] : (string.IsNullOrWhiteSpace(defaultName) ? "pulled.bin" : defaultName);
                    var localPath = ResolveLocalPath(invocation.WorkingDirectory, localArg);
                    if (Directory.Exists(localPath) && !string.IsNullOrWhiteSpace(defaultName))
                    {
                        localPath = Path.Combine(localPath, defaultName);
                    }

                    await gateway.PullAdbFileAsync(device, remotePath, localPath, ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync($"{remotePath}: 1 file pulled to {localPath}.", ct)
                        .ConfigureAwait(false);
                    return 0;
                }

            case "reboot":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    var mode = rest.Count > 0 ? rest[0] : "system";
                    var ok = await gateway.RebootAsync(device, mode, ct).ConfigureAwait(false);
                    if (!ok)
                    {
                        await invocation.WriteStderrLineAsync($"adb reboot: failed to reboot to '{mode}'.", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    return 0;
                }

            case "install":
                {
                    var flags = new List<string>();
                    string? apkArg = null;
                    foreach (var item in rest)
                    {
                        if (item.StartsWith('-'))
                        {
                            flags.Add(item);
                        }
                        else
                        {
                            apkArg = item;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(apkArg))
                    {
                        await invocation.WriteStderrLineAsync(
                            "adb install: usage: adb install [-r] [-d] [-g] [-t] <apk|xapk|apks|apkm|aab>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var extension = Path.GetExtension(apkArg);
                    var isAab = extension.Equals(".aab", StringComparison.OrdinalIgnoreCase);
                    var claimsPackageSet = extension.Equals(".xapk", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".apks", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".apkm", StringComparison.OrdinalIgnoreCase);
                    if (isAab || claimsPackageSet)
                    {
                        var packagePath = ResolveLocalPath(invocation.WorkingDirectory, apkArg);
                        var packageKind = AndroidPackageParser.DetectKind(packagePath);
                        if (isAab)
                        {
                            if (packageKind != AndroidPackageKind.Aab)
                            {
                                await invocation.WriteStderrLineAsync(
                                    $"adb install: '{apkArg}' is not a valid Android App Bundle (AAB).", ct)
                                    .ConfigureAwait(false);
                                return 1;
                            }
                        }
                        else if (packageKind is not (AndroidPackageKind.Xapk or AndroidPackageKind.Apks or AndroidPackageKind.Aab))
                        {
                            await invocation.WriteStderrLineAsync(
                                $"adb install: '{apkArg}' is not a valid XAPK/APKS/APKM package.", ct).ConfigureAwait(false);
                            return 1;
                        }

                        return await InstallPackageSetAsync(
                            gateway, invocation, serial, transportFilter, packagePath, flags, ct).ConfigureAwait(false);
                    }

                    var localPath = ResolveLocalPath(invocation.WorkingDirectory, apkArg);
                    var localKind = AndroidPackageParser.DetectKind(localPath);
                    if (localKind is AndroidPackageKind.Aab or AndroidPackageKind.Xapk or AndroidPackageKind.Apks)
                    {
                        return await InstallPackageSetAsync(
                            gateway, invocation, serial, transportFilter, localPath, flags, ct).ConfigureAwait(false);
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    var remoteTemp = $"/data/local/tmp/uotan_{Guid.NewGuid():N}.apk";
                    await gateway.PushAdbFileAsync(device, localPath, remoteTemp, ct).ConfigureAwait(false);
                    try
                    {
                        var pmArgs = flags.Count > 0 ? string.Join(' ', flags) + " " : string.Empty;
                        var (stdout, stderr, exitCode) = await gateway.RunAdbShellCommandAsync(
                            device, $"pm install {pmArgs}'{remoteTemp}'", ct).ConfigureAwait(false);
                        await invocation.WriteStdoutAsync(stdout, ct).ConfigureAwait(false);
                        await invocation.WriteStderrAsync(stderr, ct).ConfigureAwait(false);
                        return exitCode;
                    }
                    finally
                    {
                        try
                        {
                            await gateway.RunAdbShellCommandAsync(device, $"rm -f '{remoteTemp}'", CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }

            case "uninstall":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("adb uninstall: usage: adb uninstall [-k] <package>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    var (stdout, stderr, exitCode) = await gateway.RunAdbShellCommandAsync(
                        device, "pm uninstall " + string.Join(' ', rest), ct).ConfigureAwait(false);
                    await invocation.WriteStdoutAsync(stdout, ct).ConfigureAwait(false);
                    await invocation.WriteStderrAsync(stderr, ct).ConfigureAwait(false);
                    return exitCode;
                }

            case "logcat":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
                    if (rest.Count == 1 && rest[0] == "-c")
                    {
                        await gateway.ClearAdbLogcatAsync(device, ct).ConfigureAwait(false);
                        return 0;
                    }

                    var logcatCmd = rest.Count > 0 ? "logcat " + string.Join(' ', rest) : "logcat -d";
                    var (stdout, stderr, exitCode) = await gateway.RunAdbShellCommandAsync(device, logcatCmd, ct)
                        .ConfigureAwait(false);
                    await invocation.WriteStdoutAsync(stdout, ct).ConfigureAwait(false);
                    await invocation.WriteStderrAsync(stderr, ct).ConfigureAwait(false);
                    return exitCode;
                }

            default:
                {
                    await invocation.WriteStderrLineAsync(
                        $"adb: subcommand '{subcommand}' is not supported by UotanStudio native bridge. Run 'adb help' to see supported commands.",
                        ct).ConfigureAwait(false);
                    return 1;
                }
        }
    }

    private static async Task<int> InstallPackageSetAsync(
        ITerminalDeviceGateway gateway,
        TerminalCliInvocation invocation,
        string? serial,
        DeviceTransportKind? transportFilter,
        string packagePath,
        IReadOnlyList<string> flags,
        CancellationToken ct)
    {
        var stagingDirectory = Path.Combine(PathRoots.TempRoot, "uotan-adb-install-" + Guid.NewGuid().ToString("N"));
        var remotePaths = new List<string>();
        var remoteArguments = new List<string>();
        DetectedDevice? device = null;
        try
        {
            device = ResolveTarget(gateway, DeviceProtocolKind.Adb, serial, transportFilter);
            var profile = await QueryDeviceProfileAsync(gateway, device, ct).ConfigureAwait(false);
            var effectiveProfile = ReferenceEquals(profile, AndroidDeviceProfile.Unknown) ? null : profile;
            IReadOnlyList<string> apks;
            try
            {
                apks = await AndroidPackageInstaller.ExtractInstallableApksAsync(
                    packagePath, stagingDirectory, effectiveProfile, null, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException
                or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                await invocation.WriteStderrLineAsync(
                    $"adb install: '{packagePath}' is not a valid Android package set: {exception.Message}", ct)
                    .ConfigureAwait(false);
                return 1;
            }

            if (apks.Count == 0)
            {
                await invocation.WriteStderrLineAsync(
                    $"adb install: '{packagePath}' contains no installable APK.", ct).ConfigureAwait(false);
                return 1;
            }

            var remoteToken = Guid.NewGuid().ToString("N");
            for (var index = 0; index < apks.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                var remotePath = $"/data/local/tmp/uotan_{remoteToken}_{index}.apk";
                remotePaths.Add(remotePath);
                remoteArguments.Add($"'{remotePath}'");
                await gateway.PushAdbFileAsync(device, apks[index], remotePath, ct).ConfigureAwait(false);
            }

            var pmArgs = flags.Count > 0 ? string.Join(' ', flags) + " " : string.Empty;
            var (stdout, stderr, exitCode) = await gateway.RunAdbShellCommandAsync(
                device, $"pm install-multiple {pmArgs}{string.Join(' ', remoteArguments)}", ct).ConfigureAwait(false);
            await invocation.WriteStdoutAsync(stdout, ct).ConfigureAwait(false);
            await invocation.WriteStderrAsync(stderr, ct).ConfigureAwait(false);
            return exitCode;
        }
        finally
        {
            if (device is not null && remotePaths.Count > 0)
            {
                try
                {
                    await gateway.RunAdbShellCommandAsync(
                        device, $"rm -f {string.Join(' ', remoteArguments)}", CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
            }

            TryDeleteDirectory(stagingDirectory);
        }
    }

    private static async Task<AndroidDeviceProfile> QueryDeviceProfileAsync(
        ITerminalDeviceGateway gateway,
        DetectedDevice device,
        CancellationToken ct)
    {
        try
        {
            var (stdout, _, exitCode) = await gateway.RunAdbShellCommandAsync(
                device, AndroidDeviceProfile.GetpropProbeCommand, ct).ConfigureAwait(false);
            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return AndroidDeviceProfile.Unknown;
            }

            return AndroidDeviceProfile.ParseGetpropOutput(stdout);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return AndroidDeviceProfile.Unknown;
        }
    }

    private static async Task<int> ExecuteFastbootAsync(
        ITerminalDeviceGateway gateway, TerminalCliInvocation invocation, CancellationToken ct)
    {
        var args = invocation.Arguments;
        string? serial = null;
        var index = 0;

        while (index < args.Count)
        {
            var arg = args[index];
            if (arg == "-s")
            {
                if (index + 1 >= args.Count)
                {
                    await invocation.WriteStderrLineAsync("fastboot: option '-s' requires a serial argument.", ct)
                        .ConfigureAwait(false);
                    return 1;
                }

                serial = args[index + 1];
                index += 2;
            }
            else if (arg is "--version" or "version")
            {
                await invocation.WriteStdoutLineAsync(
                    "fastboot (UotanStudio Native Comm Bridge)", ct).ConfigureAwait(false);
                return 0;
            }
            else if (arg is "--help" or "-h" or "help")
            {
                await WriteFastbootHelpAsync(invocation, ct).ConfigureAwait(false);
                return 0;
            }
            else
            {
                break;
            }
        }

        if (index >= args.Count)
        {
            await WriteFastbootHelpAsync(invocation, ct).ConfigureAwait(false);
            return 0;
        }

        var subcommand = args[index];
        var rest = SliceArgs(args, index + 1);

        switch (subcommand)
        {
            case "devices":
                {
                    var longFormat = rest.Contains("-l");
                    var devices = gateway.ScanDevices()
                        .Where(d => d.Protocol == DeviceProtocolKind.Fastboot)
                        .ToArray();
                    foreach (var device in devices)
                    {
                        var state = string.IsNullOrWhiteSpace(device.State) ? "fastboot" : device.State;
                        var line = longFormat
                            ? $"{device.Serial,-22} {state} transport:{device.Transport.ToString().ToLowerInvariant()} key:{device.Key}"
                            : $"{device.Serial}\t{state}";
                        await invocation.WriteStdoutLineAsync(line, ct).ConfigureAwait(false);
                    }

                    return 0;
                }

            case "getvar":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot getvar: usage: fastboot getvar <name|all>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    if (string.Equals(rest[0], "all", StringComparison.OrdinalIgnoreCase))
                    {
                        var vars = await gateway.GetAllFastbootVariablesAsync(device, ct).ConfigureAwait(false);
                        foreach (var pair in vars)
                        {
                            await invocation.WriteStdoutLineAsync($"(bootloader) {pair.Key}:{pair.Value}", ct)
                                .ConfigureAwait(false);
                        }

                        return 0;
                    }

                    var value = await gateway.GetFastbootVariableAsync(device, rest[0], ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync($"{rest[0]}: {value}", ct).ConfigureAwait(false);
                    return 0;
                }

            case "flash":
                {
                    if (rest.Count < 2)
                    {
                        await invocation.WriteStderrLineAsync("fastboot flash: usage: fastboot flash <partition> <file>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var imagePath = ResolveLocalPath(invocation.WorkingDirectory, rest[1]);
                    var response = await gateway.FlashFastbootPartitionAsync(device, rest[0], imagePath, ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "erase":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot erase: usage: fastboot erase <partition>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.EraseFastbootPartitionAsync(device, rest[0], ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "boot":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot boot: usage: fastboot boot <image>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var imagePath = ResolveLocalPath(invocation.WorkingDirectory, rest[0]);
                    var response = await gateway.BootFastbootImageAsync(device, imagePath, ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "reboot":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var target = rest.Count > 0 ? rest[0] : null;
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.Reboot(target), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "reboot-bootloader":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.Reboot("bootloader"), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "continue":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.ContinueBoot(), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "set_active":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot set_active: usage: fastboot set_active <a|b>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.SetActiveSlot(rest[0]), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "oem":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot oem: usage: fastboot oem <command...>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var command = string.Join(' ', rest);
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.OemCommand(command), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "flashing":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("fastboot flashing: usage: fastboot flashing <subcommand>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var sub = string.Join(' ', rest);
                    var response = await gateway.RunFastbootCommandAsync(device, session => session.FlashingCommand(sub), ct)
                        .ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "create-logical-partition":
                {
                    if (rest.Count < 2 || !long.TryParse(rest[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                    {
                        await invocation.WriteStderrLineAsync(
                            "fastboot create-logical-partition: usage: fastboot create-logical-partition <name> <size>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(
                        device, session => session.CreateLogicalPartition(rest[0], size), ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "delete-logical-partition":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync(
                            "fastboot delete-logical-partition: usage: fastboot delete-logical-partition <name>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(
                        device, session => session.DeleteLogicalPartition(rest[0]), ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "resize-logical-partition":
                {
                    if (rest.Count < 2 || !long.TryParse(rest[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                    {
                        await invocation.WriteStderrLineAsync(
                            "fastboot resize-logical-partition: usage: fastboot resize-logical-partition <name> <size>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(
                        device, session => session.ResizeLogicalPartition(rest[0], size), ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            case "snapshot-update":
                {
                    var action = rest.Count > 0 ? rest[0] : "cancel";
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Fastboot, serial, null);
                    var response = await gateway.RunFastbootCommandAsync(
                        device, session => session.SnapshotUpdate(action), ct).ConfigureAwait(false);
                    return await WriteFastbootResponseAsync(invocation, response, ct).ConfigureAwait(false);
                }

            default:
                {
                    await invocation.WriteStderrLineAsync(
                        $"fastboot: subcommand '{subcommand}' is not supported by UotanStudio native bridge. Run 'fastboot help' to see supported commands.",
                        ct).ConfigureAwait(false);
                    return 1;
                }
        }
    }

    private static async Task<int> ExecuteHdcAsync(
        ITerminalDeviceGateway gateway, TerminalCliInvocation invocation, CancellationToken ct)
    {
        var args = invocation.Arguments;
        string? targetKey = null;
        var index = 0;

        while (index < args.Count)
        {
            var arg = args[index];
            if (arg == "-t")
            {
                if (index + 1 >= args.Count)
                {
                    await invocation.WriteStderrLineAsync("hdc: option '-t' requires a connect key argument.", ct)
                        .ConfigureAwait(false);
                    return 1;
                }

                targetKey = args[index + 1];
                index += 2;
            }
            else if (arg is "-v" or "version")
            {
                await invocation.WriteStdoutLineAsync(
                    "HarmonyOS Device Connector (UotanStudio Native Comm Bridge)", ct).ConfigureAwait(false);
                return 0;
            }
            else if (arg is "-h" or "help" or "--help")
            {
                await WriteHdcHelpAsync(invocation, ct).ConfigureAwait(false);
                return 0;
            }
            else
            {
                break;
            }
        }

        if (index >= args.Count)
        {
            await WriteHdcHelpAsync(invocation, ct).ConfigureAwait(false);
            return 0;
        }

        var subcommand = args[index];
        var rest = SliceArgs(args, index + 1);

        switch (subcommand)
        {
            case "list" when rest.Count >= 1 && string.Equals(rest[0], "targets", StringComparison.OrdinalIgnoreCase):
                {
                    var verbose = rest.Contains("-v");
                    var devices = gateway.ScanDevices()
                        .Where(d => d.Protocol == DeviceProtocolKind.Hdc)
                        .ToArray();
                    if (devices.Length == 0)
                    {
                        await invocation.WriteStdoutLineAsync("[Empty]", ct).ConfigureAwait(false);
                        return 0;
                    }

                    foreach (var device in devices)
                    {
                        var state = string.IsNullOrWhiteSpace(device.State) ? "Connected" : device.State;
                        var line = verbose
                            ? $"{device.Serial}\t{device.Transport}\t{state}\t{device.Key}"
                            : device.Serial;
                        await invocation.WriteStdoutLineAsync(line, ct).ConfigureAwait(false);
                    }

                    return 0;
                }

            case "shell":
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                    if (rest.Count == 0)
                    {
                        await gateway.RunInteractiveShellAsync(device, invocation.StandardInput, invocation.StandardOutput, ct)
                            .ConfigureAwait(false);
                        return 0;
                    }

                    var output = await gateway.RunHdcShellAsync(device, string.Join(' ', rest), ct).ConfigureAwait(false);
                    await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                    return 0;
                }

            case "file" when rest.Count >= 1:
                {
                    var action = rest[0];
                    if (string.Equals(action, "send", StringComparison.OrdinalIgnoreCase))
                    {
                        if (rest.Count < 3)
                        {
                            await invocation.WriteStderrLineAsync("hdc file send: usage: hdc file send <local> <remote>", ct)
                                .ConfigureAwait(false);
                            return 1;
                        }

                        var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                        var localPath = ResolveLocalPath(invocation.WorkingDirectory, rest[1]);
                        var output = await gateway.HdcSendFileAsync(device, localPath, rest[2], ct).ConfigureAwait(false);
                        await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                        return 0;
                    }

                    if (string.Equals(action, "recv", StringComparison.OrdinalIgnoreCase))
                    {
                        if (rest.Count < 2)
                        {
                            await invocation.WriteStderrLineAsync("hdc file recv: usage: hdc file recv <remote> [local]", ct)
                                .ConfigureAwait(false);
                            return 1;
                        }

                        var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                        var remotePath = rest[1];
                        var defaultName = remotePath.TrimEnd('/').Split('/').LastOrDefault();
                        var localArg = rest.Count >= 3 ? rest[2] : (string.IsNullOrWhiteSpace(defaultName) ? "received.bin" : defaultName);
                        var localPath = ResolveLocalPath(invocation.WorkingDirectory, localArg);
                        if (Directory.Exists(localPath) && !string.IsNullOrWhiteSpace(defaultName))
                        {
                            localPath = Path.Combine(localPath, defaultName);
                        }

                        var output = await gateway.HdcReceiveFileAsync(device, remotePath, localPath, ct).ConfigureAwait(false);
                        await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                        return 0;
                    }

                    await invocation.WriteStderrLineAsync($"hdc file: unknown action '{action}'.", ct).ConfigureAwait(false);
                    return 1;
                }

            case "install":
            case "app" when rest.Count >= 1 && string.Equals(rest[0], "install", StringComparison.OrdinalIgnoreCase):
                {
                    var installArgs = string.Equals(subcommand, "app", StringComparison.OrdinalIgnoreCase)
                        ? SliceArgs(rest, 1)
                        : rest;
                    var localArg = installArgs.LastOrDefault(a => !a.StartsWith('-'));
                    if (string.IsNullOrWhiteSpace(localArg))
                    {
                        await invocation.WriteStderrLineAsync("hdc install: usage: hdc install <package>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                    var localPath = ResolveLocalPath(invocation.WorkingDirectory, localArg);
                    var output = await gateway.HdcInstallAsync(device, localPath, ct).ConfigureAwait(false);
                    await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                    return 0;
                }

            case "uninstall":
            case "app" when rest.Count >= 1 && string.Equals(rest[0], "uninstall", StringComparison.OrdinalIgnoreCase):
                {
                    var uninstallArgs = string.Equals(subcommand, "app", StringComparison.OrdinalIgnoreCase)
                        ? SliceArgs(rest, 1)
                        : rest;
                    var bundle = uninstallArgs.LastOrDefault(a => !a.StartsWith('-'));
                    if (string.IsNullOrWhiteSpace(bundle))
                    {
                        await invocation.WriteStderrLineAsync("hdc uninstall: usage: hdc uninstall <bundle>", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                    var output = await gateway.HdcUninstallAsync(device, bundle, ct).ConfigureAwait(false);
                    await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                    return 0;
                }

            case "tconn":
                {
                    if (rest.Count < 1)
                    {
                        await invocation.WriteStderrLineAsync("hdc tconn: usage: hdc tconn <host:port> [-remove]", ct)
                            .ConfigureAwait(false);
                        return 1;
                    }

                    if (rest.Contains("-remove"))
                    {
                        var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, rest[0], null);
                        var output = await gateway.HdcDisconnectAsync(device, ct).ConfigureAwait(false);
                        await WriteTextWithTrailingNewlineAsync(invocation, output, ct).ConfigureAwait(false);
                        return 0;
                    }

                    await gateway.ConnectNetworkDeviceAsync(DeviceProtocolKind.Hdc, rest[0], ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync($"Connect OK ({rest[0]})", ct).ConfigureAwait(false);
                    return 0;
                }

            case "target" when rest.Count >= 1 && string.Equals(rest[0], "boot", StringComparison.OrdinalIgnoreCase):
                {
                    var device = ResolveTarget(gateway, DeviceProtocolKind.Hdc, targetKey, null);
                    var mode = rest.Count >= 2 ? rest[1].TrimStart('-') : "system";
                    var ok = await gateway.RebootAsync(device, mode, ct).ConfigureAwait(false);
                    return ok ? 0 : 1;
                }

            case "kill":
                {
                    await gateway.StopHdcServerAsync(ct).ConfigureAwait(false);
                    await invocation.WriteStdoutLineAsync("Kill server finish", ct).ConfigureAwait(false);
                    return 0;
                }

            default:
                {
                    await invocation.WriteStderrLineAsync(
                        $"hdc: subcommand '{subcommand}' is not supported by UotanStudio native bridge. Run 'hdc help' to see supported commands.",
                        ct).ConfigureAwait(false);
                    return 1;
                }
        }
    }

    private static DetectedDevice ResolveTarget(
        ITerminalDeviceGateway gateway,
        DeviceProtocolKind protocol,
        string? selector,
        DeviceTransportKind? transportFilter)
    {
        var candidates = gateway.ScanDevices()
            .Where(d => d.Protocol == protocol)
            .Where(d => transportFilter is null || d.Transport == transportFilter.Value)
            .ToArray();

        if (!string.IsNullOrWhiteSpace(selector))
        {
            var matches = candidates
                .Where(d => string.Equals(d.Serial, selector, StringComparison.Ordinal)
                    || string.Equals(d.Key, selector, StringComparison.Ordinal)
                    || string.Equals(d.NetworkAlias, selector, StringComparison.Ordinal))
                .ToArray();
            if (matches.Length == 0)
            {
                throw new IOException($"device '{selector}' not found.");
            }

            if (matches.Length > 1)
            {
                throw new IOException($"more than one {protocol} device matches '{selector}'.");
            }

            return matches[0];
        }

        if (candidates.Length == 0)
        {
            throw new IOException($"no {protocol.ToString().ToLowerInvariant()} devices/emulators found.");
        }

        if (candidates.Length > 1)
        {
            var serials = string.Join(", ", candidates.Select(d => d.Serial));
            var flag = protocol == DeviceProtocolKind.Hdc ? "-t" : "-s";
            throw new IOException(
                $"more than one {protocol.ToString().ToLowerInvariant()} device connected ({serials}); specify {flag} <serial>.");
        }

        return candidates[0];
    }

    private static async Task<int> WriteFastbootResponseAsync(
        TerminalCliInvocation invocation, FastbootResponse response, CancellationToken ct)
    {
        foreach (var infoLine in response.InfoLines)
        {
            await invocation.WriteStdoutLineAsync($"(bootloader) {infoLine}", ct).ConfigureAwait(false);
        }

        if (response.State == FastbootResponseState.Success)
        {
            if (!string.IsNullOrEmpty(response.Text))
            {
                await WriteTextWithTrailingNewlineAsync(invocation, response.Text, ct).ConfigureAwait(false);
            }
            else if (!string.IsNullOrEmpty(response.Info))
            {
                await invocation.WriteStdoutLineAsync(response.Info, ct).ConfigureAwait(false);
            }
            else
            {
                await invocation.WriteStdoutLineAsync("OKAY", ct).ConfigureAwait(false);
            }

            return 0;
        }

        var error = !string.IsNullOrEmpty(response.Info)
            ? response.Info
            : (!string.IsNullOrEmpty(response.Text) ? response.Text : response.State.ToString());
        await invocation.WriteStderrLineAsync($"FAILED ({error})", ct).ConfigureAwait(false);
        return 1;
    }

    private static async Task WriteTextWithTrailingNewlineAsync(
        TerminalCliInvocation invocation, string text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (text.EndsWith('\n'))
        {
            await invocation.WriteStdoutAsync(text, ct).ConfigureAwait(false);
        }
        else
        {
            await invocation.WriteStdoutLineAsync(text, ct).ConfigureAwait(false);
        }
    }

    private static string ResolveLocalPath(string workingDirectory, string path)
    {
        if (Path.IsPathFullyQualified(path))
        {
            return Path.GetFullPath(path);
        }

        var baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : workingDirectory;
        return Path.GetFullPath(Path.Combine(baseDir, path));
    }

    private static IReadOnlyList<string> SliceArgs(IReadOnlyList<string> args, int startIndex)
    {
        if (startIndex >= args.Count)
        {
            return [];
        }

        var result = new string[args.Count - startIndex];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = args[startIndex + i];
        }

        return result;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    private static Task WriteAdbHelpAsync(TerminalCliInvocation invocation, CancellationToken ct)
        => invocation.WriteStdoutLineAsync(
            """
            UotanStudio Native ADB Bridge (routed to UotanStudio.Comm)
            Usage: adb [-s <serial> | -d | -e] <command> [args...]
              devices [-l]                  List connected ADB devices
              get-state | get-serialno      Query device state or serial
              shell [command...]            Run a remote shell command or interactive shell
              push <local> <remote>         Copy local file to device
              pull <remote> [local]         Copy device file to local path
              install [-r|-d|-g|-t] <apk|xapk|apks|apkm|aab>  Push and install an APK, package set, or AAB (converted to split APKs)
              uninstall [-k] <package>      Uninstall a package
              logcat [-c | args...]         Clear or dump logcat
              reboot [mode]                 Reboot device (system/bootloader/recovery/fastboot/edl)
              connect <host[:port]>         Connect TCP ADB target
              disconnect [host:port]        Disconnect TCP ADB target(s)
              pair <host:port> <code>       Pair wireless ADB target
              kill-server                   Stop local ADB server
            """, ct);

    private static Task WriteFastbootHelpAsync(TerminalCliInvocation invocation, CancellationToken ct)
        => invocation.WriteStdoutLineAsync(
            """
            UotanStudio Native Fastboot Bridge (routed to UotanStudio.Comm)
            Usage: fastboot [-s <serial>] <command> [args...]
              devices [-l]                           List connected Fastboot devices
              getvar <name|all>                      Display bootloader variable(s)
              flash <partition> <file>               Flash image to partition
              erase <partition>                      Erase a partition
              boot <image>                           Download and boot kernel image
              reboot [bootloader|fastboot|recovery]  Reboot device
              continue                               Continue boot
              set_active <slot>                      Set active A/B slot
              oem <command...>                       Execute OEM command
              flashing <subcommand>                  Execute flashing command
              create-logical-partition <name> <size> Create logical partition
              delete-logical-partition <name>        Delete logical partition
              resize-logical-partition <name> <size> Resize logical partition
              snapshot-update [cancel|merge]         Control snapshot update
            """, ct);

    private static Task WriteHdcHelpAsync(TerminalCliInvocation invocation, CancellationToken ct)
        => invocation.WriteStdoutLineAsync(
            """
            UotanStudio Native HDC Bridge (routed to UotanStudio.Comm)
            Usage: hdc [-t <connect-key>] <command> [args...]
              list targets [-v]             List connected HDC targets
              shell [command...]            Run a remote shell command or interactive shell
              file send <local> <remote>    Send local file to target
              file recv <remote> [local]    Receive file from target
              install <package>             Install HAP/HSP package
              uninstall <bundle>            Uninstall bundle
              tconn <host:port> [-remove]   Connect or disconnect TCP HDC target
              target boot [mode]            Reboot target
              kill                          Stop local HDC server
            """, ct);
}