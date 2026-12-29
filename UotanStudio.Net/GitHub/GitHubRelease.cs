using System.Text.Json.Serialization;

namespace UotanStudio.Net.GitHub;

/// <summary>One downloadable asset published by a release.
/// <para>Release 发布的一个可下载资产。</para></summary>
/// <param name="Name">Asset file name.<para>资产文件名。</para></param>
/// <param name="DownloadUrl">Origin download URL; mirrors are derived from it by the downloader.
/// <para>源站下载地址；镜像由下载器据此派生。</para></param>
/// <param name="Size">Exact byte length reported by the release API.
/// <para>Release API 上报的精确字节长度。</para></param>
/// <param name="Sha256">Lowercase SHA-256 digest published by the release API, or <see langword="null"/> when the API exposes no valid digest.
/// <para>Release API 公布的小写 SHA-256 摘要；API 未提供有效摘要时为 <see langword="null"/>。</para></param>
public sealed record GitHubAsset(string Name, string DownloadUrl, long Size, string? Sha256);

/// <summary>A release with its tag normalized to a version string.
/// <para>标签已归一化为版本串的 Release。</para></summary>
/// <param name="Owner">Repository owner the release belongs to.<para>该 Release 所属仓库的拥有者。</para></param>
/// <param name="Repository">Repository name the release belongs to.<para>该 Release 所属的仓库名。</para></param>
/// <param name="Tag">Release tag exactly as published, for example <c>v1.2.3</c>.
/// <para>发布时的原始 Release 标签，例如 <c>v1.2.3</c>。</para></param>
/// <param name="Version">Deterministic version text derived from <paramref name="Tag"/>, with a single leading <c>v</c> removed when a digit follows it.
/// <para>由 <paramref name="Tag"/> 推导的确定性版本文本；当 <c>v</c> 后紧跟数字时去掉这一个前缀。</para></param>
/// <param name="Assets">Published assets in API order; empty when the release publishes none.
/// <para>按 API 顺序排列的已发布资产；Release 未发布资产时为空。</para></param>
public sealed record GitHubRelease(
    string Owner,
    string Repository,
    string Tag,
    string Version,
    IReadOnlyList<GitHubAsset> Assets)
{
    /// <summary>
    /// The release notes body exactly as published, or <see langword="null"/> when the release carries none.
    /// <para>与发布内容一致的更新日志正文；Release 未携带时为 <see langword="null"/>。</para>
    /// </summary>
    /// <value>The Markdown body published with the release. <para>随 Release 公布的 Markdown 正文。</para></value>
    /// <remarks>Assigned after projection so existing positional constructions keep their signature.
    /// <para>在投影后赋值，使既有的位置构造保持原签名。</para></remarks>
    public string? ReleaseNotes { get; init; }
}

internal sealed record GitHubReleaseDocument(string? TagName, List<GitHubAssetDocument>? Assets)
{
    /// <summary>Release notes body published with the release, or <see langword="null"/> when the API carries none.
    /// <para>随 Release 公布的更新日志正文；API 未提供时为 <see langword="null"/>。</para>
    /// </summary>
    /// <value>The Markdown body exactly as published. <para>与发布内容一致的 Markdown 正文。</para></value>
    public string? Body { get; init; }

    /// <summary>Whether the release is an unpublished draft.
    /// <para>该 Release 是否为未发布的草稿。</para></summary>
    /// <value><see langword="false"/> when the API omits the field. <para>API 未提供该字段时为 <see langword="false"/>。</para></value>
    public bool Draft { get; init; }

    /// <summary>Whether the release is published as a pre-release.
    /// <para>该 Release 是否以预发布形式公布。</para></summary>
    /// <value><see langword="false"/> when the API omits the field. <para>API 未提供该字段时为 <see langword="false"/>。</para></value>
    public bool Prerelease { get; init; }
}

internal sealed record GitHubAssetDocument(string? Name, long Size, string? BrowserDownloadUrl, string? Digest);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GitHubReleaseDocument))]
[JsonSerializable(typeof(List<GitHubReleaseDocument>))]
[JsonSerializable(typeof(GitHubAssetDocument))]
[JsonSerializable(typeof(List<GitHubAssetDocument>))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;