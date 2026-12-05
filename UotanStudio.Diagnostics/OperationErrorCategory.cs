namespace UotanStudio.Diagnostics;

/// <summary>
/// Coarse classification of a stable <see cref="ErrorCode"/>, used to choose a recovery strategy without parsing the
/// free-form English diagnostic message.
/// <para>稳定 <see cref="ErrorCode"/> 的粗粒度分类，用于选择恢复策略，而无需解析自由格式的英文诊断文本。</para>
/// </summary>
/// <remarks>
/// This enum describes the operation that failed, not the CLR exception type. A transport-level failure keeps its
/// transport category even when the wrapped exception is an I/O exception.
/// <para>该枚举描述失败的操作类别，而非 CLR 异常类型；即使包装的是 I/O 异常，传输层失败仍保留其传输分类。</para>
/// </remarks>
public enum OperationErrorCategory
{
    /// <summary>No category can be determined, or the error code is absent.
    /// <para>无法确定分类，或错误码缺失。</para></summary>
    Unknown = 0,

    /// <summary>The caller supplied invalid arguments or options.
    /// <para>调用方提供了无效参数或选项。</para></summary>
    InvalidInput = 1,

    /// <summary>A required resource or target was not found.
    /// <para>未找到必需的资源或目标。</para></summary>
    NotFound = 2,

    /// <summary>Input bytes, a container or a device response failed validation.
    /// <para>输入字节、容器或设备响应校验失败。</para></summary>
    InvalidData = 3,

    /// <summary>A checksum, signature or authentication check failed.
    /// <para>校验和、签名或认证检查失败。</para></summary>
    IntegrityMismatch = 4,

    /// <summary>A configured limit or budget was exceeded.
    /// <para>超过配置的限制或预算。</para></summary>
    LimitExceeded = 5,

    /// <summary>A protocol or device rejected the request.
    /// <para>协议或设备拒绝了请求。</para></summary>
    ProtocolRejected = 6,

    /// <summary>The transport connection was lost or a reply timed out.
    /// <para>传输连接丢失或回复超时。</para></summary>
    Connection = 7,

    /// <summary>The caller cancelled the operation.
    /// <para>调用方取消了操作。</para></summary>
    Cancelled = 8,

    /// <summary>The requested feature, format or platform is not supported.
    /// <para>不支持所请求的功能、格式或平台。</para></summary>
    Unsupported = 9,

    /// <summary>The operation failed for another classified reason.
    /// <para>操作因其他已归类原因失败。</para></summary>
    Other = 10
}

/// <summary>
/// Maps stable error codes to <see cref="OperationErrorCategory"/> values by their canonical reason segment.
/// <para>按稳定错误码的规范原因段将其映射到 <see cref="OperationErrorCategory"/> 值。</para>
/// </summary>
/// <remarks>
/// The module and format segments are irrelevant to the category: the same reason carries the same meaning in
/// every module. Matching is ordinal and case-insensitive on the canonical lower-case code. Unknown reasons fall
/// back to <see cref="OperationErrorCategory.Other"/>, and an absent or unparseable code falls back to
/// <see cref="OperationErrorCategory.Unknown"/>; neither throws.
/// <para>模块与格式段与分类无关：相同的原因在各模块中含义一致。匹配基于规范小写码按序号不区分大小写进行。
/// 未知原因回退到 <see cref="OperationErrorCategory.Other"/>，缺失或无法解析的码回退到
/// <see cref="OperationErrorCategory.Unknown"/>；两者都不抛异常。</para>
/// </remarks>
public static class OperationErrorCategorizer
{
    /// <summary>
    /// Classifies an error code by its reason segment, ignoring module and format.
    /// <para>按原因段分类错误码，忽略模块与格式。</para>
    /// </summary>
    /// <param name="code">Stable code to classify; a default or empty code returns
    /// <see cref="OperationErrorCategory.Unknown"/>.
    /// <para>要分类的稳定错误码；默认或空码返回 <see cref="OperationErrorCategory.Unknown"/>。</para></param>
    /// <returns>The matching category, <see cref="OperationErrorCategory.Other"/> for an unrecognised reason,
    /// or <see cref="OperationErrorCategory.Unknown"/> when no reason is present.
    /// <para>匹配的分类；原因无法识别时为 <see cref="OperationErrorCategory.Other"/>，没有原因时为
    /// <see cref="OperationErrorCategory.Unknown"/>。</para></returns>
    public static OperationErrorCategory Categorize(this ErrorCode code)
        => CategorizeReason(code.Value);

    /// <summary>
    /// Classifies the code carried by an exception, preferring the innermost resolved code and walking no further
    /// than <see cref="ErrorCodeTag.Resolve"/>.
    /// <para>分类异常携带的错误码，优先采用 <see cref="ErrorCodeTag.Resolve"/> 解析到的最内层错误码。</para>
    /// </summary>
    /// <param name="exception">Exception or wrapper to inspect; <see langword="null"/> returns
    /// <see cref="OperationErrorCategory.Unknown"/>.
    /// <para>要检查的异常或包装异常；<see langword="null"/> 时返回 <see cref="OperationErrorCategory.Unknown"/>。</para></param>
    /// <returns>The matching category, or <see cref="OperationErrorCategory.Unknown"/> when no code is attached.
    /// <para>匹配的分类；未附加错误码时为 <see cref="OperationErrorCategory.Unknown"/>。</para></returns>
    public static OperationErrorCategory Categorize(this Exception? exception)
        => ErrorCodeTag.Resolve(exception) is { } code ? code.Categorize() : OperationErrorCategory.Unknown;

    private static OperationErrorCategory CategorizeReason(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return OperationErrorCategory.Unknown;
        }

        var reason = value[(value.LastIndexOf('.') + 1)..].Replace('-', '_');
        if (reason.Length == 0)
        {
            return OperationErrorCategory.Unknown;
        }

        if (reason.Equals("invalid_argument", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("invalid_options", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.InvalidInput;
        }

        if (reason.Equals("not_found", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.NotFound;
        }

        if (reason.Equals("corrupted", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("truncated", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("magic_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("header_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("block_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("structure_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("entry_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("qcn_invalid", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.InvalidData;
        }

        if (reason.Equals("checksum_mismatch", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("signature_invalid", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("key_invalid", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.IntegrityMismatch;
        }

        if (reason.Equals("limit_exceeded", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("size_mismatch", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.LimitExceeded;
        }

        if (reason.Equals("rejected", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("confirmation_required", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("failed", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.ProtocolRejected;
        }

        if (reason.Equals("connection_lost", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("timeout", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.Connection;
        }

        if (reason.Equals("cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.Cancelled;
        }

        if (reason.Equals("unsupported_feature", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("unsupported_format", StringComparison.OrdinalIgnoreCase))
        {
            return OperationErrorCategory.Unsupported;
        }

        return OperationErrorCategory.Other;
    }
}