using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UotanStudio.Assets;

/// <summary>
/// The validated content of a remote <c>index.json</c>: one schema version, the publisher's version metadata and the
/// flattened file entries. Instances are only produced by <see cref="Parse(ReadOnlySpan{byte})"/> or
/// <see cref="Parse(string)"/>.
/// <para>远程 <c>index.json</c> 的已校验内容：一个架构版本、发布方的版本元数据，以及展平后的文件条目。实例只能由
/// <see cref="Parse(ReadOnlySpan{byte})"/> 或 <see cref="Parse(string)"/> 产出。</para>
/// </summary>
/// <remarks>
/// The wire format groups files below a <c>bundles</c> array, while <see cref="Entries"/> is flat and sorted by bundle
/// and path so synchronization order is deterministic. The parser accepts only <c>schemaVersion</c> 1, rejects unsafe
/// paths and digests, enforces the manifest limits (128-character bundle and path, 4096 entries, 256 MiB per file) and
/// refuses duplicate <c>(bundle, path)</c> pairs.
/// <para>线上格式把文件分组放在 <c>bundles</c> 数组下，而 <see cref="Entries"/> 是展平并按资源包与路径排序的，使同步
/// 顺序确定。解析器只接受 <c>schemaVersion</c> 1，拒绝不安全的路径与摘要，执行清单上限（资源包与路径 128 字符、
/// 4096 条目、单文件 256 MiB），并拒绝重复的 <c>(bundle, path)</c>。</para>
/// </remarks>
public sealed class AssetSourceCatalog
{
    private const int SupportedSchemaVersion = 1;

    private const int MaximumFramePathLength = 512;

    private const int MaximumOriginLength = 64;

    private const int MaximumCommitLength = 128;

    private const int MaximumVersionTextLength = 64;

    private readonly IReadOnlyList<AssetSourceEntry> _entries;

    internal AssetSourceCatalog(int schemaVersion, string sourceVersion, int sourceRevision, string sourceCommit,
        IEnumerable<AssetSourceEntry> entries)
    {
        SchemaVersion = schemaVersion;
        SourceVersion = sourceVersion;
        SourceRevision = sourceRevision;
        SourceCommit = sourceCommit;
        _entries = new ReadOnlyCollection<AssetSourceEntry>(
            entries.OrderBy(static entry => entry.Bundle, StringComparer.Ordinal)
                .ThenBy(static entry => entry.Path, StringComparer.Ordinal)
                .ToArray());
    }

    /// <summary>Schema version declared by the catalog; always <c>1</c> for a parsed instance.
    /// <para>目录声明的架构版本；解析成功的实例恒为 <c>1</c>。</para>
    /// </summary>
    public int SchemaVersion { get; }

    /// <summary>Publisher version label, for example <c>2026.12.03</c>.
    /// <para>发布方版本标签，例如 <c>2026.12.03</c>。</para>
    /// </summary>
    public string SourceVersion { get; }

    /// <summary>Publisher revision number; at least <c>1</c>. <para>发布方修订号；至少为 <c>1</c>。</para></summary>
    public int SourceRevision { get; }

    /// <summary>Publisher commit label; empty when the catalog omits it, otherwise the recorded text such as
    /// <c>pending</c>. <para>发布方提交标签；目录省略时为空串，否则为记录文本，例如 <c>pending</c>。</para>
    /// </summary>
    public string SourceCommit { get; }

    /// <summary>Every file of the catalog, flattened and sorted by bundle then path.
    /// <para>目录的全部文件，按资源包再按路径排序展平。</para>
    /// </summary>
    public IReadOnlyList<AssetSourceEntry> Entries => _entries;

    /// <summary>Parses a UTF-8 JSON catalog and validates it against the schema and path contract.
    /// <para>解析 UTF-8 JSON 目录，并按架构与路径契约校验。</para>
    /// </summary>
    /// <param name="utf8">Complete catalog document treated as untrusted input.
    /// <para>完整目录文档，按不可信输入处理。</para></param>
    /// <returns>The validated catalog; entries are already filtered and ordered.
    /// <para>已校验的目录；条目已经过滤并排序。</para></returns>
    /// <exception cref="InvalidDataException">The document is empty, malformed or violates the contract; the message is
    /// bilingual and <see cref="System.Exception.Data"/> carries one of the <see cref="AssetErrorCodes"/> tokens.
    /// <para>文档为空、格式错误或违反契约；该异常是 <see cref="InvalidDataException"/>，并携带
    /// <see cref="AssetErrorCodes"/> 中的一个标记。</para></exception>
    public static AssetSourceCatalog Parse(ReadOnlySpan<byte> utf8) => ParseCore(utf8);

