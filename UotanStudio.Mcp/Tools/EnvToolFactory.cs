using System.Runtime.InteropServices;

using ModelContextProtocol.Server;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;

namespace UotanStudio.Mcp.Tools;

internal static class EnvToolFactory
{
    internal static McpServerTool CreateGetEnv(PathSandbox sandbox, bool allowFlash) =>
        McpServerTool.Create(
            (CancellationToken cancellationToken) => ToolGuard.RunAsync(
                token => Task.FromResult(EnvToolHandlers.GetEnv(sandbox, allowFlash)), cancellationToken),
            new McpServerToolCreateOptions
            {
                Name = "get_env",
                Description = "Report the server version, sandbox root, flash-gate state, host OS "
                    + "and runtime, and the set of registered firmware formats and compression codecs.",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
                Destructive = false
            });
}

internal static class EnvToolHandlers
{
    public static ToolResult GetEnv(PathSandbox sandbox, bool allowFlash)
    {
        FirmwareFormatRegistry.RegisterAll();
        var handlers = FormatDetector.RegisteredHandlers.ToList();
        var writable = handlers.OfType<IWritableFormatHandler>().Select(h => h.FormatName).ToList();
        var codecs = CompressionFormats.All.Select(info => info.Format.ToString()).ToList();
        var version = McpProductInfo.Version;

        var payload = new EnvPayload(
            "uotanstudio",
            version,
            sandbox.Root,
            sandbox.IsUnrestricted,
            allowFlash,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeInformation.FrameworkDescription,
            handlers.Count,
            writable,
            codecs);

        return new ToolResult(true, "UotanStudio MCP environment report.", ToolJson.Data(payload));
    }
}