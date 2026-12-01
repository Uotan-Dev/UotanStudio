namespace UotanStudio.Diagnostics;

/// <summary>
/// Base class for failures that carry a stable <see cref="ErrorCode"/> and an English diagnostic message, so a leaf
/// library can report a precise cause without depending on the host's localization service.
/// <para>携带稳定 <see cref="ErrorCode"/> 与英文诊断消息的失败基类，使叶子库能够精确上报原因，而无需依赖宿主的
/// 本地化服务。</para>
/// </summary>
/// <remarks>
/// The English text stays in <see cref="Exception.Message"/> because it is what a stack trace and a log reader see.
/// The host maps <see cref="ErrorCode"/> onto localized text for the dialog and copies the message into the log, so a
/// leaf library never has to know the UI language.
/// <para>英文文本保留在 <see cref="Exception.Message"/> 中，因为堆栈跟踪与日志读取者看到的是它。宿主把
/// <see cref="ErrorCode"/> 映射为弹窗的本地化文案，并把消息复制进日志，因此叶子库无需了解界面语言。</para>
/// </remarks>
public abstract class DiagnosticException : Exception
{
    /// <summary>
    /// Creates the exception with a code and an English diagnostic message.
    /// <para>以错误码与英文诊断消息创建异常。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code. <para>稳定的失败错误码。</para></param>
    /// <param name="message">English diagnostic text, kept verbatim for logs and stack traces.
    /// <para>英文诊断文本，原样保留给日志与堆栈跟踪。</para></param>
    protected DiagnosticException(ErrorCode errorCode, string message) : base(message)
        => ErrorCode = errorCode;

    /// <summary>
    /// Creates the exception with a code, an English diagnostic message and the underlying cause.
    /// <para>以错误码、英文诊断消息与根本原因创建异常。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code. <para>稳定的失败错误码。</para></param>
    /// <param name="message">English diagnostic text, kept verbatim for logs and stack traces.
    /// <para>英文诊断文本，原样保留给日志与堆栈跟踪。</para></param>
    /// <param name="innerException">The cause being wrapped; may be <see langword="null"/> when the failure has no
    /// underlying cause. <para>被包装的根本原因；失败没有底层原因时可以为 <see langword="null"/>。</para></param>
    protected DiagnosticException(ErrorCode errorCode, string message, Exception? innerException)
        : base(message, innerException) => ErrorCode = errorCode;

    /// <summary>
    /// Gets the stable failure code that identifies this failure across languages and versions.
    /// <para>获取在跨语言与跨版本时标识该失败的稳定错误码。</para>
    /// </summary>
    /// <value>The canonical failure code. <para>规范失败错误码。</para></value>
    public ErrorCode ErrorCode { get; }
}