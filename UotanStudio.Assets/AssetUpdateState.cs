using System.Text.Json;
using System.Text.Json.Serialization;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Assets;

/// <summary>
/// The persisted record of one successful remote synchronization: which catalog version was applied, the catalog digest
/// that identifies it, and when it was applied.
/// <para>一次成功远程同步的持久记录：应用了哪个目录版本、标识该目录的摘要，以及应用时间。</para>
/// </summary>
/// <remarks>
/// The state file is written only after frames have been verified and moved into place, so a state file that exists
/// describes a payload directory whose files matched the catalog at write time. <see cref="AssetOverlay"/> relies on
/// <see cref="IndexSha256"/> matching an <c>index.json</c> snapshot before exposing any entry.
/// <para>状态文件只在帧已校验并落位之后写出，因此存在的状态文件描述的负载目录在写入时与目录一致。
/// <see cref="AssetOverlay"/> 只有在 <see cref="IndexSha256"/> 与 <c>index.json</c> 快照匹配时才暴露条目。</para>
/// </remarks>
public sealed class AssetUpdateState
{
    internal const string FileName = "state.json";

    private const int MaximumVersionLength = 64;

    private const int MaximumCommitLength = 128;

    /// <summary>Publisher version label recorded by the applied catalog, for example <c>2026.12.03</c>.
    /// <para>所应用目录记录的发布方版本标签，例如 <c>2026.12.03</c>。</para>
    /// </summary>
    public required string SourceVersion { get; init; }

    /// <summary>Publisher revision number recorded by the applied catalog; at least <c>1</c>.
    /// <para>所应用目录记录的发布方修订号；至少为 <c>1</c>。</para>
    /// </summary>
    public required int SourceRevision { get; init; }

    /// <summary>Publisher commit label recorded by the applied catalog; empty when the catalog omitted it.
    /// <para>所应用目录记录的发布方提交标签；目录省略时为空串。</para>
    /// </summary>
    public string SourceCommit { get; init; } = string.Empty;

    /// <summary>Lowercase hexadecimal SHA-256 of the exact catalog bytes this state was applied from.
    /// <para>本状态对应的目录字节的小写十六进制 SHA-256。</para>
    /// </summary>
    public required string IndexSha256 { get; init; }

    /// <summary>UTC instant at which the synchronization completed and this state was recorded.
    /// <para>同步完成并记录本状态的 UTC 时刻。</para>
    /// </summary>
    public required DateTimeOffset SyncedAt { get; init; }

