namespace UotanStudio.RegexInfer.PatternTrace;

internal readonly struct Trace
{
    /// <summary>Records a positive example’s segments and output positions. <para>记录正例的分段和输出位置。</para></summary>
    /// <param name="segments">The alternating fragments. <para>交替片段序列。</para></param>
    /// <param name="outputSegmentIndices">Indices into <paramref name="segments"/> that belong to the output. <para><paramref name="segments"/> 中属于输出的片段下标。</para></param>
    /// <param name="positiveIndex">Index of the positive example this trace came from. <para>本轨迹来源正例的下标。</para></param>
    public Trace(string[] segments, int[] outputSegmentIndices, int positiveIndex)
    {
        Segments = segments;
        OutputSegmentIndices = outputSegmentIndices;
        PositiveIndex = positiveIndex;
    }

    /// <summary>The alternating fragments. <para>交替片段序列。</para></summary>
    public string[] Segments { get; }

    /// <summary>Indices into <see cref="Segments"/> that belong to the output. <para><see cref="Segments"/> 中属于输出的片段下标。</para></summary>
    public int[] OutputSegmentIndices { get; }

    /// <summary>Index of the positive example this trace came from. <para>本轨迹来源正例的下标。</para></summary>
    public int PositiveIndex { get; }

    /// <summary>The concatenation of the marked output fragments. <para>被标记为输出的片段拼接结果。</para></summary>
    /// <value>The string this trace is expected to produce. <para>本轨迹预期产出的字符串。</para></value>
    public string Output
    {
        get
        {
            var builder = new System.Text.StringBuilder();
            foreach (var index in OutputSegmentIndices)
            {
                builder.Append(Segments[index]);
            }

            return builder.ToString();
        }
    }
}