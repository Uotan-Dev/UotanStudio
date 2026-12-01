using System.Net.Sockets;
using System.Security.Cryptography;
using UotanStudio.Diagnostics;

namespace UotanStudio.Services;

/// <summary>
/// Formats user-facing failures without changing exceptions or diagnostic log messages.
/// <para>格式化面向用户的失败信息，不改动异常内容与诊断日志文本。</para>
/// </summary>
internal static class UserError
{
    /// <summary>
    /// Localizes the explanation and labels the unchanged original message as diagnostic detail.
    /// <para>本地化说明文字，并把保持原样的原始消息标注为诊断细节。</para>
    /// </summary>
    /// <param name="exception">
    /// Exception whose message is reported.
    /// <para>要上报其消息的异常。</para>
    /// </param>
    /// <param name="summaryKey">
    /// Optional localization key overriding the inferred one.
    /// <para>可选的本地化键，用于覆盖推断出的键。</para>
    /// </param>
    /// <param name="arguments">
    /// Values substituted into the localized summary.
    /// <para>填入本地化摘要的替换值。</para>
    /// </param>
    /// <returns>
    /// The localized summary followed by the original detail.
    /// <para>本地化摘要及其后的原始细节。</para>
    /// </returns>
    internal static string Describe(Exception exception, string? summaryKey = null, params object[] arguments)
        => Describe(exception, LanguageService.Instance.GetString, summaryKey, arguments);

    /// <summary>
    /// Localizes the explanation and labels the unchanged original message as diagnostic detail.
    /// <para>本地化说明文字，并把保持原样的原始消息标注为诊断细节。</para>
    /// </summary>
    /// <param name="exception">
    /// Exception whose message is reported.
    /// <para>要上报其消息的异常。</para>
    /// </param>
    /// <param name="text">
    /// Resolves a localization key to display text.
    /// <para>把本地化键解析为显示文本。</para>
    /// </param>
    /// <param name="summaryKey">
    /// Optional localization key overriding the inferred one.
    /// <para>可选的本地化键，用于覆盖推断出的键。</para>
    /// </param>
    /// <param name="arguments">
    /// Values substituted into the localized summary.
    /// <para>填入本地化摘要的替换值。</para>
    /// </param>
    /// <returns>
    /// The localized summary followed by the original detail.
    /// <para>本地化摘要及其后的原始细节。</para>
    /// </returns>
    internal static string Describe(Exception exception, Func<string, string> text, string? summaryKey = null, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var cause = exception is AggregateException aggregate && aggregate.InnerExceptions.Count == 1
            ? aggregate.InnerExceptions[0] : exception;
        var key = summaryKey ?? KeyForResolvedCode(cause) ?? cause switch
        {
            OperationCanceledException => "UserError_Cancelled",
            TimeoutException => "UserError_Timeout",
            FileNotFoundException or DirectoryNotFoundException => "UserError_NotFound",
            UnauthorizedAccessException or System.Security.SecurityException => "UserError_AccessDenied",
            SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "UserError_ConnectionRefused",
            SocketException or HttpRequestException => "UserError_ConnectionFailed",
            EndOfStreamException or InvalidDataException or FormatException or System.Text.Json.JsonException or System.Xml.XmlException => "UserError_InvalidData",
            CryptographicException => "UserError_Cryptography",
            NotSupportedException => "UserError_NotSupported",
            ArgumentException => "UserError_InvalidInput",
            IOException => "UserError_Io",
            _ => "UserError_OperationFailed"
        };
        ReportDiagnostic(exception, key, null);
        return WithDetails(null, text, key, arguments);
    }

    /// <summary>
    /// Returns the localization key for a failure that carries a code, either through the diagnostic base type or through
    /// <see cref="ErrorCodeTag"/>; <see langword="null"/> when it carries none and the CLR type decides.
    /// <para>返回携带错误码的失败对应的本地化键——错误码可以来自诊断基类型或 <see cref="ErrorCodeTag"/>；不携带错误码、
    /// 由 CLR 类型决定时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="exception">The failure being classified. <para>正在归类的失败。</para></param>
    /// <returns>The coded key, or <see langword="null"/> when the failure has no code.
    /// <para>带码的键；失败没有错误码时为 <see langword="null"/>。</para></returns>
    private static string? KeyForResolvedCode(Exception exception)
        => ErrorCodeTag.Resolve(exception) is { } code ? LocalizationKeyFor(code) : null;

