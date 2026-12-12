using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using UotanStudio.Mcp.Resources;
using UotanStudio.Mcp.Tools;

namespace UotanStudio.Mcp;

/// <summary>
/// Assembles and runs the UotanStudio MCP server over stdio.
/// <para>组装并运行基于 stdio 的 UotanStudio MCP 服务器。</para>
/// Tools are registered explicitly via <see cref="McpServerTool.Create(Delegate, McpServerToolCreateOptions)"/>
/// instead of attribute reflection, keeping the registration path trim/AOT friendly and letting
/// flashing tools be gated behind <c>--allow-flash</c> at startup.
/// <para>工具通过 <see cref="McpServerTool.Create(Delegate, McpServerToolCreateOptions)"/> 显式注册
/// 而非特性反射，保持裁剪/AOT 友好，并允许刷写类工具在启动时按 <c>--allow-flash</c> 门控。</para>
/// </summary>
public sealed class McpServerHost
{
    /// <summary>
    /// Assembles the host from parsed launch config, building the matching path sandbox.
    /// <para>由解析后的启动配置组装宿主，并构建对应的路径沙箱。</para>
    /// </summary>
    /// <param name="config">Sandbox root and flash gate for this run. <para>本次运行的沙箱根目录与刷写门控。</para></param>
    /// <param name="deviceManager">Device gateway used by device tools; <see langword="null"/> selects the standalone gateway that owns device access without the desktop host.
    /// <para>设备工具使用的设备网关；为 <see langword="null"/> 时使用在无桌面宿主下自行持有设备访问的独立网关。</para></param>
    public McpServerHost(McpServerConfig config, IDeviceManagerGateway? deviceManager = null)
        : this(new McpServerComposition
        {
            Sandbox = new PathSandbox((config ?? throw new ArgumentNullException(nameof(config))).RootDirectory),
            AllowFlash = config.AllowFlash,
            DeviceManager = deviceManager
        })
    {
    }

    /// <summary>
    /// Assembles a host with a delivery tool-preparation provider; the provider is the public
    /// <see cref="UotanStudio.Pipeline.Delivery.IDeliveryTools"/> contract.
    /// <para>组装带交付工具准备提供器的宿主；提供器使用公共的 <see cref="UotanStudio.Pipeline.Delivery.IDeliveryTools"/> 契约。</para>
    /// </summary>
    /// <param name="config">Sandbox root and flash gate for this run. <para>本次运行的沙箱根目录与刷写门控。</para></param>
    /// <param name="deviceManager">Device gateway used by device tools. <para>设备工具使用的设备网关。</para></param>
    /// <param name="deliveryTools">Tool-preparation provider enabling <c>delivery_build</c> on this host only.
    /// <para>仅对本宿主启用 <c>delivery_build</c> 的工具准备提供器。</para></param>
    /// <param name="signingKeys">Signing key provider used by <c>delivery_build</c>; <see langword="null"/> keeps signed plans failing honestly.
    /// <para><c>delivery_build</c> 使用的签名密钥供应器；为 <see langword="null"/> 时签名计划如实失败。</para></param>
    public McpServerHost(McpServerConfig config, IDeviceManagerGateway? deviceManager,
        Func<UotanStudio.Pipeline.Delivery.IDeliveryTools?>? deliveryTools,
        Func<UotanStudio.Pipeline.Delivery.IDeliverySigningKeyProvider?>? signingKeys = null)
        : this(new McpServerComposition
        {
            Sandbox = new PathSandbox((config ?? throw new ArgumentNullException(nameof(config))).RootDirectory),
            AllowFlash = config.AllowFlash,
            DeviceManager = deviceManager,
            DeliveryTools = deliveryTools,
            SigningKeys = signingKeys
        })
    {
    }

