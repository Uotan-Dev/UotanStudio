using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using UotanStudio.Pipeline.Delivery;

namespace UotanStudio.Mcp.Tools;

internal static class DeliveryToolFactory
{
    internal static McpServerTool CreateDeliveryValidate(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Delivery plan JSON (DeliveryPlan schema; paths sandbox-relative or absolute inside the sandbox).")] string planJson,
             [Description("Skip source-image existence checks.")] bool skipSources = false,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => Task.FromResult(DeliveryToolHandlers.Validate(sandbox, planJson, skipSources)), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "delivery_validate",
                Description = "Validate a delivery plan (mutual exclusion of Super/Payload/Recovery "
                    + "modes, DAT/BR grouping, script names, paths) without building anything.",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    internal static McpServerTool CreateDeliveryListOutputs(PathSandbox sandbox) =>
        McpServerTool.Create(
            ([Description("Delivery plan JSON.")] string planJson,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => Task.FromResult(DeliveryToolHandlers.ListOutputs(sandbox, planJson)), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "delivery_list_outputs",
                Description = "List the output paths a delivery plan would produce and which of "
                    + "them already exist on disk.",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });

    /// <summary>
    /// Binds the delivery tool to this host’s provider. Headless sessions cannot inherit a different host’s provider.
    /// <para>将交付工具绑定到本宿主的提供器。无头会话不会继承其他宿主的提供器。</para>
    /// </summary>
    /// <param name="sandbox">The sandbox confining plan and output paths. <para>约束计划与输出路径的沙箱。</para></param>
    /// <param name="deliveryTools">This host's tool-preparation provider; when <see langword="null"/> <c>delivery_build</c> reports the capability gap.
    /// <para>本宿主的工具准备服务提供器；为 <see langword="null"/> 时 <c>delivery_build</c> 如实报告能力缺口。</para></param>
    /// <param name="signingKeys">This host's signing key provider; signed plans fail honestly when it is <see langword="null"/>.
    /// <para>本宿主的签名密钥供应器；为 <see langword="null"/> 时签名计划如实失败。</para></param>
    internal static McpServerTool CreateDeliveryBuild(
        PathSandbox sandbox,
        Func<IDeliveryTools?>? deliveryTools = null,
        Func<IDeliverySigningKeyProvider?>? signingKeys = null) =>
        McpServerTool.Create(
            ([Description("Delivery plan JSON.")] string planJson,
             [Description("Existing output file names allowed to be replaced (defaults to none).")] string[]? overwrite = null,
             IProgress<ProgressNotificationValue>? progress = null,
             CancellationToken cancellationToken = default) => ToolGuard.RunAsync(
                token => DeliveryToolHandlers.Build(sandbox, planJson, overwrite, progress, deliveryTools, signingKeys, token), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "delivery_build",
                Description = "Build the delivery output (Super/Payload/Recovery/organized files) "
                    + "from a validated delivery plan. Fails honestly when this host has no "
                    + "tool-preparation service injected. Honors request cancellation and "
                    + "emits notifications/progress when the client supplies a progress token.",
                ReadOnly = false,
                Idempotent = false,
                OpenWorld = false,
                Destructive = false
            });
}

internal static class DeliveryToolHandlers
{
    public static ToolResult Validate(PathSandbox sandbox, string planJson, bool skipSources)
    {
        var plan = ParsePlan(sandbox, planJson);
        try
        {
            DeliveryValidation.Validate(plan, sources: !skipSources);
            return new ToolResult(true, "Delivery plan is valid.");
        }
        catch (Exception ex)
        {
            return new ToolResult(false, ex.Message);
        }
    }

    public static ToolResult ListOutputs(PathSandbox sandbox, string planJson)
    {
        var plan = ParsePlan(sandbox, planJson);
        var planned = DeliveryOutputService.PlannedOutputPaths(plan).ToList();
        var existing = DeliveryOutputService.FindExistingOutputs(plan);
        return new ToolResult(true,
            $"{planned.Count} planned output path(s), {existing.Length} already exist.",
            ToolJson.Data(new DeliveryOutputsPayload(planned, existing)));
    }