    /// <summary>
    /// Reports a failure that was detected at a byte offset: the English text and a bounded hexadecimal excerpt around
    /// that offset go to the log, while the returned dialog text stays purely localized.
    /// <para>上报在某个字节偏移处检测到的失败：英文文本与该偏移附近有界的十六进制片段写入日志，返回的弹窗文案仍为纯
    /// 本地化内容。</para>
    /// </summary>
    /// <param name="exception">The failure being reported.<para>正在上报的失败。</para></param>
    /// <param name="data">Buffer the failure was detected in; may be empty when no bytes are available.
    /// <para>检测到失败的缓冲区；没有字节可用时可以为空。</para></param>
    /// <param name="offset">Byte offset the failure was detected at.
    /// <para>检测到失败的字节偏移。</para></param>
    /// <param name="summaryKey">Localization key of the sentence shown to the user.
    /// <para>展示给用户的本地化键。</para></param>
    /// <param name="arguments">Values substituted into the localized sentence.
    /// <para>填入本地化文案的替换值。</para></param>
    /// <returns>The localized sentence with no English text and no hex excerpt.
    /// <para>本地化文案，不含英文文本与十六进制片段。</para></returns>
    internal static string DescribeAt(Exception exception, ReadOnlySpan<byte> data, long offset,
        string summaryKey = "UserError_OperationFailed", params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var key = summaryKey;
        ReportDiagnostic(exception, key, DiagnosticExcerpt.Capture(data, offset));
        return WithDetails(null, LanguageService.Instance.GetString, key, arguments);
    }

    /// <summary>
    /// Writes the English diagnostic text behind a user-facing failure to the unified log, so the dialog can stay
    /// localized while the raw evidence survives for troubleshooting.
    /// <para>把面向用户的失败背后的英文诊断文本写入统一日志，使弹窗保持本地化，同时原始证据仍可用于排查。</para>
    /// </summary>
    /// <param name="exception">The failure being reported.<para>正在上报的失败。</para></param>
    /// <param name="summaryKey">Localization key selected for the dialog sentence.
    /// <para>为弹窗文案选定的本地化键。</para></param>
    /// <param name="excerpt">Bounded bytes around the failure offset, or <see langword="null"/> when not applicable.
    /// <para>失败偏移附近有界的字节；不适用时为 <see langword="null"/>。</para></param>
    private static void ReportDiagnostic(Exception exception, string summaryKey, DiagnosticExcerpt? excerpt)
    {
        if (!LogService.Instance.IsEnabled(LogLevel.Error))
        {
            return;
        }

        var detail = DescribeInner(exception);
        var entry = excerpt is { Text.Length: > 0 } bytes
            ? $"{summaryKey}: {detail}{Environment.NewLine}{bytes.Text}"
            : $"{summaryKey}: {detail}";
        LogService.Instance.Write(LogLevel.Error, "UserError", entry);
    }

    /// <summary>
    /// Reports a failure the way the application wants it split: the English diagnostic text goes to the unified log,
    /// and the returned value is the localized sentence the dialog shows. When the failure carries an offset, the bytes
    /// around it are appended to the log entry so the raw evidence survives outside the user's screen.
    /// <para>按应用期望的方式上报失败：英文诊断文本写入统一日志，返回值是弹窗显示的本地化文案。失败带有偏移时，会把
    /// 该偏移附近的字节追加到日志条目，使原始证据保留在用户界面之外。</para>
    /// </summary>
    /// <param name="exception">The failure being reported.<para>正在上报的失败。</para></param>
    /// <param name="source">Log source name recorded with the diagnostic entry.
    /// <para>诊断条目记录的日志来源名称。</para></param>
    /// <param name="summaryKey">Localization key of the sentence shown to the user.
    /// <para>展示给用户的本地化键。</para></param>
    /// <param name="arguments">Values substituted into the localized sentence.
    /// <para>填入本地化文案的替换值。</para></param>
    /// <returns>The localized sentence with no English diagnostic text, no detail label, and no hex excerpt.
    /// <para>本地化文案，不含英文诊断文本、细节标签与十六进制片段。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.
    /// <para><paramref name="exception"/> 为 <see langword="null"/>。</para></exception>
    internal static string DescribeAndLog(Exception exception, string source,
        string summaryKey = "UserError_OperationFailed", params object[] arguments)
        => DescribeAndLog(exception, source, diagnosticBytes: null, LanguageService.Instance.GetString,
            summaryKey, arguments);

