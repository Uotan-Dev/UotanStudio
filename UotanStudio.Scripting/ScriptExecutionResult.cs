namespace UotanStudio.Scripting;

/// <summary>
/// Outcome of one bounded script execution.
/// <para>一次有界脚本执行的结果。</para>
/// </summary>
public sealed record ScriptExecutionResult
{
    /// <summary>Whether the script completed and produced a valid bounded JSON result.
    /// <para>脚本是否完成并产生了有效的有界 JSON 结果。</para></summary>
    public bool Success { get; init; }

    /// <summary>Bounded JSON text returned by the script, or null on failure.
    /// <para>脚本返回的有界 JSON 文本；失败时为 null。</para></summary>
    public string? Output { get; init; }

    /// <summary>User-readable error text on failure.
    /// <para>失败时的用户可读错误文本。</para></summary>
    public string? Error { get; init; }

    /// <summary>Log entries emitted through the bounded log operation.
    /// <para>通过有界日志操作产生的日志条目。</para></summary>
    public IReadOnlyList<ScriptLogEntry> Logs { get; init; } = [];

    /// <summary>Creates a successful result carrying validated JSON text.
    /// <para>创建携带已校验 JSON 文本的成功结果。</para></summary>
    public static ScriptExecutionResult Succeeded(string output, IReadOnlyList<ScriptLogEntry> logs) =>
        new() { Success = true, Output = output, Logs = logs };

    /// <summary>Creates a failed result while preserving collected logs.
    /// <para>创建失败结果并保留已收集日志。</para></summary>
    public static ScriptExecutionResult Failed(string error, IReadOnlyList<ScriptLogEntry> logs) =>
        new() { Success = false, Error = error, Logs = logs };
}

/// <summary>Severity of one script log entry.
/// <para>脚本日志条目的级别。</para></summary>
public enum ScriptLogLevel
{
    /// <summary>Informational message. <para>提示消息。</para></summary>
    Info,

    /// <summary>Warning message. <para>警告消息。</para></summary>
    Warn,

    /// <summary>Error message. <para>错误消息。</para></summary>
    Error
}

/// <summary>One bounded log entry produced by a script.
/// <para>脚本产生的一条有界日志。</para></summary>
public sealed record ScriptLogEntry(ScriptLogLevel Level, string Message);