    /// <summary>Loads a state file, returning <see langword="null"/> when it does not exist.
    /// <para>读取状态文件；文件不存在时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="path">Absolute or relative path of the state file.
    /// <para>状态文件的绝对或相对路径。</para></param>
    /// <returns>The parsed state, or <see langword="null"/> when <paramref name="path"/> does not exist.
    /// <para>解析后的状态；<paramref name="path"/> 不存在时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or white space.
    /// <para><paramref name="path"/> 为空或空白。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a valid state document; the message is bilingual.
    /// <para>文件不是合法的状态文档；消息中英双语。</para></exception>
    public static AssetUpdateState? Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return null;
        }

        AssetUpdateStateDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(File.ReadAllBytes(path),
                AssetUpdateStateJsonContext.Default.AssetUpdateStateDocument);
        }
        catch (JsonException error)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' is not valid JSON. 资源更新状态 '{path}' 不是合法的 JSON。", error);
        }

        if (document is null)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' is empty. 资源更新状态 '{path}' 为空。");
        }

        var sourceVersion = document.SourceVersion;
        if (string.IsNullOrWhiteSpace(sourceVersion) || sourceVersion.Length > MaximumVersionLength
            || sourceVersion != sourceVersion.Trim() || AssetSourceCatalog.ContainsControlCharacter(sourceVersion))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' records an unusable sourceVersion. "
                + $"资源更新状态 '{path}' 记录的 sourceVersion 不可用。");
        }

        if (document.SourceRevision is not { } sourceRevision || sourceRevision < 1)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' records an unusable sourceRevision. "
                + $"资源更新状态 '{path}' 记录的 sourceRevision 不可用。");
        }

        var sourceCommit = document.SourceCommit ?? string.Empty;
        if (sourceCommit.Length > MaximumCommitLength || AssetSourceCatalog.ContainsControlCharacter(sourceCommit))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' records an unusable sourceCommit. "
                + $"资源更新状态 '{path}' 记录的 sourceCommit 不可用。");
        }

        if (document.IndexSha256 is null || !AssetSourceCatalog.IsSha256Hex(document.IndexSha256))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' records an unusable indexSha256. "
                + $"资源更新状态 '{path}' 记录的 indexSha256 不可用。");
        }

        if (document.SyncedAt is not { } syncedAt || syncedAt == default)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset update state '{path}' records an unusable syncedAt. "
                + $"资源更新状态 '{path}' 记录的 syncedAt 不可用。");
        }

        return new AssetUpdateState
        {
            SourceVersion = sourceVersion,
            SourceRevision = sourceRevision,
            SourceCommit = sourceCommit,
            IndexSha256 = document.IndexSha256,
            SyncedAt = syncedAt,
        };
    }

    /// <summary>Writes a state file atomically, creating its directory when missing.
    /// <para>原子写出状态文件，目录不存在时创建。</para>
    /// </summary>
    /// <param name="path">Destination path of the state file. <para>状态文件的目标路径。</para></param>
    /// <param name="state">State to persist; it is validated before any byte is written.
    /// <para>要持久化的状态；写出任何字节之前先校验。</para></param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or white space.
    /// <para><paramref name="path"/> 为空或空白。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.
    /// <para><paramref name="state"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException"><paramref name="state"/> records an unusable value.
    /// <para><paramref name="state"/> 记录了不可用的值。</para></exception>
    public static void Save(string path, AssetUpdateState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        var document = new AssetUpdateStateDocument
        {
            SourceVersion = state.SourceVersion,
            SourceRevision = state.SourceRevision,
            SourceCommit = state.SourceCommit,
            IndexSha256 = state.IndexSha256,
            SyncedAt = state.SyncedAt,
        };
        AssetAtomicFile.Write(path,
            JsonSerializer.SerializeToUtf8Bytes(document, AssetUpdateStateJsonContext.Default.AssetUpdateStateDocument));
    }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(SourceVersion) || SourceVersion.Length > MaximumVersionLength
            || SourceVersion != SourceVersion.Trim() || AssetSourceCatalog.ContainsControlCharacter(SourceVersion))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                "The asset update state requires a usable sourceVersion. 资源更新状态需要可用的 sourceVersion。");
        }

        if (SourceRevision < 1)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                "The asset update state requires sourceRevision of at least 1. 资源更新状态要求 sourceRevision 至少为 1。");
        }

        if (SourceCommit.Length > MaximumCommitLength || AssetSourceCatalog.ContainsControlCharacter(SourceCommit))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                "The asset update state records an unusable sourceCommit. 资源更新状态记录了不可用的 sourceCommit。");
        }

        if (!AssetSourceCatalog.IsSha256Hex(IndexSha256))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                "The asset update state requires a 64-character lowercase hexadecimal indexSha256. "
                + "资源更新状态要求 64 位小写十六进制的 indexSha256。");
        }

        if (SyncedAt == default)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                "The asset update state requires a syncedAt timestamp. 资源更新状态需要 syncedAt 时间戳。");
        }
    }
}

internal sealed class AssetUpdateStateDocument
{
    [JsonPropertyName("sourceVersion")]
    public string? SourceVersion { get; set; }

    [JsonPropertyName("sourceRevision")]
    public int? SourceRevision { get; set; }

    [JsonPropertyName("sourceCommit")]
    public string? SourceCommit { get; set; }

    [JsonPropertyName("indexSha256")]
    public string? IndexSha256 { get; set; }

    [JsonPropertyName("syncedAt")]
    public DateTimeOffset? SyncedAt { get; set; }
}

[JsonSerializable(typeof(AssetUpdateStateDocument))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class AssetUpdateStateJsonContext : JsonSerializerContext
{
}