    /// <summary>
    /// Runs a full delivery build through the public <see cref="DeliveryService"/> facade.
    /// <para>通过公共 <see cref="DeliveryService"/> 门面执行完整交付构建。</para>
    /// </summary>
    /// <param name="sandbox">The sandbox confining the plan's paths. <para>约束计划路径的沙箱。</para></param>
    /// <param name="planJson">The delivery plan JSON to build from. <para>待构建的交付计划 JSON。</para></param>
    /// <param name="overwrite">Existing output file names allowed to be replaced, possibly null. <para>允许覆盖的既有输出文件名，可为 null。</para></param>
    /// <param name="progress">The MCP-bound progress instance, possibly <see langword="null"/>. <para>MCP 绑定的进度实例，可能为 <see langword="null"/>。</para></param>
    /// <param name="deliveryTools">This host's tool-preparation provider; when <see langword="null"/> or empty the capability gap is reported honestly.
    /// <para>本宿主的工具准备服务提供器；为 <see langword="null"/> 或未产出实例时如实报告能力缺口。</para></param>
    /// <param name="signingKeys">This host's signing key provider; signed plans fail honestly when it is <see langword="null"/>.
    /// <para>本宿主的签名密钥供应器；为 <see langword="null"/> 时签名计划如实失败。</para></param>
    /// <param name="cancellationToken">Token cancelling the in-flight build or tool download. <para>取消进行中构建或工具下载的令牌。</para></param>
    /// <returns>An envelope summarizing the produced output paths. <para>描述产出路径数量的结果信封。</para></returns>
    /// <exception cref="OperationCanceledException">Rethrown when the client requests cancellation during the build so <see cref="ToolGuard"/> maps it to a cancellation result.
    /// <para>客户端在构建中请求取消时重新抛出，交由 <see cref="ToolGuard"/> 映射为取消结果。</para></exception>
    public static async Task<ToolResult> Build(
        PathSandbox sandbox, string planJson, string[]? overwrite,
        IProgress<ProgressNotificationValue>? progress, Func<IDeliveryTools?>? deliveryTools,
        Func<IDeliverySigningKeyProvider?>? signingKeys, CancellationToken cancellationToken)
    {
        if (deliveryTools?.Invoke() is null)
        {
            return new ToolResult(false,
                "Delivery build requires a tool-preparation service (IDeliveryTools), which is "
                + "only injected when UotanStudio runs with its desktop host. Use delivery_validate "
                + "and delivery_list_outputs instead, or launch the companion mode.");
        }

        var plan = ParsePlan(sandbox, planJson);
        var confinedPlanJson = JsonSerializer.Serialize(plan, DeliveryJsonContext.Default.DeliveryPlan);
        var overwriteSet = overwrite is { Length: > 0 } ? new HashSet<string>(overwrite) : null;
        try
        {
            using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            var outputs = await new DeliveryService(httpClient, signingKeys: signingKeys?.Invoke())
                .BuildAsync(confinedPlanJson, overwriteSet, ToBuildProgress(progress), cancellationToken)
                .ConfigureAwait(false);
            return new ToolResult(true,
                $"Delivery build produced {outputs.Count} output path(s).",
                ToolJson.Data(outputs.ToArray()));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ToolResult(false, ex.Message);
        }
    }

    /// <summary>
    /// Parses a plan from JSON and confines its paths to the sandbox.
    /// <para>解析计划 JSON 并把其中的路径限制到沙箱内。</para>
    /// </summary>
    private static DeliveryPlan ParsePlan(PathSandbox sandbox, string planJson)
        => DeliveryPlanJson.ParseConfinedPlan(sandbox, planJson);

    /// <summary>
    /// Converts the protocol progress sink into the facade's typed progress sink; without a progress token
    /// this returns <see langword="null"/> so backing implementations skip reporting overhead.
    /// <para>把协议进度目标转为交付门面的强类型进度接收端；没有进度令牌时返回 <see langword="null"/>，
    /// 底层实现因此不会消耗上报开销。</para>
    /// </summary>
    /// <param name="progress">The MCP-bound progress instance, possibly <see langword="null"/>. <para>MCP 绑定的进度实例，可能为 <see langword="null"/>。</para></param>
    /// <returns>A progress sink the delivery build reports to. <para>供交付构建上报进度值的接收端。</para></returns>
    private static IProgress<DeliveryBuildProgress>? ToBuildProgress(IProgress<ProgressNotificationValue>? progress) =>
        progress is null
            ? null
            : new Progress<DeliveryBuildProgress>(value => progress.Report(ToNotification(value)));

    /// <summary>
    /// Maps a facade progress value onto a protocol progress notification with the total pinned to 100 and
    /// the facade's human-readable text as the message.
    /// <para>把门面进度值转为协议进度通知；总进度固定为 100，消息取门面的可读文本。</para>
    /// </summary>
    /// <param name="value">One progress value emitted by the delivery facade. <para>门面输出的一帧进度值。</para></param>
    /// <returns>A protocol progress value carrying the percent and the text. <para>百分比与文本组成的协议进度值。</para></returns>
    private static ProgressNotificationValue ToNotification(DeliveryBuildProgress value)
        => new() { Progress = (float)value.Percent, Total = 100f, Message = value.Message };
}