using UotanStudio.Comm;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Mirroring;
using UotanStudio.Services.Flash;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>Runs a command on the selected HDC target.<para>在所选 HDC 目标上执行一条命令。</para></summary>
    /// <param name="device">The HDC target to run the command on.<para>执行命令的 HDC 目标。</para></param>
    /// <param name="command">The shell command text to send.<para>要发送的 shell 命令文本。</para></param>
    /// <param name="cancellationToken">Cancels the command.<para>取消该命令。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public Task<string> HdcShellAsync(DetectedDevice device, string command, CancellationToken cancellationToken = default)
        => HdcOperations.ShellAsync(device, command, cancellationToken);

    /// <summary>Reads a parameter from the selected HDC target.<para>读取所选 HDC 目标的一项参数。</para></summary>
    /// <param name="device">The HDC target to query.<para>要查询的 HDC 目标。</para></param>
    /// <param name="name">The parameter name to read.<para>要读取的参数名。</para></param>
    /// <param name="cancellationToken">Cancels the read.<para>取消读取。</para></param>
    /// <returns>The parameter value reported by the target.<para>目标返回的参数值。</para></returns>
    public Task<string> HdcPropertyAsync(DetectedDevice device, string name, CancellationToken cancellationToken = default)
        => HdcOperations.GetPropertyAsync(device, name, cancellationToken);

    /// <summary>Sends a file to the selected HDC target.<para>向所选 HDC 目标发送一个文件。</para></summary>
    /// <param name="device">The HDC target that receives the file.<para>接收文件的 HDC 目标。</para></param>
    /// <param name="localPath">Path of the file to send.<para>要发送的本地文件路径。</para></param>
    /// <param name="remotePath">Path the file is written to on the target.<para>目标上写入的文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the transfer.<para>取消传输。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public Task<string> HdcSendFileAsync(DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken = default)
        => HdcOperations.SendFileAsync(device, localPath, remotePath, cancellationToken);

    /// <summary>Receives a file from the selected HDC target.<para>从所选 HDC 目标接收一个文件。</para></summary>
    /// <param name="device">The HDC target that supplies the file.<para>提供文件的 HDC 目标。</para></param>
    /// <param name="remotePath">Path of the file on the target.<para>目标上的文件路径。</para></param>
    /// <param name="localPath">Path the file is written to locally.<para>本地写入的文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the transfer.<para>取消传输。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public Task<string> HdcReceiveFileAsync(DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken = default)
        => HdcOperations.ReceiveFileAsync(device, remotePath, localPath, cancellationToken);

    /// <summary>Installs a package on the selected HDC target.<para>在所选 HDC 目标上安装一个包。</para></summary>
    /// <param name="device">The HDC target that installs the package.<para>执行安装的 HDC 目标。</para></param>
    /// <param name="localPath">Path of the package to install.<para>要安装的包文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the install.<para>取消安装。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public Task<string> HdcInstallAsync(DetectedDevice device, string localPath, CancellationToken cancellationToken = default)
        => HdcOperations.InstallAsync(device, localPath, cancellationToken);

    /// <summary>Uninstalls a package from the selected HDC target.<para>从所选 HDC 目标卸载一个包。</para></summary>
    /// <param name="device">The HDC target that uninstalls the package.<para>执行卸载的 HDC 目标。</para></param>
    /// <param name="bundle">The bundle name of the package to remove.<para>要移除的包名。</para></param>
    /// <param name="cancellationToken">Cancels the uninstall.<para>取消卸载。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public Task<string> HdcUninstallAsync(DetectedDevice device, string bundle, CancellationToken cancellationToken = default)
        => HdcOperations.UninstallAsync(device, bundle, cancellationToken);

    /// <summary>Disconnects the selected HDC network target.<para>断开所选的 HDC 网络目标。</para></summary>
    /// <param name="device">The HDC network target to disconnect.<para>要断开的 HDC 网络目标。</para></param>
    /// <param name="cancellationToken">Cancels the disconnect.<para>取消断开操作。</para></param>
    /// <returns>The output reported by the target.<para>目标返回的输出文本。</para></returns>
    public async Task<string> HdcDisconnectAsync(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Key.StartsWith("hdc-tcp:", StringComparison.Ordinal))
        {
            TryDetachManualHdcTarget(device.Serial);
            await ForceRefreshAsync().ConfigureAwait(false);
            return "Disconnected.";
        }

        return await HdcOperations.DisconnectAsync(device, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Enumerates serial endpoints without assigning an unverified device protocol.<para>枚举串口端点，不为其指派未经核实的设备协议。</para></summary>
    /// <returns>The available port names in ordinal order.<para>按序号排序的可用端口名。</para></returns>
    public IReadOnlyList<string> EnumerateSerialPorts()
        => [.. SerialTransport.GetAvailablePorts().OrderBy(port => port, StringComparer.Ordinal)];

    internal static void RequireSerialTarget(SerialConnectionOptions selected, IReadOnlyList<string> ports)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentException.ThrowIfNullOrWhiteSpace(selected.PortName);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!ports.Any(port => string.Equals(port, selected.PortName, comparison)))
            throw new IOException("The selected serial target is no longer present. Refresh the device list.");
    }

    /// <summary>Runs a preflighted Firehose bundle on the selected EDL serial target.
    /// <para>在所选 EDL 串口目标上执行已预检的 Firehose 包。</para></summary>
    /// <param name="serial">The serial target the bundle runs on.<para>执行该包的串口目标。</para></param>
    /// <param name="folder">The directory holding the bundle images and manifests.
    /// <para>存放包镜像与清单的目录。</para></param>
    /// <param name="programmerPath">Optional explicit Firehose programmer image path.
    /// <para>可选的显式 Firehose programmer 镜像路径。</para></param>
    /// <param name="configuration">Optional Firehose session configuration.
    /// <para>可选的 Firehose 会话配置。</para></param>
    /// <param name="includeUfsProvision">When true, UFS provisioning is part of the run.
    /// <para>为 true 时，执行中包含 UFS 预置。</para></param>
    /// <param name="cancellationToken">Cancels the flash run.<para>取消刷写执行。</para></param>
    /// <param name="continueOnFailure">When true, a failed entry does not stop the run.
    /// <para>为 true 时，条目失败不会中止执行。</para></param>
    /// <param name="skipAbsentSources">When true, missing source images are tolerated.
    /// <para>为 true 时，容忍缺失的源镜像。</para></param>
    /// <param name="labels">Optional bundle entry labels limiting what is flashed.
    /// <para>可选的包条目标签，限定刷写范围。</para></param>
    /// <param name="progress">Optional reporter for bundle progress.<para>可选的包进度回调。</para></param>
    /// <param name="verify">When true, programmed writes are read back for checking.
    /// <para>为 true 时回读已写入数据以校验。</para></param>
    /// <param name="tuning">Optional sector-size, chunk and NAND overrides.
    /// <para>可选的扇区大小、写入块与 NAND 覆盖项。</para></param>
    /// <returns>The non-fatal deviations recorded during the run.<para>执行期间记录的非致命偏差。</para></returns>
    public Task<IReadOnlyList<string>> FlashEdlSerialAsync(SerialConnectionOptions serial, string folder, string? programmerPath,
        FirehoseConfiguration? configuration = null, bool includeUfsProvision = false,
        CancellationToken cancellationToken = default, bool continueOnFailure = false,
        bool skipAbsentSources = false, IReadOnlyList<string>? labels = null,
        IProgress<FlashBundleProgress>? progress = null, bool verify = false, EdlBundleTuning? tuning = null)
    {
        RequireSerialTarget(serial, EnumerateSerialPorts());
        return FlashEdlBundleService.FlashSerialCoreAsync(
            token => EdlSerialBootstrap.ConnectAsync(serial, programmerPath, configuration, token),
            folder, includeUfsProvision, cancellationToken, continueOnFailure, skipAbsentSources, labels,
            progress, verify, tuning);
    }

    /// <summary>Runs a preflighted bundle against the selected USB EDL device.
    /// <para>对所选 USB EDL 设备执行已预检的包。</para></summary>
    /// <param name="device">The USB EDL device the bundle runs against.
    /// <para>执行该包的 USB EDL 设备。</para></param>
    /// <param name="folder">The directory holding the bundle images and manifests.
    /// <para>存放包镜像与清单的目录。</para></param>
    /// <param name="programmerPath">The Firehose programmer image to load.
    /// <para>要加载的 Firehose programmer 镜像。</para></param>
    /// <param name="cancellationToken">Cancels the flash run.<para>取消刷写执行。</para></param>
    /// <param name="continueOnFailure">When true, a failed entry does not stop the run.
    /// <para>为 true 时，条目失败不会中止执行。</para></param>
    /// <param name="skipAbsentSources">When true, missing source images are tolerated.
    /// <para>为 true 时，容忍缺失的源镜像。</para></param>
    /// <param name="labels">Optional bundle entry labels limiting what is flashed.
    /// <para>可选的包条目标签，限定刷写范围。</para></param>
    /// <param name="progress">Optional reporter for bundle progress.<para>可选的包进度回调。</para></param>
    /// <param name="verify">When true, programmed writes are read back for checking.
    /// <para>为 true 时回读已写入数据以校验。</para></param>
    /// <param name="skipUfsProvision">When true, UFS provisioning is left out of the run.
    /// <para>为 true 时，执行中不含 UFS 预置。</para></param>
    /// <param name="tuning">Optional sector-size, chunk and NAND overrides.
    /// <para>可选的扇区大小、写入块与 NAND 覆盖项。</para></param>
    /// <param name="initialization">Optional EDL initialization options for the session.
    /// <para>可选的会话 EDL 初始化选项。</para></param>
    /// <param name="chunkProgress">Optional reporter for the per-chunk program byte counters of every bundle
    /// entry, or null to keep the transfer silent.
    /// <para>每个包条目逐块编程字节计数的可选上报对象；为 null 时传输保持无回调。</para></param>
    /// <param name="programmerProgress">Optional reporter for the per-image Sahara programmer upload byte counts,
    /// or null to keep the upload silent.
    /// <para>Sahara programmer 逐镜像上传字节计数的可选上报对象；为 null 时上传保持无回调。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set, e.g. an in-memory inferred
    /// multi-image mapping; it is uploaded instead of the file at <paramref name="programmerPath"/> and makes
    /// that path optional.
    /// <para>可选的预构建 programmer 镜像集合，例如内存推断的多镜像映射；提供时替代
    /// <paramref name="programmerPath"/> 文件上传，并使该路径可缺省。</para></param>
    /// <returns>The non-fatal deviations recorded during the run.<para>执行期间记录的非致命偏差。</para></returns>
    public Task<IReadOnlyList<string>> FlashEdlBundleAsync(DetectedDevice device, string folder, string programmerPath,
        CancellationToken cancellationToken = default, bool continueOnFailure = false,
        bool skipAbsentSources = false, IReadOnlyList<string>? labels = null,
        IProgress<FlashBundleProgress>? progress = null, bool verify = false, bool skipUfsProvision = false,
        EdlBundleTuning? tuning = null, EdlInitializationOptions? initialization = null,
        IProgress<EdlProgramChunkProgress>? chunkProgress = null,
        IProgress<SaharaImageProgressEventArgs>? programmerProgress = null,
        EdlProgrammerImageSet? programmerImages = null)
        => FlashEdlBundleService.FlashAsync(device, folder, programmerPath, cancellationToken,
            continueOnFailure, skipAbsentSources, labels, progress, verify, skipUfsProvision, tuning, initialization,
            chunkProgress, programmerProgress, programmerImages);

    /// <summary>Routes deployment and connection through the selected ADB server or native USB target.<para>经所选 ADB server 或原生 USB 目标完成部署与连接。</para></summary>
    /// <param name="device">The target to mirror.<para>要投屏的目标。</para></param>
    /// <param name="jarPath">Path of the server jar to deploy.<para>要部署的服务 jar 路径。</para></param>
    /// <param name="options">The server launch options.<para>服务启动选项。</para></param>
    /// <returns>The managed mirror session.<para>受管理的投屏会话。</para></returns>
    /// <exception cref="IOException">A server or network target stayed leased by another host operation beyond the
    /// mirror wait budget. <para>server 或网络目标在投屏等待预算内始终被其它宿主操作占用。</para></exception>
    /// <exception cref="InvalidOperationException">The direct-USB ADB session could not be opened or is held by
    /// another owner. <para>直连 USB ADB 会话无法打开或被其它持有者占用。</para></exception>
    public ManagedMirrorSession StartMirror(DetectedDevice device,
        string jarPath, ScrcpyServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(options);
        if (UsesSharedAdbSession(device))
        {
            return StartMirrorOverSharedSession(device, jarPath, options);
        }

        var (lease, session) = AcquireForMirrorOnController(
            () => LeaseAdb(device, CancellationToken.None),
            () => ReleaseMirrorEndpointHolders(device));
        if (session.UsesServer)
        {
            try
            {
                using (session)
                {
                    RequireAdbServerDevice(device);
                    var server = new AdbServerServices(device.Serial, DeviceCommunicationConfiguration.ServerHost,
                        DeviceCommunicationConfiguration.AdbServerPort);
                    var started = MirrorSessionFacade.StartScrcpyOverAdbServer(server, jarPath, options);
                    TrackMirrorSession(device, started);
                    return started;
                }
            }
            finally
            {
                CloseLease(lease);
            }
        }

        try
        {
            var mirrored = MirrorSessionFacade.StartScrcpyOverUsbSession(session, jarPath, options, lease);
            TrackMirrorSession(device, mirrored);
            return mirrored;
        }
        catch
        {
            session.Dispose();
            CloseLease(lease);
            throw;
        }
    }

    /// <summary>
    /// Probes whether the device lets its shell identity inject input, which screen mirroring touch and key control needs.
    /// The device dump is read through the routed ADB session (the shared direct session while a mirror owns it, or
    /// a server session otherwise), so the probe adds no second transport.
    /// <para>探测设备是否允许其 shell 身份注入输入——投屏的触摸与按键控制依赖它。转储经已路由的 ADB 会话读取
    /// （投屏占用时复用共享直连会话，否则用 server 会话），因此探测不会另开传输。</para>
    /// </summary>
    /// <param name="device">The ADB target to probe. <para>要探测的 ADB 目标。</para></param>
    /// <param name="cancellationToken">Cancels the probe. <para>取消探测。</para></param>
    /// <returns><see langword="true"/> when <c>com.android.shell</c> holds
    /// <c>android.permission.INJECT_EVENTS</c>, <see langword="false"/> when the package dump ran but the grant is
    /// absent, and <see langword="null"/> when the dump itself could not be read.
    /// <para>com.android.shell 持有 <c>android.permission.INJECT_EVENTS</c> 时为 <see langword="true"/>；转储成功但
    /// 没有该授权时为 <see langword="false"/>；连转储都读不到时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is <see langword="null"/>.
    /// <para><paramref name="device"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="IOException">The routed ADB session could not be opened or the command failed.
    /// <para>已路由的 ADB 会话无法打开或命令失败。</para></exception>
    /// <exception cref="TimeoutException">The command exceeded <see cref="InputInjectionProbe.TimeoutMs"/>.
    /// <para>命令超过 <see cref="InputInjectionProbe.TimeoutMs"/>。</para></exception>
    public bool? ProbeInputInjection(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        return RunAdb(device, session =>
        {
            if (!session.IsConnected)
            {
                return (bool?)null;
            }

            var result = session.CreateShellClient(InputInjectionProbe.Command)
                .ExecuteAsync(InputInjectionProbe.TimeoutMs, cancellationToken).GetAwaiter().GetResult();
            return InputInjectionProbe.Parse(System.Text.Encoding.UTF8.GetString(result.Stdout));
        }, cancellationToken);
    }

    /// <summary>
    /// Starts the mirroring server on the shared direct-USB ADB session, so the log capture, property queries and
    /// shell commands keep running over the same connection instead of losing the endpoint to the mirror.
    /// <para>在共享的直连 USB ADB 会话上启动 投屏服务端，使日志抓取、属性查询与 shell 命令继续复用同一连接，
    /// 而不是被投屏抢走端点。</para>
    /// </summary>
    /// <param name="device">The direct-USB ADB target to mirror. <para>要投屏的直连 USB ADB 目标。</para></param>
    /// <param name="jarPath">Local path of the mirroring server jar. <para>投屏服务端 jar 的本地路径。</para></param>
    /// <param name="options">Server launch options. <para>服务端启动选项。</para></param>
    /// <returns>The session owning the mirroring streams and one borrow of the shared ADB session.
    /// <para>持有 投屏流与共享 ADB 会话一次借用的会话。</para></returns>
    private ManagedMirrorSession StartMirrorOverSharedSession(DetectedDevice device, string jarPath,
        ScrcpyServerOptions options)
    {
        ReleaseTrackedMirrorSession(device);
        var scope = AcquireSharedAdbSession(device, CancellationToken.None);
        try
        {
            var mirrored = MirrorSessionFacade.StartScrcpyOverUsbSession(scope.Session, jarPath, options, scope,
                ownsAdbSession: false);
            TrackMirrorSession(device, mirrored);
            return mirrored;
        }
        catch
        {
            if (!scope.Session.IsConnected)
            {
                DiscardSharedAdbSession(device, scope.Session);
            }

            scope.Dispose();
            throw;
        }
    }

    /// <summary>Opens an external shell after verifying the selected server target.<para>校验所选 server 目标后打开一个外部 shell。</para></summary>
    /// <param name="device">The target to open the shell on.<para>要打开 shell 的目标。</para></param>
    public void OpenInteractiveShell(DetectedDevice device)
        => DeviceShellService.OpenInteractiveShell(this, device);

    /// <summary>
    /// Verifies that the target can host an interactive shell without touching the UI thread: the ADB branch runs a
    /// command on the device and the HDC branch probes the server. Pair it with
    /// <see cref="RegisterInteractiveShell"/> so the panel is created on the UI thread afterwards.
    /// <para>在不触碰 UI 线程的前提下校验目标可承载交互式 shell：ADB 分支在设备上执行命令，HDC 分支探测 server。
    /// 之后配合 <see cref="RegisterInteractiveShell"/> 在 UI 线程创建面板。</para>
    /// </summary>
    /// <param name="device">The target to verify.<para>待校验的目标。</para></param>
    /// <exception cref="IOException">The target is not ready for an interactive shell.
    /// <para>目标尚未就绪，无法承载交互式 shell。</para></exception>
    public void RequireInteractiveShellTarget(DetectedDevice device)
        => DeviceShellService.RequireInteractiveShellTarget(this, device);

    /// <summary>Registers the interactive shell panel for an already verified target on the calling UI thread.
    /// <para>在调用方的 UI 线程上为已校验的目标登记交互式 shell 面板。</para></summary>
    /// <param name="device">The verified target.<para>已校验的目标。</para></param>
    public void RegisterInteractiveShell(DetectedDevice device)
        => DeviceShellService.RegisterInteractiveShell(device);

    /// <summary>Relays an interactive ADB or HDC shell between the supplied streams.<para>在提供的输入流与输出流之间转发交互式 ADB 或 HDC shell。</para></summary>
    /// <param name="device">The ADB or HDC target to open the shell on.<para>要打开 shell 的 ADB 或 HDC 目标。</para></param>
    /// <param name="input">The stream supplying input to the shell.<para>向 shell 提供输入的流。</para></param>
    /// <param name="output">The stream receiving shell output.<para>接收 shell 输出的流。</para></param>
    /// <param name="cancellationToken">Cancels the relay.<para>取消转发。</para></param>
    public async Task RunInteractiveShellAsync(DetectedDevice device, Stream input, Stream output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol == DeviceProtocolKind.Adb)
        {
            await RunAdbAsync(device, async session =>
            {
                using var shell = AdbFileOperations.OpenShellChannel(session, string.Empty);
                shell.ReadTimeout = 1000;
                await RelayShellAsync(shell, input, output, cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (device.Protocol == DeviceProtocolKind.Hdc)
        {
            if (!UseHdcServerFor(device))
            {
                var opened = HdcDirectConnection.Open(this, device);
                using var lease = opened.Lease;
                using var directShell = new HdcDeviceServices(opened.Session.Connection).OpenInteractiveShell();
                await RelayHdcShellAsync(directShell, input, output, cancellationToken).ConfigureAwait(false);
                return;
            }

            using var server = new HdcServerClient(DeviceCommunicationConfiguration.ServerHost,
                HdcServerClient.DefaultServerPort);
            var target = server.ListTargetDetails().SingleOrDefault(item =>
                string.Equals(item.ConnectKey, device.Serial, StringComparison.Ordinal));
            if (target is null || !string.Equals(target.State, "Connected", StringComparison.OrdinalIgnoreCase))
                throw new IOException("The HDC server target is not ready.");
            await server.RunInteractiveShellAsync(device.Serial, input, output, cancellationToken).ConfigureAwait(false);
            return;
        }
        throw new ArgumentException("An ADB or HDC target is required.", nameof(device));
    }

    private static async Task RelayShellAsync(Stream shell, Stream input, Stream output, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var writer = Task.Run(async () =>
        {
            try { await input.CopyToAsync(shell, lifetime.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (IOException) when (lifetime.IsCancellationRequested) { }
        }, lifetime.Token);
        try
        {
            var buffer = new byte[8192];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count;
                try { count = await shell.ReadAsync(buffer, token).ConfigureAwait(false); }
                catch (TimeoutException) when (!token.IsCancellationRequested) { continue; }
                if (count == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            shell.Dispose();
            await writer.ConfigureAwait(false);
        }
    }

    /// <summary>Relays an interactive HDC channel without requiring a host server.
    /// <para>在不需要主机 server 的情况下转发交互式 HDC 通道。</para>
    /// </summary>
    private static async Task RelayHdcShellAsync(HdcStream shell, Stream input, Stream output, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var writer = Task.Run(async () =>
        {
            try
            {
                var buffer = new byte[8192];
                while (!lifetime.IsCancellationRequested)
                {
                    var count = await input.ReadAsync(buffer, lifetime.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    shell.Write(buffer.AsSpan(0, count).ToArray());
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (IOException) when (lifetime.IsCancellationRequested) { }
        }, lifetime.Token);
        try
        {
            while (!token.IsCancellationRequested && !shell.IsClosed)
            {
                byte[]? data;
                try { data = await Task.Run(() => shell.Read(250), token).ConfigureAwait(false); }
                catch (IOException) when (shell.IsClosed) { break; }
                if (data is { Length: > 0 })
                {
                    await output.WriteAsync(data, token).ConfigureAwait(false);
                    await output.FlushAsync(token).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            shell.Dispose();
            await writer.ConfigureAwait(false);
        }
    }

    /// <summary>Stops the selected host server and refreshes the managed device list.<para>停止所选的本机 server 并刷新受管理的设备列表。</para></summary>
    /// <param name="cancellationToken">Cancels the stop request.<para>取消停止请求。</para></param>
    public Task StopAdbServerAsync(CancellationToken cancellationToken = default)
        => DebugBridgeServerControl.StopAdbAsync(this, cancellationToken);

    /// <summary>Stops the selected host server and refreshes the managed device list.<para>停止所选的本机 server 并刷新受管理的设备列表。</para></summary>
    /// <param name="cancellationToken">Cancels the stop request.<para>取消停止请求。</para></param>
    public Task StopHdcServerAsync(CancellationToken cancellationToken = default)
        => DebugBridgeServerControl.StopHdcAsync(this, cancellationToken);

    /// <summary>Disconnects only the selected network ADB target.<para>仅断开所选的网络 ADB 目标。</para></summary>
    /// <param name="device">The network ADB target to disconnect.<para>要断开的网络 ADB 目标。</para></param>
    /// <param name="cancellationToken">Cancels the disconnect.<para>取消断开操作。</para></param>
    public async Task DisconnectAdbAsync(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        if (device.Protocol != DeviceProtocolKind.Adb || device.Transport != DeviceTransportKind.Tcp)
            throw new ArgumentException("A network ADB target is required.", nameof(device));
        if (!device.Key.StartsWith("adb-tcp:", StringComparison.Ordinal))
        {
            await AdbServerServices.DisconnectAsync(device.Serial,
                DeviceCommunicationConfiguration.ServerHost, DeviceCommunicationConfiguration.AdbServerPort, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        TryDetachManualNetworkTarget(device.Serial);
        if (DebugBridgeRoute.UseAdbServer())
        {
            await AdbServerServices.DisconnectAsync(device.Serial,
                DeviceCommunicationConfiguration.ServerHost, DeviceCommunicationConfiguration.AdbServerPort, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Disconnects only the selected manually registered fastboot network target.<para>仅断开所选手动登记的 fastboot 网络目标。</para></summary>
    /// <param name="device">The fastboot network target to disconnect.<para>要断开的 fastboot 网络目标。</para></param>
    /// <param name="cancellationToken">Cancels the disconnect.<para>取消断开操作。</para></param>
    public Task DisconnectFastbootAsync(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        cancellationToken.ThrowIfCancellationRequested();
        if (device.Protocol != DeviceProtocolKind.Fastboot || device.Transport is not (DeviceTransportKind.Tcp or DeviceTransportKind.Udp))
        {
            throw new ArgumentException("A fastboot network target is required.", nameof(device));
        }

        if (device.Key.StartsWith("fastboot-udp:", StringComparison.Ordinal))
        {
            TryDetachManualFastbootUdpTarget(device.Serial);
        }
        else if (device.Key.StartsWith("fastboot-tcp:", StringComparison.Ordinal))
        {
            TryDetachManualFastbootTarget(device.Serial);
        }
        else
        {
            throw new ArgumentException("A manually registered fastboot network target is required.", nameof(device));
        }

        return ForceRefreshAsync();
    }
    /// <summary>Reboots through the routed debug bridge session or the Fastboot transport.<para>经路由的调试桥会话或 Fastboot 传输执行重启。</para></summary>
    /// <remarks>
    /// The Amlogic burning protocol only leaves its stage by booting the installed system; every other destination
    /// would silently restart the device into the same stage, so those requests report not handled.
    /// <para>Amlogic 烧录协议只能通过启动已安装的系统离开当前阶段；其它目的地会让设备静默重启回同一阶段，因此这些请求按未处理上报。</para>
    /// </remarks>
    /// <param name="device">The device to reboot.<para>要重启的设备。</para></param>
    /// <param name="mode">The requested boot destination, such as recovery or bootloader.<para>请求的启动目的地，例如 recovery 或 bootloader。</para></param>
    /// <param name="cancellationToken">Cancels the reboot request.<para>取消重启请求。</para></param>
    /// <returns><see langword="true"/> when a routed session handled the request.<para>有路由会话处理了该请求时为 <see langword="true"/>。</para></returns>
    public async Task<bool> RebootAsync(DetectedDevice device, string mode, CancellationToken cancellationToken = default)
    {
        if (mode == "poweroff" && device.Protocol != DeviceProtocolKind.Edl)
        {
            return false;
        }

        if (mode == "edl" && device.Protocol == DeviceProtocolKind.Hdc)
        {
            return false;
        }

        var adbTarget = mode switch
        {
            "bootloader" => "bootloader",
            "recovery" => "recovery",
            "edl" => "edl",
            "sideload" => "sideload",
            "fastboot" => "fastboot",
            "fastbootd" => "fastboot",
            _ => "now",
        };
        var fastbootTarget = mode switch
        {
            "bootloader" => "bootloader",
            "recovery" => "recovery",
            "edl" => "edl",
            "fastboot" => "fastboot",
            "fastbootd" => "fastboot",
            _ => null,
        };

        if (device.Protocol == DeviceProtocolKind.Fastboot)
        {
            var response = RunFastboot(device, session => session.Reboot(fastbootTarget));
            if (!response.IsSuccess && fastbootTarget == "edl")
            {
                response = RunFastboot(device, session => session.ExecuteCommand("oem edl"));
            }
            if (!response.IsSuccess)
            {
                return false;
            }
            ReleaseSettledFastbootDevice(device);
            RefreshAfterModeSwitch();
            return true;
        }

        if (device.Protocol == DeviceProtocolKind.Rkdl)
        {
            if (mode != "system")
            {
                return false;
            }

            await RunRkdlAsync(device,
                session => RockchipOperations.ResetDeviceAsync(session, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            RefreshAfterModeSwitch();
            return true;
        }

        if (device.Protocol == DeviceProtocolKind.Amlogic)
        {
            if (mode != "system")
            {
                return false;
            }

            await RebootAmlogicAsync(device, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (device.Protocol == DeviceProtocolKind.Edl)
        {
            var acknowledged = await RebootEdlAsync(device, mode, cancellationToken).ConfigureAwait(false);
            if (acknowledged)
            {
                RefreshAfterModeSwitch();
            }
            return acknowledged;
        }

        if (device.Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc)
        {
            await StopLogcatStreamingAsync(device).ConfigureAwait(false);
        }

        if (device.Protocol == DeviceProtocolKind.Adb)
        {
            RunAdb(device, session =>
            {
                session.CreateDeviceServices().Reboot(adbTarget);
                return true;
            }, cancellationToken);
            RefreshAfterModeSwitch();
            return true;
        }

        if (device.Protocol == DeviceProtocolKind.Hdc)
        {
            var opened = OpenHdcLease(device);
            if (opened is null)
            {
                return false;
            }

            using var hdcLease = opened.Value.Lease;
            var hdc = opened.Value.Session;
            try
            {
                hdc.Connect();
                hdc.CreateDeviceServices().Reboot(mode);
                RefreshAfterModeSwitch();
                return true;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Drops the cached USB inventory after a mode switch this service triggered: a rebooted endpoint leaves
    /// the previous protocol's enumeration evidence behind, so the next pass must re-read the bus instead of
    /// answering for the new endpoint from the cache.
    /// <para>在本服务触发的模式切换后丢弃缓存的 USB 清单：重启后的端点会留下上一个协议的枚举证据，因此
    /// 下一轮必须重读总线，而不是用缓存替新端点作答。</para>
    /// </summary>
    private void RefreshAfterModeSwitch()
    {
        _controller.ResetUsbEnumerationCache();
        InvalidateUsbInventoryCache();
        ScheduleChange();
    }

    /// <summary>
    /// Drops the settled Fastboot session of a device a reboot command just reset, so no later operation reuses its
    /// dead USB handle.
    /// <para>丢弃重启命令刚复位的设备的已稳定 Fastboot 会话，使后续操作不会复用其已失效的 USB 句柄。</para>
    /// </summary>
    /// <param name="device">The Fastboot device that accepted the reboot. <para>接受了重启命令的 Fastboot 设备。</para></param>
    private void ReleaseSettledFastbootDevice(DetectedDevice device)
    {
        try
        {
            var endpoint = FindEndpoint(_controller.Snapshot, device, useAdbServer: false);
            if (endpoint is not null)
            {
                _controller.ReleaseSettledDeviceAsync(endpoint.Id).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"Releasing the settled Fastboot session for {device.Key} after reboot failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Reboots an EDL target with the one command its current link state accepts: a target that never reached the
    /// programmer takes the bootrom reset that boots the system, and a target already running the programmer takes
    /// the firehose power command for the requested mode.
    /// <para>用 EDL 目标当前链路状态接受的命令重启它：从未进入 programmer 的目标接受启动系统的 bootrom 复位，
    /// 已在运行 programmer 的目标接受请求模式对应的 firehose power 命令。</para>
    /// </summary>
    /// <remarks>
    /// This entry does not authorize storage writes. Recovery and Fastbootd require a separate confirmed path.
    /// <para>此入口不授权任何存储写入。Recovery 和 Fastbootd 必须单独确认。</para>
    /// </remarks>
    /// <param name="device">The EDL endpoint to reboot. <para>要重启的 EDL 端点。</para></param>
    /// <param name="mode">The requested boot destination. <para>请求的启动目的地。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交换。</para></param>
    /// <returns><see langword="true"/> when the target acknowledged the request.
    /// <para>目标确认该请求时为 <see langword="true"/>。</para></returns>
    private async Task<bool> RebootEdlAsync(DetectedDevice device, string mode, CancellationToken cancellationToken)
    {
        var target = mode switch
        {
            "system" => RebootOption.Reset,
            "edl" => RebootOption.ResetToEdl,
            "poweroff" => RebootOption.PowerOff,
            _ => (RebootOption?)null
        };
        if (target is not { } option)
        {
            return false;
        }

        return await RunEdlAsync(device,
            session => EdlMaintenanceOperations.RebootTargetAsync(session, option, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Switches a configured EDL endpoint to Recovery or Fastbootd. The caller approves the exact LUN and
    /// inclusive sector range; the normal reboot API never authorizes writes.
    /// <para>将已配置的 EDL 端点切换到 Recovery 或 Fastbootd。调用方必须确认确切的 LUN 和起止扇区；常规重启接口不授权写入。</para>
    /// </summary>
    /// <returns>Null for cancellation, false for an unsafe precondition, true for an acknowledged reset.
    /// <para>取消返回空值；不符合安全条件返回假；复位收到确认返回真。</para></returns>
    internal async Task<bool?> RebootEdlWithControlAsync(DetectedDevice device, EdlRebootTarget target,
        Func<int, long, long, Task<bool>> confirm, CancellationToken cancellationToken = default)
    {
        if (device.Protocol != DeviceProtocolKind.Edl || device.EdlProtocol != EdlProtocolState.Firehose ||
            target is not (EdlRebootTarget.Recovery or EdlRebootTarget.Fastbootd))
        {
            return false;
        }

        var attempted = false;
        var result = await RunEdlAsync<bool?>(device, async session =>
        {
            if (attempted)
            {
                throw new IOException("Refusing to replay an EDL boot-control operation after a reconnect.");
            }

            if (!session.IsConfigured || session.Backend != EdlDownloadBackend.Firehose ||
                session.ProtocolState != EdlProtocolState.Firehose || session.VendorAuthenticationRequired ||
                session.Firehose is not { } firehose || session.Capabilities is not { RequiresReconnect: false } capabilities)
            {
                return false;
            }

            attempted = true;
            IReadOnlyList<FirehoseGptSnapshot> snapshots;
            if (capabilities.StorageType == FirehoseStorageType.Emmc)
            {
                snapshots = [await firehose.ReadGptAsync(0, cancellationToken).ConfigureAwait(false)];
            }
            else if (capabilities.StorageType == FirehoseStorageType.Ufs)
            {
                var scan = await EdlMaintenanceOperations.ScanLunsAsync(session, null, null, cancellationToken)
                    .ConfigureAwait(false);
                if (scan.Stopped || scan.Skipped.Count != 0)
                {
                    return false;
                }

                snapshots = scan.Snapshots;
            }
            else
            {
                return false;
            }

            var matches = snapshots.SelectMany(snapshot => snapshot.Table.Partitions,
                (snapshot, entry) => (Snapshot: snapshot, Entry: entry))
                .Where(item => string.Equals(item.Entry.Name, "misc", StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if (matches.Length != 1)
            {
                return false;
            }

            var (snapshot, entry) = matches[0];
            var geometry = snapshot.Geometry;
            var lun = geometry.PhysicalPartitionNumber;
            const int length = EdlModeSwitchPlanner.ControlImageBytes;
            if (!EdlModeSwitchPlanner.TryGetControlRange(geometry, entry, out var start, out var count))
            {
                return false;
            }

            var last = checked(start + count - 1);
            var existing = new byte[length];
            using var output = new MemoryStream(existing, writable: true);
            var read = await firehose.ReadPartitionToStreamAsync(output, start, count, "misc", lun,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!read.DeviceAcknowledged || read.BytesWritten != length || output.Position != length ||
                !EdlModeSwitchPlanner.TryApplyControlFields(EdlModeSwitchPlanner.CreateControlImage(target), target, existing))
            {
                return false;
            }

            if (!await confirm(lun, start, last).ConfigureAwait(false))
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var written = await EdlMaintenanceOperations.WriteBootloaderControlAndResetAsync(session, existing, lun,
                cancellationToken, snapshot).ConfigureAwait(false);
            if (!written.ResetAcknowledged)
            {
                throw new IOException($"EDL misc written, reset not acknowledged: {written.PowerStatus}.");
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
        if (result == true)
        {
            RefreshAfterModeSwitch();
        }

        return result;
    }

    /// <summary>
    /// Queries the ADB device state (adb server preferred; direct handshake when the server connection is refused).
    /// <para>查询 ADB 设备状态（优先 adb server；不可达时通过直连握手确认状态）。</para>
    /// </summary>
    /// <param name="serial">The serial of the ADB target to query.<para>要查询的 ADB 目标序列号。</para></param>
    /// <param name="cancellationToken">Cancels the state query.<para>取消状态查询。</para></param>
    /// <returns>The lower-case device state, or <c>unknown</c>.<para>小写的设备状态，未知时为 <c>unknown</c>。</para></returns>
    public async Task<string> GetAdbStateAsync(string serial, CancellationToken cancellationToken = default)
    {
        if (DebugBridgeRoute.UseAdbServer())
        {
            var match = ListAdbServerTargets()
                .FirstOrDefault(target => string.Equals(target.Serial, serial, StringComparison.Ordinal));
            if (match is not null) return match.State.ToLowerInvariant();
        }
        var targets = Scan().Where(d => d.Protocol == DeviceProtocolKind.Adb &&
            string.Equals(d.Serial, serial, StringComparison.Ordinal)).Take(2).ToArray();
        if (targets.Length != 1 || targets[0].Key.StartsWith("adb:", StringComparison.Ordinal))
            return "unknown";
        var target = targets[0];
        try
        {
            return await RunAdbAsync(target,
                session => Task.FromResult(session.IsConnected ? "device" : "unknown"),
                cancellationToken).ConfigureAwait(false);
        }
        catch { return "unknown"; }
    }

    /// <summary>
    /// Streams logcat through adb server when available, otherwise through direct USB.
    /// <para>优先通过 adb server 读取 logcat，否则使用 USB 直连；流结束或取消时完成。</para>
    /// </summary>
}