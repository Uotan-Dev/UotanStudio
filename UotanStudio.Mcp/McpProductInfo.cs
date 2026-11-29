using System.Reflection;

namespace UotanStudio.Mcp;

/// <summary>
/// Version reported by the embedded MCP server and client, read back from the assembly metadata that
/// <c>Directory.Build.props</c> derives from <c>Version.props</c>.
/// <para>内嵌 MCP 服务器与客户端上报的版本，读取由 <c>Directory.Build.props</c> 依据
/// <c>Version.props</c> 生成的程序集元数据。</para>
/// </summary>
internal static class McpProductInfo
{
    /// <summary>
    /// Gets the semantic version of this build, without the trailing <c>+&lt;commit&gt;</c> metadata.
    /// <para>获取当前构建的语义化版本，不含尾部的 <c>+&lt;commit&gt;</c> 元数据。</para>
    /// </summary>
    /// <value>The semantic version, or <c>0.0.0</c> when the assembly carries none.<para>语义化版本；程序集未携带时为 <c>0.0.0</c>。</para></value>
    public static string Version { get; } = Resolve();

    /// <summary>
    /// Reads the semantic version from the informational version, falling back to the assembly version
    /// when the SDK stamped no informational version.
    /// <para>从信息性版本中读取语义化版本；SDK 未写入信息性版本时回退到程序集版本。</para>
    /// </summary>
    /// <returns>The semantic version.<para>语义化版本。</para></returns>
    private static string Resolve()
    {
        var assembly = typeof(McpProductInfo).Assembly;
        if (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { Length: > 0 } informational)
        {
            var separator = informational.IndexOf('+', StringComparison.Ordinal);
            return separator < 0 ? informational : informational[..separator];
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}