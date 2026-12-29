namespace UotanStudio.RegexInfer;

/// <summary>
/// Full result of one inference run, exposing both the ranked candidates and the raw evidence counts.
/// <para>一次推理运行的完整结果，既暴露排序后的候选，也暴露原始证据计数。</para>
/// </summary>
public sealed class RegexInferenceResult
{
    /// <summary>Collects the inferred candidates and evidence counts. <para>汇总推导候选和证据计数。</para></summary>
    /// <param name="positiveTotal">How many positive examples were supplied. <para>提供的正例数量。</para></param>
    /// <param name="candidates">The ranked candidates. <para>排序后的候选列表。</para></param>
    /// <param name="traceCount">How many traces the search analysed. <para>搜索分析过的轨迹数量。</para></param>
    internal RegexInferenceResult(int positiveTotal, IReadOnlyList<InferredRegex> candidates, int traceCount)
    {
        PositiveTotal = positiveTotal;
        Candidates = candidates;
        TraceCount = traceCount;
    }

    /// <summary>How many positive examples were supplied. <para>提供的正例数量。</para></summary>
    /// <value>The number of expected outputs handed to the engine. <para>交给引擎的期望输出数量。</para></value>
    public int PositiveTotal { get; }

    /// <summary>How many traces the search analysed. <para>搜索分析过的轨迹数量。</para></summary>
    /// <value>
    /// The number of traces generated from the positive examples.
    /// <para>根据正例生成的轨迹总数。</para>
    /// </value>
    public int TraceCount { get; }

    /// <summary>The ranked candidates. <para>排序后的候选列表。</para></summary>
    /// <value>
    /// One candidate if the pattern captures every positive example; otherwise an empty list.
    /// <para>正则能精确提取全部正例时包含一个候选，否则为空列表。</para>
    /// </value>
    public IReadOnlyList<InferredRegex> Candidates { get; }
}