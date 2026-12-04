namespace UotanStudio.Assets;

/// <summary>
/// The stable failure tokens the remote asset source raises. Every token has the fixed
/// <c>Assets.Source.&lt;reason&gt;</c> shape, so a localized dialog can select a message from the reason alone while the
/// log keeps the same label.
/// <para>远程资源源抛出的稳定失败标记。每个标记都是固定的 <c>Assets.Source.&lt;reason&gt;</c> 形式，使本地化弹窗可以仅凭
/// 原因选取文案，同时日志保留同一个标签。</para>
/// </summary>
public static class AssetErrorCodes
{
    /// <summary>No candidate source delivered the catalog. <para>没有任何候选源成功送出目录。</para></summary>
    public const string CatalogUnavailable = "Assets.Source.CatalogUnavailable";

    /// <summary>The catalog is empty, not valid JSON, or violates the catalog contract.
    /// <para>目录为空、不是合法 JSON，或违反目录契约。</para></summary>
    public const string CatalogInvalid = "Assets.Source.CatalogInvalid";

    /// <summary>The catalog declares a schema version this build does not implement.
    /// <para>目录声明的架构版本本次构建不支持。</para></summary>
    public const string SchemaUnsupported = "Assets.Source.SchemaUnsupported";

    /// <summary>The catalog version metadata is unusable or differs from the expected version.
    /// <para>目录版本元数据不可用，或与期望版本不一致。</para></summary>
    public const string VersionMismatch = "Assets.Source.VersionMismatch";

    /// <summary>A bundle, path or frame path would escape the asset root or name an unusable file.
    /// <para>资源包、路径或帧路径会逃出资源根，或指向不可用的文件名。</para></summary>
    public const string PathRejected = "Assets.Source.PathRejected";

    /// <summary>A digest does not match the value the catalog records.
    /// <para>某个摘要与目录记录的值不符。</para></summary>
    public const string DigestMismatch = "Assets.Source.DigestMismatch";

    /// <summary>A frame did not decode to the declared length. <para>某个帧没有解出声明长度。</para></summary>
    public const string LengthMismatch = "Assets.Source.LengthMismatch";

    /// <summary>A frame the catalog references is absent from every source.
    /// <para>目录引用的某个帧在所有源上都不存在。</para></summary>
    public const string FrameMissing = "Assets.Source.FrameMissing";

    /// <summary>A frame could not be downloaded or exceeds the configured frame bound.
    /// <para>某个帧无法下载，或超过配置的帧上限。</para></summary>
    public const string DownloadFailed = "Assets.Source.DownloadFailed";

    /// <summary>The persisted update state is missing required data or is not a valid state document.
    /// <para>持久化的更新状态缺少必需数据，或不是合法的状态文档。</para></summary>
    public const string UpdateStateInvalid = "Assets.Source.UpdateStateInvalid";

    /// <summary>An overlay entry is absent on disk or does not match the recorded length and digest.
    /// <para>覆盖层条目在磁盘上缺失，或与记录的长度、摘要不符。</para></summary>
    public const string OverlayPayloadInvalid = "Assets.Source.OverlayPayloadInvalid";
}