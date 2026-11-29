using System.Reflection;

namespace UotanStudio.Build;

/// <summary>
/// Identifies the distribution channel of the running build.
/// <para>标识当前构建所属的发行通道。</para>
/// </summary>
public enum BuildChannel
{
    /// <summary>
    /// A stable release build.
    /// <para>稳定正式版构建。</para>
    /// </summary>
    Release = 0,

    /// <summary>
    /// A beta build produced from the latest integration state.
    /// <para>基于最新集成分支状态的 Beta 构建。</para>
    /// </summary>
    Beta = 1,
}

/// <summary>
/// Exposes the version, distribution channel and source revision compiled into the application.
/// <para>提供编译进应用程序的版本、发行通道与源码修订信息。</para>
/// </summary>
/// <remarks>
/// Every value is read back from the assembly metadata that <c>Directory.Build.props</c> derives from
/// <c>Version.props</c>, so the About page reports exactly what the executable's file properties report.
/// <para>所有取值都读自 <c>Directory.Build.props</c> 依据 <c>Version.props</c> 生成的程序集元数据，
/// 因此关于页展示的内容与可执行文件属性完全一致。</para>
/// </remarks>
public static class BuildInfo
{
    /// <summary>
    /// Assembly metadata key carrying the distribution channel.
    /// <para>程序集中承载发行通道的元数据键。</para>
    /// </summary>
    private const string ChannelMetadataKey = "UotanVersionChannel";

    /// <summary>
    /// The assembly that owns the compiled build metadata.
    /// <para>承载编译期构建元数据的程序集。</para>
    /// </summary>
    private static readonly Assembly Self = typeof(BuildInfo).Assembly;

    /// <summary>
    /// The informational version, optionally suffixed with <c>+&lt;commit&gt;</c> by the SDK.
    /// <para>信息性版本，SDK 可能在其后追加 <c>+&lt;commit&gt;</c>。</para>
    /// </summary>
    private static readonly string InformationalVersion =
        Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    /// <summary>
    /// Position of the <c>+</c> separating the semantic version from the commit, or -1 when absent.
    /// <para>分隔语义化版本与提交哈希的 <c>+</c> 位置；不存在时为 -1。</para>
    /// </summary>
    private static readonly int MetadataSeparator = InformationalVersion.IndexOf('+', StringComparison.Ordinal);

    /// <summary>
    /// Gets the canonical source repository URL.
    /// <para>获取源码仓库地址。</para>
    /// </summary>
    /// <value>The source repository URL.<para>源码仓库地址。</para></value>
    public const string RepositoryUrl = "https://github.com/Uotan-Dev/UotanStudio";

    /// <summary>
    /// Gets the semantic version of the running build, without the commit metadata.
    /// <para>获取当前构建的语义化版本，不含提交元数据。</para>
    /// </summary>
    /// <value>The semantic version.<para>语义化版本。</para></value>
    public static string Version { get; } = ResolveVersion();

    /// <summary>
    /// Gets the copyright notice compiled into the application.
    /// <para>获取编译进应用程序的版权声明。</para>
    /// </summary>
    /// <value>The copyright notice, or an empty string when the assembly carries none.<para>版权声明；程序集未携带时为空字符串。</para></value>
    public static string Copyright { get; } = Self.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;

    /// <summary>
    /// Gets the distribution channel of the running build.
    /// <para>获取当前构建的发行通道。</para>
    /// </summary>
    /// <value>The parsed distribution channel; unknown values resolve to <see cref="BuildChannel.Beta"/>.<para>解析后的发行通道；未知值回退到 <see cref="BuildChannel.Beta"/>。</para></value>
    public static BuildChannel Channel { get; } = ParseChannel(ReadMetadata(ChannelMetadataKey));

    /// <summary>
    /// Gets the locale resource key that names the current channel.
    /// <para>获取命名当前通道的本地化资源键。</para>
    /// </summary>
    /// <value>The channel display resource key.<para>通道显示名称的资源键。</para></value>
    public static string ChannelKey => GetChannelKey(Channel);

    /// <summary>
    /// Gets the locale resource key that describes the current channel.
    /// <para>获取描述当前通道的本地化资源键。</para>
    /// </summary>
    /// <value>The channel description resource key.<para>通道说明的资源键。</para></value>
    public static string ChannelDescriptionKey => GetChannelDescriptionKey(Channel);

