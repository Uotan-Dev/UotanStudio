using System.Globalization;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Hdc;

using UotanStudio.Core.IO;

namespace UotanStudio.Services.Devices;

/// <summary>OpenHarmony device operations routed through an HDC host channel.
/// <para>经由 HDC 主机通道转发的 OpenHarmony 设备操作。</para></summary>
/// <param name="host">HDC server host address.<para>HDC 服务器主机地址。</para></param>
/// <param name="port">HDC server port, or null for the default.<para>HDC 服务器端口，为空时使用默认值。</para></param>
internal sealed class HdcDeviceService(string host = "127.0.0.1", int? port = null)
{
    private readonly int _port = port ?? HdcServerClient.DefaultServerPort;
    /// <summary>Creates a service for the configured HDC host channel.<para>为已配置的 HDC 主机通道创建服务实例。</para></summary>
    /// <returns>A new service instance.<para>新的服务实例。</para></returns>
    public static HdcDeviceService FromSettings() => new();

    private static void ValidateDevice(DetectedDevice device)
    {
        if (device.Protocol != DeviceProtocolKind.Hdc || string.IsNullOrWhiteSpace(device.Serial))
            throw new ArgumentException("An HDC target with a connect key is required.", nameof(device));
    }

    /// <summary>Executes a shell command and verifies its remote exit status.
    /// <para>执行 Shell 命令并验证远端退出码。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="command">Shell command text.<para>Shell 命令文本。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The command output.<para>命令输出。</para></returns>
    public async Task<string> ShellAsync(DetectedDevice device, string command, CancellationToken ct = default)
    {
        ValidateDevice(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var marker = NewStatusMarker();
        var wrapped = WrapWithStatus(command, marker);
        string text;
        if (IsDirect(device))
        {
            text = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var opened = HdcDirectConnection.Open(App.DeviceMonitor, device);
                using var lease = opened.Lease;
                return ReadShellChannel(opened.Session, wrapped, ct);
            }, ct).ConfigureAwait(false);
        }
        else
        {
            using var client = new HdcServerClient(host, _port);
            var connectKey = ResolveServerConnectKey(client, device.Serial);
            text = Encoding.UTF8.GetString(await client.ExecuteAsync(connectKey, wrapped, cancellationToken: ct).ConfigureAwait(false));
        }

