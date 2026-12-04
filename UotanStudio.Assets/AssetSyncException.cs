namespace UotanStudio.Assets;

/// <summary>
/// Signals a failure from the remote asset catalog or the synchronization pipeline. The exception carries one stable
/// <see cref="AssetErrorCodes"/> token in <see cref="ErrorCode"/> and an English diagnostic in
/// <see cref="System.Exception.Message"/>.
/// <para>表示远程资源目录或同步流程的失败。异常在 <see cref="ErrorCode"/> 中携带一个稳定的
/// <see cref="AssetErrorCodes"/> 标记，并在 <see cref="System.Exception.Message"/> 中给出英文诊断。</para>
/// </summary>
/// <remarks>
/// <see cref="AssetSourceCatalog.Parse(ReadOnlySpan{byte})"/> keeps the framework contract of throwing
/// <see cref="InvalidDataException"/>; it attaches the same token to the exception's
/// <see cref="System.Exception.Data"/> and <see cref="AssetSyncService"/> rethrows it as this type, so callers of the
/// service read <see cref="ErrorCode"/> while direct parser callers only need the message.
/// <para><see cref="AssetSourceCatalog.Parse(ReadOnlySpan{byte})"/> 保持框架契约，抛出
/// <see cref="InvalidDataException"/>；它把同一个标记写入异常的 <see cref="System.Exception.Data"/>，
/// <see cref="AssetSyncService"/> 再以本类型重新抛出，因此服务调用方读取 <see cref="ErrorCode"/>，直接调用解析器的调用方
/// 只需要消息。</para>
/// </remarks>
public sealed class AssetSyncException : Exception
{
    /// <summary>Creates the exception with a stable error code and a diagnostic message.
    /// <para>以稳定错误码与诊断消息创建异常。</para></summary>
    /// <param name="errorCode">One of the <see cref="AssetErrorCodes"/> tokens.
    /// <para><see cref="AssetErrorCodes"/> 中的一个标记。</para></param>
    /// <param name="message">Message describing the failure.
    /// <para>描述失败原因的消息。</para></param>
    /// <exception cref="ArgumentException"><paramref name="errorCode"/> is empty or white space.
    /// <para><paramref name="errorCode"/> 为空或空白。</para></exception>
    public AssetSyncException(string errorCode, string message) : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode;
    }

    /// <summary>Creates the exception with a stable error code, a diagnostic message and the underlying cause.
    /// <para>以稳定错误码、诊断消息与根本原因创建异常。</para></summary>
    /// <param name="errorCode">One of the <see cref="AssetErrorCodes"/> tokens.
    /// <para><see cref="AssetErrorCodes"/> 中的一个标记。</para></param>
    /// <param name="message">Message describing the failure.
    /// <para>描述失败原因的消息。</para></param>
    /// <param name="innerException">The underlying cause being wrapped.
    /// <para>被包装的根本原因。</para></param>
    /// <exception cref="ArgumentException"><paramref name="errorCode"/> is empty or white space.
    /// <para><paramref name="errorCode"/> 为空或空白。</para></exception>
    public AssetSyncException(string errorCode, string message, Exception innerException) : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode;
    }

    /// <summary>The stable failure token, for example <c>Assets.Source.DigestMismatch</c>.
    /// <para>稳定的失败标记，例如 <c>Assets.Source.DigestMismatch</c>。</para>
    /// </summary>
    public string ErrorCode { get; }
}

internal static class AssetSourceErrors
{
    internal const string ErrorCodeDataKey = "UotanStudio.Assets.ErrorCode";

    internal static InvalidDataException Invalid(string errorCode, string message, Exception? innerException = null)
    {
        var exception = innerException is null
            ? new InvalidDataException(message)
            : new InvalidDataException(message, innerException);
        exception.Data[ErrorCodeDataKey] = errorCode;
        return exception;
    }

    internal static string ResolveErrorCode(InvalidDataException error, string fallback) =>
        error.Data[ErrorCodeDataKey] as string ?? fallback;
}