    /// <summary>Parses a JSON catalog and validates it against the schema and path contract.
    /// <para>解析 JSON 目录，并按架构与路径契约校验。</para>
    /// </summary>
    /// <param name="json">Complete catalog document treated as untrusted input.
    /// <para>完整目录文档，按不可信输入处理。</para></param>
    /// <returns>The validated catalog; entries are already filtered and ordered.
    /// <para>已校验的目录；条目已经过滤并排序。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is <see langword="null"/>.
    /// <para><paramref name="json"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The document is empty, malformed or violates the contract; the message is
    /// bilingual and <see cref="System.Exception.Data"/> carries one of the <see cref="AssetErrorCodes"/> tokens.
    /// <para>文档为空、格式错误或违反契约；该异常是 <see cref="InvalidDataException"/>，并携带
    /// <see cref="AssetErrorCodes"/> 中的一个标记。</para></exception>
    public static AssetSourceCatalog Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return ParseCore(Encoding.UTF8.GetBytes(json));
    }

    private static AssetSourceCatalog ParseCore(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length == 0)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog is empty. 资源目录为空。");
        }

        AssetSourceCatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(utf8, AssetSourceCatalogJsonContext.Default.AssetSourceCatalogDocument);
        }
        catch (JsonException error)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog is not valid JSON. 资源目录不是合法的 JSON。", error);
        }

        if (document is null)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog is empty. 资源目录为空。");
        }

        if (document.SchemaVersion is not { } schemaVersion)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog does not declare schemaVersion. 资源目录未声明 schemaVersion。");
        }

        if (schemaVersion != SupportedSchemaVersion)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.SchemaUnsupported,
                $"The asset catalog declares schemaVersion {schemaVersion}, while this build supports {SupportedSchemaVersion}. "
                + $"资源目录声明的 schemaVersion 为 {schemaVersion}，本次构建只支持 {SupportedSchemaVersion}。");
        }

        var sourceVersion = ValidateSourceVersion(document.SourceVersion);
        if (document.SourceRevision is not { } sourceRevision || sourceRevision < 1)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.VersionMismatch,
                "The asset catalog declares an unusable sourceRevision. 资源目录声明的 sourceRevision 不可用。");
        }

        var sourceCommit = document.SourceCommit ?? string.Empty;
        if (sourceCommit.Length > MaximumCommitLength || ContainsControlCharacter(sourceCommit))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog declares an unusable sourceCommit. 资源目录声明的 sourceCommit 不可用。");
        }

        if (document.Bundles is not { } bundles)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                "The asset catalog does not declare a bundles array. 资源目录未声明 bundles 数组。");
        }

        var entries = new List<AssetSourceEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bundleDocument in bundles)
        {
            var bundle = bundleDocument.Bundle;
            if (bundle is null || !IsUsableBundleKey(bundle))
            {
                throw AssetSourceErrors.Invalid(AssetErrorCodes.PathRejected,
                    $"The asset catalog names the unusable bundle '{bundle}'. 资源目录给出了不可用的资源包 '{bundle}'。");
            }

            if (bundleDocument.Files is not { } files)
            {
                throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                    $"The asset catalog declares bundle '{bundle}' without a files array. "
                    + $"资源目录的资源包 '{bundle}' 缺少 files 数组。");
            }

            foreach (var file in files)
            {
                var path = file.Path;
                if (path is null || !IsUsableFileName(path))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.PathRejected,
                        $"The asset catalog names the unusable path '{path}' in bundle '{bundle}'. "
                        + $"资源目录在资源包 '{bundle}' 中给出了不可用的路径 '{path}'。");
                }

                var framePath = file.FramePath;
                if (framePath is null || !IsUsableFramePath(framePath))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.PathRejected,
                        $"The asset catalog names the unusable frame path '{framePath}' for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 给出了不可用的帧路径 '{framePath}'。");
                }

                if (!string.Equals(file.Encoding, "zstd", StringComparison.Ordinal))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog records the unsupported encoding '{file.Encoding}' for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 记录了不支持的编码 '{file.Encoding}'。");
                }

                var origin = file.Origin ?? string.Empty;
                if (origin.Length > MaximumOriginLength || ContainsControlCharacter(origin))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog records an unusable origin for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 记录了不可用的来源。");
                }

                if (file.UncompressedLength is not { } length || length is <= 0 or > AssetLimits.MaximumEntryBytes)
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog records an unusable length '{file.UncompressedLength}' for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 记录了不可用的长度 '{file.UncompressedLength}'。");
                }

                if (file.Sha256 is null || !IsSha256Hex(file.Sha256))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog records an unusable SHA-256 for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 记录了不可用的 SHA-256。");
                }

                if (file.FrameSha256 is null || !IsSha256Hex(file.FrameSha256))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog records an unusable frame SHA-256 for '{bundle}/{path}'. "
                        + $"资源目录为 '{bundle}/{path}' 记录了不可用的帧 SHA-256。");
                }

                if (!seen.Add(bundle + '\0' + path))
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog declares '{bundle}/{path}' more than once. "
                        + $"资源目录重复声明了 '{bundle}/{path}'。");
                }

                entries.Add(new AssetSourceEntry(bundle, path, framePath, AssetEncoding.Zstd, origin, length,
                    file.Sha256, file.FrameSha256));
                if (entries.Count > AssetLimits.MaximumEntries)
                {
                    throw AssetSourceErrors.Invalid(AssetErrorCodes.CatalogInvalid,
                        $"The asset catalog declares more than {AssetLimits.MaximumEntries} entries. "
                        + $"资源目录声明的条目超过 {AssetLimits.MaximumEntries} 条。");
                }
            }
        }

        return new AssetSourceCatalog(schemaVersion, sourceVersion, sourceRevision, sourceCommit, entries);
    }

    private static string ValidateSourceVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumVersionTextLength
            || value != value.Trim() || ContainsControlCharacter(value))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.VersionMismatch,
                "The asset catalog declares an unusable sourceVersion. 资源目录声明的 sourceVersion 不可用。");
        }

        return value;
    }

    private static bool IsUsableBundleKey(string key)
    {
        if (key.Length is 0 or > AssetLimits.MaximumBundleKeyLength
            || key[0] == '/' || key[^1] == '/'
            || key.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in key.Split('/'))
        {
            if (!IsUsableFileName(segment))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUsableFileName(string name)
    {
        if (name.Length is 0 or > AssetLimits.MaximumPathLength || name is "." or "..")
        {
            return false;
        }

        if (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[^1]))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (char.IsControl(character) || character is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUsableFramePath(string framePath)
    {
        if (framePath.Length is 0 or > MaximumFramePathLength
            || !framePath.StartsWith("frames/", StringComparison.Ordinal)
            || framePath[^1] == '/'
            || framePath.Contains("//", StringComparison.Ordinal)
            || framePath.Contains('\\', StringComparison.Ordinal)
            || framePath.Contains(':', StringComparison.Ordinal)
            || Path.IsPathFullyQualified(framePath))
        {
            return false;
        }

        foreach (var segment in framePath.Split('/'))
        {
            if (!IsUsableFileName(segment))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsSha256Hex(string digest)
    {
        if (digest.Length != 64)
        {
            return false;
        }

        foreach (var character in digest)
        {
            if (character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ContainsControlCharacter(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class AssetSourceCatalogDocument
{
    [JsonPropertyName("schemaVersion")]
    public int? SchemaVersion { get; set; }

    [JsonPropertyName("sourceVersion")]
    public string? SourceVersion { get; set; }

    [JsonPropertyName("sourceRevision")]
    public int? SourceRevision { get; set; }

    [JsonPropertyName("sourceCommit")]
    public string? SourceCommit { get; set; }

    [JsonPropertyName("bundles")]
    public List<AssetSourceBundleDocument>? Bundles { get; set; }
}

internal sealed class AssetSourceBundleDocument
{
    [JsonPropertyName("bundle")]
    public string? Bundle { get; set; }

    [JsonPropertyName("files")]
    public List<AssetSourceFileDocument>? Files { get; set; }
}

internal sealed class AssetSourceFileDocument
{
    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("framePath")]
    public string? FramePath { get; set; }

    [JsonPropertyName("encoding")]
    public string? Encoding { get; set; }

    [JsonPropertyName("origin")]
    public string? Origin { get; set; }

    [JsonPropertyName("uncompressedLength")]
    public long? UncompressedLength { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("frameSha256")]
    public string? FrameSha256 { get; set; }
}

[JsonSerializable(typeof(AssetSourceCatalogDocument))]
internal sealed partial class AssetSourceCatalogJsonContext : JsonSerializerContext
{
}