    /// <summary>
    /// Reports a failure the way the application wants it split, resolving the localized sentence through
    /// <paramref name="text"/> so a caller can supply its own localizer.
    /// <para>按应用期望的方式上报失败，并通过 <paramref name="text"/> 解析本地化文案，使调用方可以提供自己的本地化器。</para>
    /// </summary>
    /// <param name="exception">The failure being reported.<para>正在上报的失败。</para></param>
    /// <param name="source">Log source name recorded with the diagnostic entry.
    /// <para>诊断条目记录的日志来源名称。</para></param>
    /// <param name="diagnosticBytes">Raw bytes around the failure offset; <see langword="null"/> when unavailable.
    /// <para>失败偏移附近的原始字节；不可用时为 <see langword="null"/>。</para></param>
    /// <param name="text">Resolves a localization key to display text.
    /// <para>把本地化键解析为显示文本。</para></param>
    /// <param name="summaryKey">Localization key of the sentence shown to the user.
    /// <para>展示给用户的本地化键。</para></param>
    /// <param name="arguments">Values substituted into the localized sentence.
    /// <para>填入本地化文案的替换值。</para></param>
    /// <returns>The localized sentence with no English diagnostic text, no detail label, and no hex excerpt.
    /// <para>本地化文案，不含英文诊断文本、细节标签与十六进制片段。</para></returns>
    internal static string DescribeAndLog(Exception exception, string source, DiagnosticExcerpt? diagnosticBytes,
        Func<string, string> text, string summaryKey = "UserError_OperationFailed", params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ReportDiagnostic(exception, summaryKey, diagnosticBytes);
        return arguments.Length == 0 ? text(summaryKey) : string.Format(text(summaryKey), arguments);
    }

    /// <summary>
    /// Resolves the localization key for a stable failure code, so a coded exception shows a precise localized
    /// sentence instead of the generic category of its CLR type.
    /// <para>解析稳定失败码对应的本地化键，使带错误码的异常显示精确的本地化文案，而不是其 CLR 类型的通用归类。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code carried by the exception.
    /// <para>异常携带的稳定失败码。</para></param>
    /// <returns>The localization key; the generic operation key when the code has no dedicated entry.
    /// <para>本地化键；该错误码没有专用条目时返回通用操作键。</para></returns>
    private static string LocalizationKeyFor(ErrorCode errorCode)
    {
        var suffix = ErrorCodeResourceSuffix(errorCode.ToString());
        return suffix is null ? "UserError_OperationFailed" : "ErrorCode_" + suffix;
    }

    /// <summary>
    /// Derives the resource suffix for a code by replacing the separators of <c>module.format.reason</c> with the
    /// underscores the generated resource tables use.
    /// <para>把 <c>module.format.reason</c> 的分隔符替换成生成资源表使用的下划线，得到资源后缀。</para>
    /// </summary>
    /// <param name="code">Canonical code text, possibly empty. <para>规范错误码文本，可能为空。</para></param>
    /// <returns>The suffix, or <see langword="null"/> when the code carries no parts.
    /// <para>后缀；错误码没有有效段时为 <see langword="null"/>。</para></returns>
    private static string? ErrorCodeResourceSuffix(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var parts = code.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join('_', parts);
    }

