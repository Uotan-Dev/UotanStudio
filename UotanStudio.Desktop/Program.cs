using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Logging;
using Avalonia.Media;
using Dock.Settings;
using UotanStudio.Build;
using UotanStudio.Fonts;
using UotanStudio.Services;

namespace UotanStudio.Desktop;

sealed class Program
{
    /// <summary>
    /// Process entry point that dispatches the startup mode.
    /// <para>进程入口，分发启动模式。</para>
    /// </summary>
    /// <param name="args">
    /// Launch arguments selecting a helper, terminal, MCP mode or desktop session.
    /// <para>启动参数，用于选择辅助进程、终端、MCP 模式或桌面会话。</para>
    /// </param>
    /// <returns>
    /// The exit code of the selected helper, terminal bridge or MCP CLI; 1 on device shell failure; otherwise 0.
    /// <para>辅助进程、终端桥或 MCP 命令行的退出码；设备 shell 失败时返回 1，其余正常结束时返回 0。</para>
    /// </returns>
    [STAThread]
    public static int Main(string[] args)
    {
        var startupWatch = Stopwatch.StartNew();
        EnableSatoriLowLatency();
        if (Services.Devices.UsbDriverElevatedCommand.IsRequested(args))
        {
            return Services.Devices.UsbDriverElevatedCommand.Run(args);
        }

        if (Services.FileAssociationElevatedCommand.IsRequested(args))
        {
            return Services.FileAssociationElevatedCommand.Run(args);
        }

        if (global::UotanStudio.DD.Writing.FlashJobChild.IsRequested(args))
        {
            return global::UotanStudio.DD.Writing.FlashJobChild.Run(args);
        }

        if (Services.Terminal.TerminalCliBridgeClient.IsRequested(args))
        {
            return Services.Terminal.TerminalCliBridgeClient.Run(args);
        }

        var migrationWatch = Stopwatch.StartNew();
        Services.AppPaths.MigrateLegacyLocations();
        var migrationMilliseconds = migrationWatch.ElapsedMilliseconds;
        var settings = Services.SettingsPersistenceService.Instance.LoadSettings();
        var settingsMilliseconds = migrationWatch.ElapsedMilliseconds - migrationMilliseconds;
        Comm.DeviceCommunicationConfiguration.Current = settings.DeviceCommunication;
        LogService.Instance.ConfigureFileLogging(Services.AppPaths.Logs);
        LogService.Instance.Write(LogLevel.Debug, "Startup",
            $"[cold-start] Program.Main entry +{ProcessStartOffsetMilliseconds()} ms from process creation; " +
            $"log ready {startupWatch.ElapsedMilliseconds} ms after entry " +
            $"(migrate {migrationMilliseconds} ms, settings {settingsMilliseconds} ms, GC latency {GCSettings.LatencyMode}).");
        LogService.Instance.Write(LogLevel.Info, "App",
            $"UotanStudio version {BuildInfo.Version} (commit {BuildInfo.CommitShort}).");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => LogService.Instance.FlushFileLog();

        if (args is ["--managed-device-shell", var protocolName, var serial])
        {
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            var output = Console.OpenStandardOutput();
            void Report(string text)
            {
                try
                {
                    var line = System.Text.Encoding.UTF8.GetBytes(text + "\r\n");
                    output.Write(line, 0, line.Length);
                    output.Flush();
                }
                catch (IOException) { }
            }

            try
            {
                Report($"[UotanStudio] Opening the {protocolName} shell for {serial}.");
                if (!Enum.TryParse<Services.Devices.DeviceProtocolKind>(protocolName, out var protocol) ||
                    protocol is not (Services.Devices.DeviceProtocolKind.Adb or
                        Services.Devices.DeviceProtocolKind.Hdc))
                    throw new ArgumentException("An ADB or HDC protocol is required.");
                using var manager = Services.Devices.DeviceMonitorService.Create();
                Report("[UotanStudio] Resolving the target; a full device scan runs in this process.");
                var target = manager.Scan().SingleOrDefault(candidate => candidate.Protocol == protocol &&
                    string.Equals(candidate.Serial, serial, StringComparison.Ordinal))
                    ?? throw new IOException("The selected server target is no longer available.");
                Report("[UotanStudio] Target resolved; opening the interactive shell.");
                manager.RunInteractiveShellAsync(target, Console.OpenStandardInput(), output, cts.Token)
                    .GetAwaiter().GetResult();
                return 0;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return 0; }
            catch (Exception error)
            {
                Report("[UotanStudio] The device shell could not be opened: " + error.Message);
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        if (Mcp.McpCliRunner.IsRequested(args))
        {
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            return Mcp.McpCliRunner.RunAsync(args, cts.Token).GetAwaiter().GetResult();
        }

        if (Mcp.McpLauncher.IsHeadlessRequested(args))
        {
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            try
            {
                Mcp.McpLauncher.RunHeadlessAsync(args, cts.Token, Services.Mcp.McpToolCallLog.Instance).GetAwaiter().GetResult();
                return 0;
            }
            catch (OperationCanceledException)
            {
                return 0;
            }
        }

        if (Mcp.McpLauncher.IsCompanionRequested(args))
        {
            var companionRoot = HasMcpRoot(args)
                ? null
                : settings.McpExposeRootDirectory?.Trim() ?? string.Empty;
            _ = Task.Run(() => Mcp.McpLauncher.RunCompanionAsync(
                args, new Services.Mcp.DesktopDeviceManagerGateway(),
                () => new Services.Delivery.DeliveryKeyProvider(),
                audit: Services.Mcp.McpToolCallLog.Instance,
                sandboxRoot: companionRoot,
                projects: new Services.Mcp.DesktopProjectSessionGateway(),
                flashExecution: new Services.Mcp.DesktopFlashExecutionGateway(),
                ui: new Services.Ui.Mcp.DesktopMcpUiBridge()));
        }

        var mirrorFlag = Array.IndexOf(args, "--open-screen-mirror");
        if (mirrorFlag >= 0 && mirrorFlag + 1 < args.Length)
        {
            App.StartupScreenMirrorSerial = args[mirrorFlag + 1];
        }

        App.StartupFiles = [.. args.Where(File.Exists)];

        if (!Mcp.McpLauncher.IsCompanionRequested(args))
        {
            var hasForwardedLaunch = App.StartupFiles.Length > 0 ||
                !string.IsNullOrWhiteSpace(App.StartupScreenMirrorSerial);
            var relay = hasForwardedLaunch
                ? Services.Launch.DesktopInstanceRelay.Start(App.StartupFiles, App.StartupScreenMirrorSerial)
                : Services.Launch.DesktopInstanceRelay.StartPrimary();
            if (relay is null && hasForwardedLaunch)
            {
                return 0;
            }

            App.PrimaryInstanceRelay = relay;
        }

        var appBuilder = BuildAvaloniaApp(settings);
        LogService.Instance.Write(LogLevel.Debug, "Startup",
            $"[cold-start] Program.Main builder configured at {startupWatch.ElapsedMilliseconds} ms.");
        appBuilder.StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>
    /// Enables low-latency collection when the low-latency collector is active, unless an explicit runtime latency override is
    /// present in the environment.
    /// <para>使用低延迟垃圾回收器时默认开启低延迟回收，但保留环境变量中的显式运行时延迟设置。</para>
    /// </summary>
    private static void EnableSatoriLowLatency()
    {
        if (!GC.GetConfigurationVariables().ContainsKey("SatoriGC") ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_GCLatencyMode")))
        {
            return;
        }

        GCSettings.LatencyMode = GCLatencyMode.LowLatency;
    }

    /// <summary>
    /// Returns how long the process has existed before the entry point ran, or -1 when the platform does not
    /// allow reading the creation time. Used only by the cold-start diagnostics.
    /// <para>返回入口点运行前进程已存在的时间；平台不允许读取创建时间时返回 -1。仅供冷启动诊断使用。</para>
    /// </summary>
    private static long ProcessStartOffsetMilliseconds()
    {
        try
        {
            return (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }

    /// <summary>
    /// Reports whether the launch arguments carry an explicit MCP sandbox root.
    /// <para>报告启动参数是否携带显式的 MCP 沙箱根目录。</para>
    /// </summary>
    /// <param name="args">Launch arguments. <para>启动参数。</para></param>
    /// <returns><see langword="true"/> when any argument equals <c>--mcp-root</c>.
    /// <para>任一参数等于 <c>--mcp-root</c> 时为 <see langword="true"/>。</para></returns>
    private static bool HasMcpRoot(string[] args) => Array.Exists(args,
        static argument => string.Equals(argument, "--mcp-root", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Configures and returns the UI framework application builder using the persisted rendering preferences.
    /// <para>使用持久化的渲染偏好配置并返回 UI 框架应用构建器。</para>
    /// </summary>
    /// <returns>The configured UI <see cref="AppBuilder"/>. <para>配置完成的 UI 框架 <see cref="AppBuilder"/>。</para></returns>
    public static AppBuilder BuildAvaloniaApp()
        => BuildAvaloniaApp(Services.SettingsPersistenceService.Instance.LoadSettings());

    /// <summary>
    /// Configures and returns the UI framework application builder from the supplied settings.
    /// <para>根据给定的设置配置并返回 UI 框架应用构建器。</para>
    /// </summary>
    /// <param name="settings">
    /// Persisted settings supplying the rendering preferences.
    /// <para>提供渲染偏好的持久化设置。</para>
    /// </param>
    /// <returns>The configured UI <see cref="AppBuilder"/>. <para>配置完成的 UI 框架 <see cref="AppBuilder"/>。</para></returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="settings"/> is null.
    /// <para>当 <paramref name="settings"/> 为 null 时抛出。</para>
    /// </exception>
    public static AppBuilder BuildAvaloniaApp(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect();
        builder = ApplyWindowingBackend(builder);
        builder = ApplyRenderingPreferences(builder, settings);
        builder = builder
            .With(new FontManagerOptions
            {
                DefaultFamilyName = BundledFont.DefaultReference
            })
            .WithDockSettings(new DockSettingsOptions
            {
                CommandBarMergingEnabled = true,
                CommandBarMergingScope = DockCommandBarMergingScope.ActiveDocument
            });

        Logger.Sink = new FilteredTraceLogSink();
        return builder;
    }

    /// <summary>
    /// Selects the native Wayland windowing backend on Linux when a compositor is reachable, keeping the X11
    /// backend otherwise.
    /// <para>Linux 上在可连接合成器时选择原生 Wayland 窗口后端，否则保持 X11 后端。</para>
    /// </summary>
    /// <param name="builder">The application builder being configured.<para>正在配置的应用构建器。</para></param>
    /// <returns>The builder carrying the windowing backend.<para>携带窗口后端的构建器。</para></returns>
    private static AppBuilder ApplyWindowingBackend(AppBuilder builder) =>
        OperatingSystem.IsLinux() ? UseLinuxWayland(builder) : builder;

    /// <summary>
    /// Enables Wayland with an X11 fallback. The platform types stay in this non-inlined method so the NativeAOT
    /// trimmer removes the Wayland assemblies from Windows and macOS publishes.
    /// <para>启用带 X11 回退的 Wayland。平台类型留在这个非内联方法中，使 NativeAOT 裁剪器能从 Windows 与 macOS
    /// 发布中移除 Wayland 程序集。</para>
    /// </summary>
    /// <param name="builder">The application builder being configured.<para>正在配置的应用构建器。</para></param>
    /// <returns>The builder with the Linux windowing backend configured.<para>配置了 Linux 窗口后端的构建器。</para></returns>
#pragma warning disable AVALONIA_WAYLAND_FORCE_CSD
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static AppBuilder UseLinuxWayland(AppBuilder builder) =>
        builder
            .With(new WaylandPlatformOptions { ForceDrawnDecorations = true })
            .UseWaylandWithFallback();
#pragma warning restore AVALONIA_WAYLAND_FORCE_CSD

    /// <summary>
    /// Requests the Vulkan rendering backend when the persisted force option is enabled, falling back to software
    /// rendering when the platform or driver cannot provide it.
    /// <para>持久化的强制选项启用时请求 Vulkan 渲染后端；平台或驱动无法提供时回退到软件渲染。</para>
    /// </summary>
    /// <param name="builder">The application builder being configured.<para>正在配置的应用构建器。</para></param>
    /// <param name="settings">The persisted settings.<para>持久化设置。</para></param>
    /// <returns>The builder carrying the platform options.<para>携带平台选项的构建器。</para></returns>
    private static AppBuilder ApplyRenderingPreferences(AppBuilder builder, AppSettings settings)
    {
        if (!settings.ForceVulkanRenderingBackend)
        {
            return builder;
        }

        return OperatingSystem.IsWindows() ? ApplyWindowsVulkanRendering(builder)
            : OperatingSystem.IsLinux() ? ApplyX11VulkanRendering(builder)
            : builder;
    }

    /// <summary>
    /// Applies the Win32 Vulkan rendering modes with a software fallback.
    /// <para>应用带软件兜底的 Win32 Vulkan 渲染模式。</para>
    /// </summary>
    /// <param name="builder">The application builder being configured.<para>正在配置的应用构建器。</para></param>
    /// <returns>The configured builder.<para>配置完成的构建器。</para></returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static AppBuilder ApplyWindowsVulkanRendering(AppBuilder builder) =>
        builder.With(new Win32PlatformOptions
        {
            RenderingMode = [Win32RenderingMode.Vulkan, Win32RenderingMode.Software],
        });

    /// <summary>
    /// Applies the X11 Vulkan rendering modes with a software fallback, keeping the drawn window decorations.
    /// <para>应用带软件兜底的 X11 Vulkan 渲染模式，并保留自绘窗口装饰。</para>
    /// </summary>
    /// <param name="builder">The application builder being configured.<para>正在配置的应用构建器。</para></param>
    /// <returns>The configured builder.<para>配置完成的构建器。</para></returns>
#pragma warning disable AVALONIA_X11_CSD
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static AppBuilder ApplyX11VulkanRendering(AppBuilder builder) =>
        builder.With(new X11PlatformOptions
        {
            EnableDrawnDecorations = true,
            RenderingMode = [X11RenderingMode.Vulkan, X11RenderingMode.Software],
        });
#pragma warning restore AVALONIA_X11_CSD

    private sealed class FilteredTraceLogSink : ILogSink
    {
        /// <summary>Reports whether an event in this area should be recorded.<para>报告该区域的事件是否应被记录。</para></summary>
        /// <param name="level">Severity level of the event. <para>事件的严重级别。</para></param>
        /// <param name="area">Logging area of the event. <para>事件所属的日志区域。</para></param>
        /// <returns>True when the event should be written. <para>需要写入该事件时为 true。</para></returns>
        public bool IsEnabled(LogEventLevel level, string area)
        {
            if (level <= LogEventLevel.Warning && string.Equals(area, LogArea.Binding, StringComparison.Ordinal))
            {
                return false;
            }

            return level >= LogEventLevel.Warning;
        }

        /// <summary>Writes one log event to the trace listener when it passes the filter.<para>事件通过筛选时把它写入跟踪监听器。</para></summary>
        /// <param name="level">Severity level of the event. <para>事件的严重级别。</para></param>
        /// <param name="area">Logging area of the event. <para>事件所属的日志区域。</para></param>
        /// <param name="source">Source object of the event, unused here. <para>事件的来源对象，此处不使用。</para></param>
        /// <param name="messageTemplate">Message template of the event. <para>事件的消息模板。</para></param>
        public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
        {
            if (!IsEnabled(level, area))
            {
                return;
            }

            System.Diagnostics.Trace.WriteLine($"{area}: {messageTemplate}");
        }

        /// <summary>Writes one parameterised log event to the trace listener when it passes the filter.<para>带参数的事件通过筛选时把它写入跟踪监听器。</para></summary>
        /// <param name="level">Severity level of the event. <para>事件的严重级别。</para></param>
        /// <param name="area">Logging area of the event. <para>事件所属的日志区域。</para></param>
        /// <param name="source">Source object of the event, unused here. <para>事件的来源对象，此处不使用。</para></param>
        /// <param name="messageTemplate">Message template of the event. <para>事件的消息模板。</para></param>
        /// <param name="propertyValues">Values substituted into the template placeholders. <para>代入模板占位符的参数值。</para></param>
        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, object?[] propertyValues)
        {
            if (!IsEnabled(level, area))
            {
                return;
            }

            var message = propertyValues is { Length: > 0 }
                ? FormatTemplateSafely(messageTemplate, propertyValues)
                : messageTemplate;
            System.Diagnostics.Trace.WriteLine($"{area}: {message}");
        }

        /// <summary>
        /// Formats a log template, falling back to the raw template with appended values when named placeholders make indexed formatting fail.
        /// <para>格式化日志模板；当命名占位符使索引格式化失败时，回退为模板原文并追加参数值。</para>
        /// </summary>
        /// <param name="template">Message template, possibly with named placeholders. <para>可能带命名占位符的消息模板。</para></param>
        /// <param name="values">Property values referenced by the template. <para>模板引用的属性值。</para></param>
        /// <returns>The formatted message, or the template plus values on failure. <para>格式化后的消息，失败时为模板与参数值。</para></returns>
        private static string FormatTemplateSafely(string template, object?[] values)
        {
            try
            {
                return string.Format(template, values);
            }
            catch (FormatException)
            {
                return $"{template} [{string.Join(", ", values)}]";
            }
        }
    }

}