    /// <summary>
    /// Gets the locale resource key that names one distribution channel.
    /// <para>获取命名指定发行通道的本地化资源键。</para>
    /// </summary>
    /// <param name="channel">The channel to name.<para>要命名的通道。</para></param>
    /// <returns>The resource key.<para>资源键。</para></returns>
    public static string GetChannelKey(BuildChannel channel) => channel switch
    {
        BuildChannel.Release => "About_Channel_Release",
        _ => "About_Channel_Beta",
    };

    /// <summary>
    /// Gets the locale resource key that describes one distribution channel.
    /// <para>获取描述指定发行通道的本地化资源键。</para>
    /// </summary>
    /// <param name="channel">The channel to describe.<para>要描述的通道。</para></param>
    /// <returns>The resource key.<para>资源键。</para></returns>
    public static string GetChannelDescriptionKey(BuildChannel channel) => channel switch
    {
        BuildChannel.Release => "About_Channel_Release_Description",
        _ => "About_Channel_Beta_Description",
    };

    /// <summary>
    /// Gets the full 40-character Git commit hash compiled into the application, or an empty
    /// string when the build ran without source-control metadata.
    /// <para>获取编译进应用程序的完整 40 位 Git 提交哈希；无源码管理元数据时为空字符串。</para>
    /// </summary>
    /// <value>The full commit hash or an empty string.<para>完整提交哈希或空字符串。</para></value>
    public static string Commit { get; } = MetadataSeparator < 0
        ? string.Empty
        : InformationalVersion[(MetadataSeparator + 1)..];

    /// <summary>
    /// Gets the abbreviated Git commit hash shown in the user interface.
    /// <para>获取界面显示的短 Git 提交哈希。</para>
    /// </summary>
    /// <value>The abbreviated commit hash or an empty string.<para>短提交哈希或空字符串。</para></value>
    public static string CommitShort { get; } = Commit.Length > 7 ? Commit[..7] : Commit;

    /// <summary>
    /// Gets whether the build carries a source revision.
    /// <para>获取构建是否携带源码修订信息。</para>
    /// </summary>
    /// <value><see langword="true"/> when a commit hash is available.<para>存在提交哈希时为 <see langword="true"/>。</para></value>
    public static bool HasCommit => Commit.Length > 0;

    /// <summary>
    /// Gets the web address of the compiled commit, or the repository root when no commit is
    /// available.
    /// <para>获取编译提交的网页地址；无提交信息时返回仓库根地址。</para>
    /// </summary>
    /// <value>The commit page URL.<para>提交页面地址。</para></value>
    public static string CommitUrl => HasCommit
        ? string.Concat(RepositoryUrl, "/commit/", Commit)
        : RepositoryUrl;

    /// <summary>
    /// Reads the semantic version from the informational version, falling back to the assembly version
    /// when the SDK stamped no informational version.
    /// <para>从信息性版本中读取语义化版本；SDK 未写入信息性版本时回退到程序集版本。</para>
    /// </summary>
    /// <returns>The semantic version.<para>语义化版本。</para></returns>
    private static string ResolveVersion()
    {
        if (InformationalVersion.Length > 0)
        {
            return MetadataSeparator < 0 ? InformationalVersion : InformationalVersion[..MetadataSeparator];
        }

        return Self.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    /// <summary>
    /// Reads one assembly metadata value by key.
    /// <para>按键读取一个程序集元数据值。</para>
    /// </summary>
    /// <param name="key">Metadata key to look up.<para>要查找的元数据键。</para></param>
    /// <returns>The value, or an empty string when the key is absent.<para>元数据值；键不存在时为空字符串。</para></returns>
    private static string ReadMetadata(string key)
    {
        foreach (var attribute in Self.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attribute.Key, key, StringComparison.Ordinal))
            {
                return attribute.Value ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static BuildChannel ParseChannel(string channel) => channel switch
    {
        _ when string.Equals(channel, "release", StringComparison.OrdinalIgnoreCase) => BuildChannel.Release,
        _ => BuildChannel.Beta,
    };
}