    /// <summary>
    /// Returns the original message of the innermost exception, without any localized summary, detail label, or
    /// prefix. Surfaces that show a raw failure on their own read this instead of <see cref="Describe"/>.
    /// <para>直接返回最内层异常的原始消息，不带任何本地化摘要、细节标签或前缀。自行展示原始失败的界面读取该结果
    /// 而不是 <see cref="Describe"/>。</para>
    /// </summary>
    /// <param name="exception">The exception whose innermost message is reported.
    /// <para>要上报其最内层消息的异常。</para></param>
    /// <returns>The innermost message, or the exception type name when every message is blank.
    /// <para>最内层的消息；所有消息都为空白时返回异常类型名。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.
    /// <para><paramref name="exception"/> 为 <see langword="null"/>。</para></exception>
    internal static string DescribeInner(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var cause = exception;
        while (NextCause(cause) is { } inner)
        {
            cause = inner;
        }

        return string.IsNullOrWhiteSpace(cause.Message) ? cause.GetType().Name : cause.Message.Trim();
    }

    /// <summary>
    /// Resolves the next cause to report while unwrapping a failure: the first inner exception of an aggregate, or the
    /// single inner exception of any other wrapper.
    /// <para>解包失败时解析下一个要上报的原因：聚合异常的首个内部异常，或其它包装异常的唯一内部异常。</para>
    /// </summary>
    /// <param name="exception">The exception being unwrapped.<para>正在解包的异常。</para></param>
    /// <returns>The next cause, or <see langword="null"/> at the innermost exception.
    /// <para>下一个原因；已是最内层异常时为 <see langword="null"/>。</para></returns>
    private static Exception? NextCause(Exception exception) => exception switch
    {
        AggregateException { InnerExceptions.Count: > 0 } aggregate => aggregate.InnerExceptions[0],
        { InnerException: { } inner } => inner,
        _ => null,
    };

    /// <summary>
    /// Displays a backend result as original detail below a localized operation summary.
    /// <para>把后端结果作为原始细节显示在本地化的操作摘要之下。</para>
    /// </summary>
    /// <param name="details">
    /// Original detail text, possibly empty.
    /// <para>原始细节文本，可以为空。</para>
    /// </param>
    /// <param name="summaryKey">
    /// Localization key of the operation summary.
    /// <para>操作摘要的本地化键。</para>
    /// </param>
    /// <param name="arguments">
    /// Values substituted into the localized summary.
    /// <para>填入本地化摘要的替换值。</para>
    /// </param>
    /// <returns>
    /// The summary, followed by the detail when one exists.
    /// <para>摘要文本；存在细节时附于其后。</para>
    /// </returns>
    internal static string WithDetails(string? details, string summaryKey = "UserError_OperationFailed", params object[] arguments)
        => WithDetails(details, LanguageService.Instance.GetString, summaryKey, arguments);

    /// <summary>
    /// Displays a backend result as original detail below a localized operation summary.
    /// <para>把后端结果作为原始细节显示在本地化的操作摘要之下。</para>
    /// </summary>
    /// <param name="details">
    /// Original detail text, possibly empty.
    /// <para>原始细节文本，可以为空。</para>
    /// </param>
    /// <param name="text">
    /// Resolves a localization key to display text.
    /// <para>把本地化键解析为显示文本。</para>
    /// </param>
    /// <param name="summaryKey">
    /// Localization key of the operation summary.
    /// <para>操作摘要的本地化键。</para>
    /// </param>
    /// <param name="arguments">
    /// Values substituted into the localized summary.
    /// <para>填入本地化摘要的替换值。</para>
    /// </param>
    /// <returns>
    /// The summary, followed by the detail when one exists.
    /// <para>摘要文本；存在细节时附于其后。</para>
    /// </returns>
    internal static string WithDetails(string? details, Func<string, string> text, string summaryKey, params object[] arguments)
    {
        var summary = arguments.Length == 0 ? text(summaryKey) : string.Format(text(summaryKey), arguments);
        return string.IsNullOrWhiteSpace(details) ? summary
            : summary + Environment.NewLine + text("UserError_Details") + Environment.NewLine + details;
    }
}