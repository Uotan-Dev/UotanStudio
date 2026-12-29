using System.Text.Json;
using ModelContextProtocol.Server;

namespace UotanStudio.Mcp.Tools;

internal sealed record McpActionDescriptor(
    string Action,
    string Domain,
    string Summary,
    JsonElement InputSchema,
    bool ReadOnly,
    bool Destructive,
    bool FlashGated,
    string? NodeTypeKey,
    McpServerTool Tool);