    /// <summary>Assembles the host from an existing sandbox plus flash gate, so the HTTP exposure path registers exactly the same tool set.
    /// <para>用现成的沙箱与刷写门控组装宿主，供 HTTP 暴露路径复用同一套工具注册。</para></summary>
    /// <param name="sandbox">Path confine shared by every file-touching tool; must not be <see langword="null"/>.
    /// <para>所有文件类工具共用的路径限制；不得为 <see langword="null"/>。</para></param>
    /// <param name="allowFlash">Registers the flashing/wiping/reboot tools when <see langword="true"/>.
    /// <para>为 <see langword="true"/> 时注册刷写、擦除、重启类工具。</para></param>
    /// <param name="deviceManager">Device gateway used by device tools; <see langword="null"/> selects the standalone gateway that owns device access without the desktop host.
    /// <para>设备工具使用的设备网关；为 <see langword="null"/> 时使用在无桌面宿主下自行持有设备访问的独立网关。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="sandbox"/> is <see langword="null"/>.
    /// <para><paramref name="sandbox"/> 为 <see langword="null"/>。</para></exception>
    public McpServerHost(PathSandbox sandbox, bool allowFlash, IDeviceManagerGateway? deviceManager = null)
        : this(new McpServerComposition
        {
            Sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox)),
            AllowFlash = allowFlash,
            DeviceManager = deviceManager
        })
    {
    }

    /// <summary>
    /// Assembles the host from one composition record; every other constructor forwards here.
    /// <para>由单个组合记录组装宿主；其余构造函数都转发到本构造函数。</para>
    /// </summary>
    /// <param name="composition">The sandbox, gate and providers this host serves.
    /// <para>本宿主使用的沙箱、门控与提供器。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="composition"/> is <see langword="null"/>.
    /// <para><paramref name="composition"/> 为 <see langword="null"/>。</para></exception>
    public McpServerHost(McpServerComposition composition)
    {
        ArgumentNullException.ThrowIfNull(composition);
        Sandbox = composition.Sandbox;
        AllowFlash = composition.AllowFlash;
        DeviceManager = composition.DeviceManager ?? new DeviceSessionGateway();
        DeliveryTools = composition.DeliveryTools;
        SigningKeys = composition.SigningKeys;
        Projects = composition.Projects;
        FlashExecution = composition.FlashExecution;
        Ui = composition.Ui;
    }

    private IDeviceManagerGateway DeviceManager { get; }

    /// <summary>
    /// Assembles a host from an existing sandbox, gate, device gateway and delivery tool-preparation
    /// provider; the provider is the public <see cref="UotanStudio.Pipeline.Delivery.IDeliveryTools"/> contract.
    /// <para>用现成沙箱、门控、设备网关与交付工具准备提供器组装宿主；提供器使用公共的
    /// <see cref="UotanStudio.Pipeline.Delivery.IDeliveryTools"/> 契约。</para>
    /// </summary>
    /// <param name="sandbox">Path confine shared by every file-touching tool. <para>所有文件类工具共用的路径限制。</para></param>
    /// <param name="allowFlash">Registers the flashing/wiping/reboot tools when <see langword="true"/>. <para>为 <see langword="true"/> 时注册刷写、擦除、重启类工具。</para></param>
    /// <param name="deviceManager">Device gateway used by device tools. <para>设备工具使用的设备网关。</para></param>
    /// <param name="deliveryTools">Tool-preparation provider enabling <c>delivery_build</c> on this host only.
    /// <para>仅对本宿主启用 <c>delivery_build</c> 的工具准备提供器。</para></param>
    /// <param name="signingKeys">Signing key provider used by <c>delivery_build</c>; <see langword="null"/> keeps signed plans failing honestly.
    /// <para><c>delivery_build</c> 使用的签名密钥供应器；为 <see langword="null"/> 时签名计划如实失败。</para></param>
    public McpServerHost(PathSandbox sandbox, bool allowFlash, IDeviceManagerGateway? deviceManager,
        Func<UotanStudio.Pipeline.Delivery.IDeliveryTools?>? deliveryTools,
        Func<UotanStudio.Pipeline.Delivery.IDeliverySigningKeyProvider?>? signingKeys = null)
        : this(new McpServerComposition
        {
            Sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox)),
            AllowFlash = allowFlash,
            DeviceManager = deviceManager,
            DeliveryTools = deliveryTools,
            SigningKeys = signingKeys
        })
    {
    }

    /// <summary>
    /// This host's delivery tool-preparation provider; visible only to this assembly and the granted
    /// desktop host because its payload type is a delivery-project internal contract.
    /// <para>本宿主的交付工具准备提供器；只对本程序集与经授权的桌面宿主可见。</para>
    /// </summary>
    /// <value>The provider supplied at construction, or <see langword="null"/>. <para>构造时给出的提供器，或 <see langword="null"/>。</para></value>
    internal Func<UotanStudio.Pipeline.Delivery.IDeliveryTools?>? DeliveryTools { get; private set; }

    /// <summary>
    /// <para>本宿主的交付签名密钥供应器，决定 <c>delivery_build</c> 能否产出签名输出。</para>
    /// This host's delivery signing key provider, deciding whether <c>delivery_build</c> can produce signed output.</summary>
    /// <value>The provider supplied at construction, or <see langword="null"/>. <para>构造时给出的供应器，或 <see langword="null"/>。</para></value>
    internal Func<UotanStudio.Pipeline.Delivery.IDeliverySigningKeyProvider?>? SigningKeys { get; private set; }

    /// <summary>This host's open project session port; <see langword="null"/> keeps project actions on snapshots.
    /// <para>本宿主的活动工程会话端口；为 <see langword="null"/> 时工程动作仍走快照。</para></summary>
    internal IProjectSessionGateway? Projects { get; private set; }

    /// <summary>This host's real device writer for executed flash plans; <see langword="null"/> keeps execution honest-failing.
    /// <para>本宿主已执行刷写计划所用的真实设备写入器；为 <see langword="null"/> 时执行如实失败。</para></summary>
    internal IFlashExecutionGateway? FlashExecution { get; private set; }

    /// <summary>This host's desktop UI bridge; <see langword="null"/> in headless runs.
    /// <para>本宿主的桌面界面桥；无头运行时为 <see langword="null"/>。</para></summary>
    internal IMcpUiBridge? Ui { get; private set; }

    /// <summary>Gets the sandbox all file-touching tools share. <para>所有文件工具共享的沙箱。</para></summary>
    /// <value>The instance built for this run, used to resolve and confine every client-supplied path.
    /// <para>本次运行所构建的实例，用于解析并限制客户端给出的所有路径。</para></value>
    public PathSandbox Sandbox { get; }

    /// <summary>Gets a value indicating whether flashing/wiping/reboot tools are registered.
    /// <para>获取是否注册刷写、擦除、重启类工具。</para></summary>
    /// <value><see langword="true"/> when this host also exposes device-mutating tools.
    /// <para>为该宿主同时暴露改动设备的工具时为 <see langword="true"/>。</para></value>
    public bool AllowFlash { get; }

    /// <summary>
    /// Builds the MCP meta-tools exposed to clients. Internal actions are discoverable via
    /// <c>search_actions</c> and invocable via <c>execute_action</c>.
    /// <para>构建暴露给客户端的 MCP 元工具。内部动作可通过 <c>search_actions</c> 发现，并通过 <c>execute_action</c> 调用。</para>
    /// </summary>
    /// <returns>The meta-tool list for the current host configuration. <para>当前宿主配置的元工具列表。</para></returns>
    public IReadOnlyList<McpServerTool> BuildTools() => BuildMetaTools(BuildActionRegistry());

    /// <summary>
    /// Builds the internal action registry for the current host configuration.
    /// <para>为当前宿主配置构建内部动作注册表。</para>
    /// </summary>
    /// <returns>Action registry containing catalog actions and internal flow actions. <para>包含目录动作与内部流程动作的动作注册表。</para></returns>
    internal McpActionRegistry BuildActionRegistry()
    {
        var artifacts = new McpArtifactStore(Sandbox);
        var context = new PluginToolContext(Sandbox, DeviceManager, DeliveryTools, SigningKeys, AllowFlash, artifacts,
            Projects, FlashExecution, Ui);
        return new McpActionRegistry(context);
    }

    /// <summary>
    /// Builds meta-tools from a prepared action registry.
    /// <para>从已准备的动作注册表构建元工具。</para>
    /// </summary>
    internal static IReadOnlyList<McpServerTool> BuildMetaTools(McpActionRegistry registry) =>
    [
        McpMetaToolFactory.CreateSearchActions(registry),
        McpMetaToolFactory.CreateExecuteAction(registry, registry.Artifacts),
    ];

    /// <summary>
    /// Builds the resource collection every transport shares, so a client can inspect containers,
    /// images and filesystem entries without asking a tool to unpack them first.
    /// <para>构建各传输共用的资源集合，让客户端无需先调用解包工具即可检查容器、镜像与文件系统条目。</para>
    /// </summary>
    /// <returns>Resources and resource templates confined to <see cref="Sandbox"/>. <para>限制在 <see cref="Sandbox"/> 内的资源与资源模板。</para></returns>
    public IReadOnlyList<McpServerResource> BuildResources() => ContainerResourceFactory.CreateResources(Sandbox);

    /// <summary>
    /// Gets the sink installed when a transport injects none: every call, including its request and
    /// response payload, reaches the process trace writer, so observation is on by default.
    /// <para>传输未注入时安装的接收端：每次调用连同入报文与出报文都写入进程追踪写入器，因此观察默认开启。</para>
    /// </summary>
    /// <value>The process-wide fallback sink. <para>进程级兜底接收端。</para></value>
    internal static IMcpToolCallAudit DefaultAudit { get; } =
        new DelegateMcpToolCallAudit(static (line, success) => McpServerHost.Trace(line, success));

    /// <summary>
    /// Writes one audit line to standard error, which is the only sink available to a stdio server without
    /// corrupting its protocol channel; standard output carries MCP traffic and must stay clean.
    /// <para>把一条审计行写入标准错误，这是 stdio 服务器唯一可用且不污染协议通道的接收端；
    /// 标准输出承载 MCP 流量，必须保持干净。</para>
    /// </summary>
    /// <param name="line">The formatted audit line. <para>格式化后的审计行。</para></param>
    /// <param name="success">Whether the call reported success. <para>调用是否报告成功。</para></param>
    internal static void Trace(string line, bool success)
    {
        try
        {
            Console.Error.WriteLine(success ? "[mcp] " + line : "[mcp] ! " + line);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Builds the server options every transport (stdio, HTTP) shares, with the process fallback sink.
    /// <para>构建各传输（stdio、HTTP）共用的服务器选项，并使用进程兜底接收端。</para></summary>
    internal static McpServerOptions CreateOptions(IReadOnlyList<McpServerTool> tools) => CreateOptions(tools, null, audit: null);
    /// <summary>
    /// Builds the shared server options, declaring the resources capability when resources are supplied.
    /// <para>构建各传输共用的服务器选项，并在给出资源时同时声明 Resources 能力。</para>
    /// </summary>
    /// <param name="tools">Tool set for this host. <para>本次宿主的工具集合。</para></param>
    /// <param name="resources">Resource collection for this host; <see langword="null"/> keeps the server tools-only.
    /// <para>本次宿主的资源集合；为 <see langword="null"/> 时服务器仍只暴露工具。</para></param>
    /// <param name="audit">Sink observing every served tool call; <see langword="null"/> installs the process fallback sink,
    /// so tool traffic is traced by default. <para>观察每次工具调用的接收端；为 <see langword="null"/> 时安装进程兜底接收端，
    /// 因此默认会记录工具流量。</para></param>
    /// <returns>The options passed to <see cref="McpServer.Create"/>. <para>传给 <see cref="McpServer.Create"/> 的选项。</para></returns>
    internal static McpServerOptions CreateOptions(
        IReadOnlyList<McpServerTool> tools,
        IReadOnlyList<McpServerResource>? resources,
        IMcpToolCallAudit? audit) => CreateOptions(tools, resources, McpToolCallAuditFilter.Create(audit ?? DefaultAudit));

    /// <summary>
    /// Builds the shared server options around an already built call-tool filter, so a transport that must apply the
    /// same pipeline for every session shares the filter instance instead of rebuilding it per session.
    /// <para>围绕已构建好的工具调用过滤器构建共用服务器选项，使每个会话都必须套用同一流水线的传输共享该过滤器实例，
    /// 而不必按会话重建。</para>
    /// </summary>
    /// <param name="tools">Tool set for this host. <para>本次宿主的工具集合。</para></param>
    /// <param name="resources">Resource collection for this host; <see langword="null"/> keeps the server tools-only.
    /// <para>本次宿主的资源集合；为 <see langword="null"/> 时服务器仍只暴露工具。</para></param>
    /// <param name="callToolFilter">Filter installed at the head of the call-tool pipeline; <see langword="null"/> leaves
    /// the pipeline unfiltered. <para>安装在工具调用流水线头部的过滤器；为 <see langword="null"/> 时流水线不加过滤器。</para></param>
    /// <returns>The options passed to <see cref="McpServer.Create"/>. <para>传给 <see cref="McpServer.Create"/> 的选项。</para></returns>
    internal static McpServerOptions CreateOptions(
        IReadOnlyList<McpServerTool> tools,
        IReadOnlyList<McpServerResource>? resources,
        McpRequestFilter<CallToolRequestParams, CallToolResult>? callToolFilter)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "uotanstudio",
                Version = McpProductInfo.Version
            },
            ToolCollection = [.. tools],
            ServerInstructions = "UotanStudio firmware workbench. Read structure with resources before "
                + "calling tools: uotan://container/{path}/entries and uotan://filesystem/{path}/entries "
                + "list inner partitions, ZIP members and filesystem entries without extracting, and "
                + "uotan://image/{path}/metadata reports format headers only. Tools then act on those "
                + "names: unpack_firmware/pack_firmware convert whole images, extract_container_entries "
                + "writes selected entries, delivery_* build flashable outputs, and ota_* patch or rebuild "
                + "OTA ZIPs. Every client-supplied path is confined to the advertised sandbox root, "
                + "failures set isError with the underlying cause in the text, and long operations report "
                + "notifications/progress and honor cancellation."
        };

        if (resources is { Count: > 0 })
        {
            options.ResourceCollection = [.. resources];
            options.Capabilities = new ServerCapabilities
            {
                Resources = new ResourcesCapability { ListChanged = false, Subscribe = false }
            };
        }

        if (callToolFilter is not null)
        {
            options.Filters.Request.CallToolFilters = [callToolFilter];
        }

        return options;
    }

    /// <summary>
    /// Runs the server until the client closes the stdio connection or cancellation fires.
    /// <para>运行服务器，直到客户端关闭 stdio 连接或取消触发。</para>
    /// </summary>
    /// <param name="cancellationToken">Stops the message loop; the transport and registered tools are left to unwind.
    /// <para>停止消息循环；传输与已注册工具由其自行收敛。</para></param>
    /// <param name="audit">Sink observing every tool call the stdio server serves; <see langword="null"/> installs the
    /// process fallback sink, so calls are still traced.
    /// <para>观察 stdio 服务器所处理工具调用的接收端；为 <see langword="null"/> 时安装进程兜底接收端，调用仍会被记录。</para></param>
    /// <returns>A task that completes when the stdio session ends. <para>stdio 会话结束时完成的任务。</para></returns>
    public async Task RunAsync(CancellationToken cancellationToken, IMcpToolCallAudit? audit = null)
    {
        var options = CreateOptions(BuildTools(), BuildResources(), audit);

        var server = McpServer.Create(
            new StdioServerTransport("uotanstudio"),
            options);

        await server.RunAsync(cancellationToken).ConfigureAwait(false);
    }
}