        return RequireRemoteSuccess(text, marker);
    }

    /// <summary>Runs one shell command on a server client the caller already holds, avoiding a fresh handshake per command.
    /// <para>在调用方已持有的 server 客户端上执行一条 Shell 命令，避免每条命令重新握手。</para></summary>
    /// <param name="client">An open HDC server client.<para>已打开的 HDC server 客户端。</para></param>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="command">Shell command text.<para>Shell 命令文本。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The command output.<para>命令输出。</para></returns>
    internal static async Task<string> ShellOnClientAsync(HdcServerClient client, DetectedDevice device,
        string command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ValidateDevice(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var marker = NewStatusMarker();
        var wrapped = WrapWithStatus(command, marker);
        var text = Encoding.UTF8.GetString(await client.ExecuteAsync(device.Serial, wrapped,
            cancellationToken: ct).ConfigureAwait(false));
        return RequireRemoteSuccess(text, marker);
    }

    /// <summary>Runs one shell command on a session the caller already holds, verifying its remote exit status.
    /// Detail enrichment opens one direct session and issues every query through it, because each additional
    /// session costs a USB interface open plus a fresh daemon handshake.
    /// <para>在调用方已持有的会话上执行一条 Shell 命令并校验远端退出码。详情补全只打开一条直连会话并让全部查询
    /// 经由它执行，因为每新建一条会话都要付出一次 USB 接口打开加一轮守护进程握手。</para></summary>
    /// <param name="session">An open direct HDC session.<para>已打开的直连 HDC 会话。</para></param>
    /// <param name="command">Shell command text.<para>Shell 命令文本。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The command output.<para>命令输出。</para></returns>
    internal static async Task<string> ShellOnSessionAsync(HdcSession session, string command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var marker = NewStatusMarker();
        var wrapped = WrapWithStatus(command, marker);
        var text = await Task.Run(() => ReadShellChannel(session, wrapped, ct), ct).ConfigureAwait(false);
        return RequireRemoteSuccess(text, marker);
    }

    /// <summary>Reads one shell channel to completion on an already open session.
    /// <para>在已打开的会话上读取一条 Shell 通道直至结束。</para></summary>
    private static string ReadShellChannel(HdcSession session, string wrapped, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var output = new MemoryStream();
        session.CreateShellClient(wrapped[6..]).ExecuteStreaming(bytes =>
        {
            if (output.Length + bytes.Length > HdcServerClient.MaximumOutputBytes)
            {
                throw new InvalidDataException("HDC shell output limit exceeded.");
            }

            output.Write(bytes);
        }, null, timeout.Token);
        return Encoding.UTF8.GetString(output.GetBuffer().AsSpan(0, checked((int)output.Length)));
    }

    /// <summary>Builds the per-command marker that carries the remote exit status.
    /// <para>构造携带远端退出码的单命令标记。</para></summary>
    private static string NewStatusMarker() => "__UOTAN_HDC_" + Guid.NewGuid().ToString("N") + "__";

    /// <summary>Wraps a command so the device prints its exit status after the output.
    /// <para>包装命令，使设备在输出之后打印退出码。</para></summary>
    private static string WrapWithStatus(string command, string marker)
        => "shell sh -c " + HdcDeviceServices.QuoteShellArgument(command)
            + "; printf '\\n" + marker + "%s\\n' \"$?\"";

    /// <summary>Cuts the output at the marker and rejects a non-zero remote exit status.
    /// <para>按标记截断输出，并拒绝非零的远端退出码。</para></summary>
    private static string RequireRemoteSuccess(string text, string marker)
    {
        HdcServerClient.ThrowOnFailure(text);
        var index = text.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0 || !int.TryParse(text.AsSpan(index + marker.Length).Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var status))
        {
            throw new IOException("HDC shell ended without a remote exit status.");
        }

        var output = text[..index].TrimEnd('\r', '\n');
        if (status != 0)
        {
            throw new IOException($"HDC shell exited with code {status}: {output}");
        }

        return output;
    }

    /// <summary>Reads a system parameter.<para>读取系统参数。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="name">Parameter name.<para>参数名称。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The parameter value.<para>参数值。</para></returns>
    public Task<string> GetPropertyAsync(DetectedDevice device, string name, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ShellAsync(device, "param get " + HdcDeviceServices.QuoteShellArgument(name), ct);
    }

    private static string ResolveServerConnectKey(HdcServerClient client, string serial)
    {
        try
        {
            foreach (var target in client.ListTargetDetails())
            {
                if (string.Equals(target.ConnectKey, serial, StringComparison.OrdinalIgnoreCase))
                {
                    return target.ConnectKey;
                }
            }
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        return serial;
    }

    private bool IsDirect(DetectedDevice device)
    {
        ValidateDevice(device);
        return !DeviceMonitorService.UseHdcServerFor(device, host, _port);
    }

    private static string ResolveDeviceType(HdcSession session)
    {
        try
        {
            var text = Encoding.UTF8.GetString(
                session.ExecuteCommand("param get const.product.devicetype").Stdout).Trim();
            return string.IsNullOrWhiteSpace(text) || text == "--" ? "phone" : text;
        }
        catch
        {
            return "phone";
        }
    }

    private static Task<string> DirectTaskAsync(DetectedDevice device, Func<HdcSession, string> operation, CancellationToken ct)
        => Task.Run(() =>
        {
            ValidateDevice(device);
            ct.ThrowIfCancellationRequested();
            var opened = HdcDirectConnection.Open(App.DeviceMonitor, device);
            using var lease = opened.Lease;
            return operation(opened.Session);
        }, ct);

    /// <summary>Executes an HDC task with the exact selected target.<para>对精确选定的目标执行 HDC 任务。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="arguments">Single-token command arguments.<para>逐词命令参数。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The task response text.<para>任务响应文本。</para></returns>
    public async Task<string> RunTaskAsync(DetectedDevice device, IEnumerable<string> arguments, CancellationToken ct = default)
    {
        ValidateDevice(device);
        if (!DeviceMonitorService.UseHdcServerFor(device, host, _port))
            throw new NotSupportedException("This operation requires an official HDC server target; it cannot take over an active direct USB session.");
        var parts = arguments.ToArray();
        if (parts.Length == 0 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Any(c => char.IsWhiteSpace(c) || c == '\0')))
            throw new ArgumentException("HDC host command arguments must be nonempty single tokens.", nameof(arguments));
        using var server = new HdcServerClient(host, _port);
        var text = Encoding.UTF8.GetString(await server.ExecuteAsync(device.Serial,
            string.Join(' ', parts), cancellationToken: ct).ConfigureAwait(false)).TrimEnd('\0');
        HdcServerClient.ThrowOnFailure(text);
        return text;
    }

    private static Task<string> TransferTaskAsync(DetectedDevice device,
        Func<HdcSession, CancellationToken, string> operation, CancellationToken ct)
        => Task.Run(() =>
        {
            ValidateDevice(device);
            ct.ThrowIfCancellationRequested();
            var opened = App.DeviceMonitor.OpenHdcLease(device)
                ?? throw new ArgumentException("An HDC target with a connect key is required.", nameof(device));
            using var lease = opened.Lease;
            return operation(opened.Session, ct);
        }, ct);

    private static string InstallApplicationBundle(IHdcAppClient client, string path, string deviceType,
        CancellationToken ct) => client switch
        {
            HdcAppClient direct => direct.InstallAppBundle(path, deviceType, cancellationToken: ct),
            HdcServerAppClient server => server.InstallAppBundle(path, deviceType, cancellationToken: ct),
            _ => throw new NotSupportedException("The HDC app client does not support APP bundle installation.")
        };

    /// <summary>Sends a local file or directory through the selected HDC connection.<para>通过选定 HDC 连接发送本地文件或目录。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="localPath">Local file or directory path.<para>本地文件或目录路径。</para></param>
    /// <param name="remotePath">Remote destination path.<para>远端目标路径。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The transfer response text.<para>传输响应文本。</para></returns>
    public Task<string> SendFileAsync(DetectedDevice device, string localPath, string remotePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        var path = Path.GetFullPath(localPath);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Local file or directory not found.", path);
        return TransferTaskAsync(device, (session, token) =>
        {
            using var transfer = session.CreateSyncClient();
            transfer.Send(path, remotePath, cancellationToken: token);
            return "File sent successfully.";
        }, ct);
    }

    /// <summary>Receives to a temporary local file and atomically publishes on success.
    /// <para>接收到本地临时文件，成功后原子发布。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="remotePath">Remote source path.<para>远端源路径。</para></param>
    /// <param name="localPath">Local destination path.<para>本地目标路径。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The transfer response text.<para>传输响应文本。</para></returns>
    public async Task<string> ReceiveFileAsync(DetectedDevice device, string remotePath, string localPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        var path = Path.GetFullPath(localPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = Path.Combine(Path.GetDirectoryName(path)!, ".uotan-hdc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var temporary = Path.Combine(staging, "payload");
        try
        {
            var result = await TransferTaskAsync(device, (session, token) =>
            {
                using var transfer = session.CreateSyncClient();
                transfer.Recv(remotePath, temporary, token);
                return "File received successfully.";
            }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(temporary)) throw new IOException("HDC did not produce a regular file.");
            AtomicPublish.Publish(temporary, path);
            return result;
        }
        finally { Directory.Delete(staging, recursive: true); }
    }

    /// <summary>Installs a HAP/HSP/APP package.<para>安装 HAP/HSP/APP 包。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="localPath">Local package path.<para>本地包路径。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The install response text.<para>安装响应文本。</para></returns>
    public Task<string> InstallAsync(DetectedDevice device, string localPath, CancellationToken ct = default)
    {
        var path = Path.GetFullPath(localPath);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Package not found.", path);
        var isBundle = string.Equals(Path.GetExtension(path), ".app", StringComparison.OrdinalIgnoreCase);
        if (!Directory.Exists(path) && !isBundle && Path.GetExtension(path).ToLowerInvariant() is not (".hap" or ".hsp"))
            throw new ArgumentException("HDC installation requires a HAP, HSP or APP package.", nameof(localPath));
        return TransferTaskAsync(device, (session, token) =>
        {
            var client = session.CreateAppClient();
            return isBundle
                ? InstallApplicationBundle(client, path, ResolveDeviceType(session), token)
                : client.Install(path, token);
        }, ct);
    }

    /// <summary>Uninstalls a bundle by name.<para>按包名卸载应用。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="bundle">Bundle name.<para>包名。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The uninstall response text.<para>卸载响应文本。</para></returns>
    public Task<string> UninstallAsync(DetectedDevice device, string bundle, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle);
        if (bundle.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_')))
            throw new ArgumentException("Invalid bundle name.", nameof(bundle));
        return TransferTaskAsync(device, (session, token) =>
            session.CreateAppClient().Uninstall(bundle, token), ct);
    }

    /// <summary>Checks the bundle-manager result carried in an HDC Info message.
    /// <para>检查 HDC Info 消息承载的包管理器结果。</para></summary>
    /// <param name="output">Response text to inspect.<para>待检查的响应文本。</para></param>
    /// <param name="uninstall">Whether the result belongs to an uninstall.<para>结果是否属于卸载操作。</para></param>
    public static void RequireApplicationSuccess(string output, bool uninstall)
    {
        var marker = uninstall ? "msg:uninstall bundle successfully." : "msg:install bundle successfully.";
        if (!output.Contains(marker, StringComparison.Ordinal) || output.Contains("msg:error:", StringComparison.Ordinal))
            throw new IOException("HDC application operation did not report success: " + output.Trim());
    }

    /// <summary>Maps a successful HDC application marker to the active locale for UI display.
    /// <para>将成功的 HDC 应用操作标记映射为当前语言的界面文本。</para></summary>
    /// <param name="output">Raw HDC response text. <para>HDC 原始响应文本。</para></param>
    /// <param name="uninstall">Whether the operation was an uninstall. <para>操作是否为卸载。</para></param>
    /// <returns>Localized success text when the marker is present; otherwise the trimmed raw response.
    /// <para>存在成功标记时返回本地化文本；否则返回去除首尾空白的原始响应。</para></returns>
    public static string LocalizeApplicationResult(string output, bool uninstall)
    {
        ArgumentNullException.ThrowIfNull(output);
        var marker = uninstall ? "msg:uninstall bundle successfully." : "msg:install bundle successfully.";
        return output.Contains(marker, StringComparison.Ordinal)
            ? LanguageService.Instance.GetString(uninstall ? "Device_HdcUninstallSuccess" : "Device_HdcInstallSuccess")
            : output.Trim();
    }

    /// <summary>Creates a forward or reverse TCP mapping.<para>创建正向或反向 TCP 映射。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="localPort">Local TCP port.<para>本地 TCP 端口。</para></param>
    /// <param name="remotePort">Remote TCP port.<para>远端 TCP 端口。</para></param>
    /// <param name="reverse">Whether the mapping is reverse.<para>是否为反向映射。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The mapping response text.<para>映射响应文本。</para></returns>
    public Task<string> ForwardAsync(DetectedDevice device, int localPort, int remotePort, bool reverse = false, CancellationToken ct = default)
    {
        if (localPort is < 1 or > 65535 || remotePort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(localPort), "TCP ports must be between 1 and 65535.");
        if (IsDirect(device)) return DirectTaskAsync(device, session =>
        {
            session.Connection.Forwards.Add(localPort, remotePort, reverse, ct);
            return "Forwardport result:OK";
        }, ct);
        return RunTaskAsync(device, reverse ? ["rport", $"tcp:{remotePort}", $"tcp:{localPort}"]
            : ["fport", $"tcp:{localPort}", $"tcp:{remotePort}"], ct);
    }

    /// <summary>Lists the selected device's native or HDC forward mappings.<para>列出选定设备的原生或 HDC 转发映射。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The forward listing text.<para>转发列表文本。</para></returns>
    public Task<string> ListForwardsAsync(DetectedDevice device, CancellationToken ct = default)
        => IsDirect(device) ? DirectTaskAsync(device, s => s.Connection.Forwards.List(), ct)
            : RunTaskAsync(device, ["fport", "ls"], ct);

    /// <summary>Lists debuggable processes through the selected HDC connection.<para>通过选定 HDC 连接列出可调试进程。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The process listing text.<para>进程列表文本。</para></returns>
    public Task<string> ListDebugProcessesAsync(DetectedDevice device, CancellationToken ct = default)
        => IsDirect(device) ? DirectTaskAsync(device, s => s.CreateDeviceServices().ListDebugProcesses(), ct)
            : RunTaskAsync(device, ["jpid"], ct);

    /// <summary>Removes one TCP mapping owned by the selected device connection.<para>移除选定设备连接持有的一条 TCP 映射。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="localPort">Local TCP port.<para>本地 TCP 端口。</para></param>
    /// <param name="remotePort">Remote TCP port.<para>远端 TCP 端口。</para></param>
    /// <param name="reverse">Whether the mapping is reverse.<para>是否为反向映射。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The removal response text.<para>移除响应文本。</para></returns>
    public Task<string> RemoveForwardAsync(DetectedDevice device, int localPort, int remotePort, bool reverse = false, CancellationToken ct = default)
    {
        if (localPort is < 1 or > 65535 || remotePort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(localPort));
        return IsDirect(device) ? DirectTaskAsync(device, s => s.Connection.Forwards.Remove(reverse ? remotePort : localPort, reverse)
            ? "Forward removed." : "Forward not found.", ct)
            : RunTaskAsync(device, [reverse ? "rport" : "fport", "rm", $"tcp:{(reverse ? remotePort : localPort)}", $"tcp:{(reverse ? localPort : remotePort)}"], ct);
    }

    /// <summary>Requests the device's native remount service.<para>请求设备原生重新挂载服务。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The remount response text.<para>重新挂载响应文本。</para></returns>
    public Task<string> RemountAsync(DetectedDevice device, CancellationToken ct = default)
        => IsDirect(device) ? DirectTaskAsync(device, s => { s.CreateDeviceServices().Remount(); return "Remount completed."; }, ct)
            : RunTaskAsync(device, ["target", "mount"], ct);

    /// <summary>Disconnects a network target; USB transport is not an ADB connection.
    /// <para>断开网络目标；USB 目标不走 ADB 断开路径。</para></summary>
    /// <param name="device">Target device.<para>目标设备。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The disconnect response text.<para>断开响应文本。</para></returns>
    public async Task<string> DisconnectAsync(DetectedDevice device, CancellationToken ct = default)
    {
        ValidateDevice(device);
        if (device.Transport != DeviceTransportKind.Tcp)
        {
            throw new NotSupportedException("USB HDC targets disconnect when unplugged.");
        }
        using var server = new HdcServerClient(host, _port);
        return await server.ConnectTargetAsync(device.Serial, disconnect: true, cancellationToken: ct).ConfigureAwait(false);
    }
}