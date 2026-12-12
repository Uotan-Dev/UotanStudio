using UotanStudio.Diagnostics;

namespace UotanStudio.Compress.Models.Definitions;

/// <summary>
/// The failure codes the compression library raises. Each code is three parts, <c>comp.&lt;format&gt;.&lt;reason&gt;</c>,
/// so a localized message can be selected from the reason alone while the specific format stays available for log
/// correlation.
/// <para>压缩库抛出的失败码。每个码由三段组成，<c>comp.&lt;format&gt;.&lt;reason&gt;</c>，使本地化文案可以仅凭原因
/// 选取，同时具体格式仍可用于日志关联。</para>
/// </summary>
public static class CompressErrorCodes
{
    /// <summary>Compression failed for an unspecified reason. <para>压缩因未知原因失败。</para></summary>
    public static readonly ErrorCode CompressFailed = ErrorCode.Create("comp", "general", "compress_failed");

    /// <summary>Decompression failed for an unspecified reason. <para>解压因未知原因失败。</para></summary>
    public static readonly ErrorCode DecompressFailed = ErrorCode.Create("comp", "general", "decompress_failed");

    /// <summary>The stream is truncated before a required field. <para>流在必需字段之前被截断。</para></summary>
    public static readonly ErrorCode Truncated = ErrorCode.Create("comp", "general", "truncated");

    /// <summary>The format magic does not match the decoder. <para>格式魔数与解码器不匹配。</para></summary>
    public static readonly ErrorCode MagicInvalid = ErrorCode.Create("comp", "general", "magic_invalid");

    /// <summary>A header or descriptor field is malformed. <para>头部或描述符字段格式错误。</para></summary>
    public static readonly ErrorCode HeaderInvalid = ErrorCode.Create("comp", "general", "header_invalid");

    /// <summary>A stored checksum does not match the decoded content. <para>存储的校验和与解码内容不匹配。</para></summary>
    public static readonly ErrorCode ChecksumMismatch = ErrorCode.Create("comp", "general", "checksum_mismatch");

    /// <summary>The stream declares a version or feature this build does not implement.
    /// <para>流声明了本次构建未实现的版本或特性。</para></summary>
    public static readonly ErrorCode UnsupportedFeature = ErrorCode.Create("comp", "general", "unsupported_feature");

    /// <summary>The requested format has no implementation for this operation.
    /// <para>请求的格式没有该操作的实现。</para></summary>
    public static readonly ErrorCode UnsupportedFormat = ErrorCode.Create("comp", "general", "unsupported_format");

    /// <summary>A block length, dictionary size or expansion exceeds a safety ceiling.
    /// <para>块长度、字典大小或展开量超过安全上限。</para></summary>
    public static readonly ErrorCode LimitExceeded = ErrorCode.Create("comp", "general", "limit_exceeded");

    /// <summary>One compressed block could not be decoded. <para>某个压缩块无法解码。</para></summary>
    public static readonly ErrorCode BlockInvalid = ErrorCode.Create("comp", "general", "block_invalid");

    /// <summary>The input does not carry the structure the format requires.
    /// <para>输入不具备该格式要求的结构。</para></summary>
    public static readonly ErrorCode StructureInvalid = ErrorCode.Create("comp", "general", "structure_invalid");
}