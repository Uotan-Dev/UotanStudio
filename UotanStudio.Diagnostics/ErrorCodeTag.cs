namespace UotanStudio.Diagnostics;

/// <summary>
/// Attaches a stable <see cref="ErrorCode"/> to an exception that already exists, without changing its CLR type. A
/// library whose public surface and internal <c>catch</c> clauses are built on BCL exception types uses this so the host
/// can still pick a precise localized sentence, because replacing those types would break every existing catch.
/// <para>给已存在的异常附加稳定 <see cref="ErrorCode"/>，而不改变其 CLR 类型。公共形态与内部 <c>catch</c> 都建立在
/// BCL 异常类型上的库使用该机制，使宿主仍能选取精确的本地化文案；替换这些类型会破坏每一个既有的 catch。</para>
/// </summary>
public static class ErrorCodeTag
{
    private const string DataKey = "UotanStudio.Diagnostics.ErrorCode";

    /// <summary>
    /// Attaches <paramref name="errorCode"/> to <paramref name="exception"/> and returns the same instance, so a throw
    /// site reads as one expression. Returns the exception unchanged when it is already a
    /// <see cref="DiagnosticException"/>, whose own code always wins.
    /// <para>把 <paramref name="errorCode"/> 附加到 <paramref name="exception"/> 并返回同一实例，使抛出点可写成单个
    /// 表达式。该异常已是 <see cref="DiagnosticException"/> 时原样返回，因为其自身错误码始终优先。</para>
    /// </summary>
    /// <param name="exception">The exception to tag. <para>要附加错误码的异常。</para></param>
    /// <param name="errorCode">The stable failure code. <para>稳定的失败错误码。</para></param>
    /// <returns>The same exception instance. <para>同一个异常实例。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.
    /// <para><paramref name="exception"/> 为 <see langword="null"/>。</para></exception>
    public static TException Tag<TException>(TException exception, ErrorCode errorCode)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is not DiagnosticException && errorCode.ToString().Length > 0)
        {
            exception.Data[DataKey] = errorCode;
        }

        return exception;
    }

    /// <summary>
    /// Reads the code attached by <see cref="Tag{TException}"/>, so the host can localize a failure whose type carries
    /// no code of its own.
    /// <para>读取由 <see cref="Tag{TException}"/> 附加的错误码，使宿主可以本地化自身类型不带错误码的失败。</para>
    /// </summary>
    /// <param name="exception">The exception to inspect. <para>要检查的异常。</para></param>
    /// <returns>The attached code, or <see langword="null"/> when the exception was never tagged.
    /// <para>附加的错误码；该异常从未被附加时为 <see langword="null"/>。</para></returns>
    public static ErrorCode? Read(Exception? exception)
        => exception is not null && exception.Data[DataKey] is ErrorCode code ? code : null;

    /// <summary>
    /// Resolves the code for an exception and its causes: the exception's own <see cref="DiagnosticException.ErrorCode"/>
    /// first, then any code attached by <see cref="Tag{TException}"/>, walking inward so a wrapper does not hide the
    /// precise cause.
    /// <para>解析异常及其原因的码：优先取异常自身的 <see cref="DiagnosticException.ErrorCode"/>，其次取由
    /// <see cref="Tag{TException}"/> 附加的码，并向内遍历，使包装异常不会掩盖精确原因。</para>
    /// </summary>
    /// <param name="exception">The exception to inspect. <para>要检查的异常。</para></param>
    /// <returns>The most specific code found, or <see langword="null"/> when none is available.
    /// <para>找到的最具体错误码；没有任何可用码时为 <see langword="null"/>。</para></returns>
    public static ErrorCode? Resolve(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DiagnosticException diagnostic)
            {
                return diagnostic.ErrorCode;
            }

            if (Read(current) is { } attached)
            {
                return attached;
            }
        }

        return null;
    }
}