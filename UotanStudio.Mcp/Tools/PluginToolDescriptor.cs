using ModelContextProtocol.Server;

namespace UotanStudio.Mcp.Tools;

internal sealed record PluginToolDescriptor(
    string Name,
    string Domain,
    string? NodeTypeKey,
    bool ReadOnly,
    bool Destructive,
    bool FlashGated,
    Func<PluginToolContext, McpServerTool> Create);

internal sealed record PluginToolContext(
    PathSandbox Sandbox,
    IDeviceManagerGateway DeviceManager,
    Func<UotanStudio.Pipeline.Delivery.IDeliveryTools?>? DeliveryTools,
    Func<UotanStudio.Pipeline.Delivery.IDeliverySigningKeyProvider?>? SigningKeys,
    bool AllowFlash,
    McpArtifactStore Artifacts,
    IProjectSessionGateway? Projects = null,
    IFlashExecutionGateway? FlashExecution = null,
    IMcpUiBridge? Ui = null);