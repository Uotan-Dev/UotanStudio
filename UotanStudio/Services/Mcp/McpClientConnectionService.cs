using UotanStudio.Mcp;

namespace UotanStudio.Services.Mcp;

internal sealed class McpClientConnectionService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private McpClientConnectionService()
    {
    }

    internal static McpClientConnectionService Instance { get; } = new();

    /// <summary>
    /// Applies the persisted client configs from the values already on disk, mirroring how
    /// <see cref="McpExposureService"/> applies exposure settings at startup.
    /// <para>按磁盘上已持久化的值应用客户端配置，与 <see cref="McpExposureService"/>
    /// 启动时应用暴露设置的方式对应。</para>
    /// </summary>
    internal void Apply()
    {
        try
        {
            var settings = SettingsPersistenceService.Instance.LoadSettings();
            Apply(settings.McpServers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LogService.Instance.Write(LogLevel.Error, "McpClient", $"Loading MCP client servers failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Applies the given client configs by pushing them to <see cref="McpClientService"/>, which drops cached
    /// connections. Runs off the current thread and logs failures.
    /// <para>把给定的客户端配置推送给 <see cref="McpClientService"/>，由其释放缓存连接。操作在当前线程之外执行，
    /// 失败只记录日志。</para>
    /// </summary>
    /// <param name="servers">The server configs to activate. <para>要生效的服务器配置列表。</para></param>
    internal void Apply(IReadOnlyList<McpClientServerConfig> servers)
        => _ = ApplyAsync(servers);

    private async Task ApplyAsync(IReadOnlyList<McpClientServerConfig> servers)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<McpClientServerConfig> configs = [.. servers];

            await McpClientService.Instance.SetServersAsync(configs).ConfigureAwait(false);
            LogService.Instance.Write(LogLevel.Info, "McpClient",
                $"MCP client servers applied: {configs.Count} configured.");
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "McpClient",
                $"Applying MCP client servers failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }
}