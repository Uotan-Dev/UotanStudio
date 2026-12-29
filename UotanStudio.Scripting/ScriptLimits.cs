namespace UotanStudio.Scripting;

/// <summary>
/// Bounded resource profile for one untrusted script execution.
/// <para>一次不可信脚本执行所使用的有界资源画像。</para>
/// </summary>
public sealed record ScriptLimits
{
    /// <summary>Conservative defaults used when the host supplies no override.
    /// <para>宿主未覆盖时使用的保守默认值。</para></summary>
    public static ScriptLimits Default { get; } = new();

    /// <summary>Maximum wall-clock time for one script operation.
    /// <para>单次脚本操作允许的最长挂钟时间。</para></summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Maximum number of executed statements.
    /// <para>允许执行的最大语句数。</para></summary>
    public int MaxStatements { get; init; } = 50_000;

    /// <summary>Maximum managed bytes the script may allocate.
    /// <para>脚本可分配的最大托管字节数。</para></summary>
    public long MaxMemoryBytes { get; init; } = 16_000_000;

    /// <summary>Maximum JavaScript call depth.
    /// <para>允许的最大 JavaScript 调用深度。</para></summary>
    public int MaxRecursionDepth { get; init; } = 64;

    /// <summary>Maximum accepted source length in characters.
    /// <para>接受的脚本源码最大字符数。</para></summary>
    public int MaxSourceLength { get; init; } = 100_000;

    /// <summary>Maximum accepted input JSON length in characters.
    /// <para>接受的输入 JSON 最大字符数。</para></summary>
    public int MaxInputLength { get; init; } = 100_000;

    /// <summary>Maximum accepted output JSON length in characters.
    /// <para>接受的输出 JSON 最大字符数。</para></summary>
    public int MaxResultLength { get; init; } = 65_536;

    /// <summary>Maximum accepted abstract syntax tree node count.
    /// <para>接受的抽象语法树节点数上限。</para></summary>
    public int MaxNodeCount { get; init; } = 25_000;

    /// <summary>Maximum retained log entries for one execution.
    /// <para>一次执行保留的最大日志条数。</para></summary>
    public int MaxLogEntries { get; init; } = 200;

    /// <summary>Maximum characters accepted in one script log message.
    /// <para>单条脚本日志消息接受的最大字符数。</para></summary>
    public int MaxLogMessageLength { get; init; } = 2_048;

    /// <summary>Maximum number of host-operation calls during one execution.
    /// <para>一次执行期间允许的最大宿主操作调用次数。</para></summary>
    public int MaxHostCalls { get; init; } = 1_000;

    /// <summary>Maximum nesting depth accepted for input and output JSON.
    /// <para>输入与输出 JSON 接受的最大嵌套深度。</para></summary>
    public int MaxJsonDepth { get; init; } = 32;

    /// <summary>Maximum accepted array length or object property count in one JSON value.
    /// <para>单个 JSON 值接受的最大数组长度或对象属性数。</para></summary>
    public int MaxJsonCollectionItems { get; init; } = 4_096;
}