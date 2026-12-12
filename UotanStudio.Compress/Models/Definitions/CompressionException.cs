using UotanStudio.Diagnostics;

namespace UotanStudio.Compress.Models.Definitions;

/// <summary>
/// Signals a failure raised by the compression or decompression pipelines. Every failure carries a stable
/// <see cref="DiagnosticException.ErrorCode"/> so the host can localize the dialog while the English text keeps going
/// to the log.
/// <para>表示压缩或解压流程中发生的失败。每个失败都携带稳定的 <see cref="DiagnosticException.ErrorCode"/>，使宿主
/// 可以本地化弹窗，同时英文文本继续写入日志。</para>
/// </summary>
public class CompressionException : DiagnosticException
{
    /// <summary>
    /// The code reported when a caller raises this exception without naming a more precise one.
    /// <para>调用方未指定更精确错误码时上报的错误码。</para>
    /// </summary>
    public static readonly ErrorCode Unspecified = ErrorCode.Create("comp", "general", "failed");

    /// <summary>
    /// Creates the exception with an error message and an unspecified code.
    /// <para>以错误消息与未指定错误码创建异常。</para>
    /// </summary>
    /// <param name="message">Message describing the failure. <para>描述失败原因的消息。</para></param>
    public CompressionException(string message) : base(Unspecified, message) { }

    /// <summary>
    /// Creates the exception with an error message, an unspecified code and an inner exception.
    /// <para>以错误消息、未指定错误码与内部异常创建异常。</para>
    /// </summary>
    /// <param name="message">Message describing the failure. <para>描述失败原因的消息。</para></param>
    /// <param name="innerException">The underlying cause being wrapped. <para>被包装的根本原因异常。</para></param>
    public CompressionException(string message, Exception innerException) : base(Unspecified, message, innerException) { }

    /// <summary>
    /// Creates the exception with a stable failure code and an English diagnostic message.
    /// <para>以稳定错误码与英文诊断消息创建异常。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code, for example <c>comp.lz4.magic_invalid</c>.
    /// <para>稳定的错误码，例如 <c>comp.lz4.magic_invalid</c>。</para></param>
    /// <param name="message">English diagnostic text, kept verbatim for logs and stack traces.
    /// <para>英文诊断文本，原样保留给日志与堆栈跟踪。</para></param>
    public CompressionException(ErrorCode errorCode, string message) : base(errorCode, message) { }

    /// <summary>
    /// Creates the exception with a stable failure code, an English diagnostic message and the underlying cause.
    /// <para>以稳定错误码、英文诊断消息与根本原因创建异常。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code, for example <c>comp.lz4.magic_invalid</c>.
    /// <para>稳定的错误码，例如 <c>comp.lz4.magic_invalid</c>。</para></param>
    /// <param name="message">English diagnostic text, kept verbatim for logs and stack traces.
    /// <para>英文诊断文本，原样保留给日志与堆栈跟踪。</para></param>
    /// <param name="innerException">The underlying cause being wrapped. <para>被包装的根本原因异常。</para></param>
    public CompressionException(ErrorCode errorCode, string message, Exception innerException)
        : base(errorCode, message, innerException) { }
}