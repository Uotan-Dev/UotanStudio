namespace UotanStudio.RegexInfer;

/// <summary>
/// Configures pattern generation and confidence scoring.
/// <para>配置正则表达式生成与置信度计算。</para>
/// </summary>
public sealed class RegexInferenceOptions
{
    /// <summary>Gets or sets the node budget. Inference does not enforce this value.
    /// <para>获取或设置节点预算。推导过程不使用该值限制搜索。</para></summary>
    public int MaxNodes { get; set; } = 200000;

    /// <summary>Gets or sets the requested result count. Inference returns at most one candidate regardless of this value.
    /// <para>获取或设置请求的结果数。无论该值如何，推导最多返回一个候选。</para></summary>
    public int TopResults { get; set; } = 1;

    /// <summary>Gets or sets the pattern length scale for the brevity score, not a length limit.
    /// <para>获取或设置简洁度评分使用的正则长度尺度，不限制输出长度。</para></summary>
    public int MaxOutputLength { get; set; } = 512;

    /// <summary>Gets or sets the trace count scale for the support score, clamped to at least one. It does not limit trace generation.
    /// <para>获取或设置支撑度评分的轨迹数尺度。计算时至少取 1，不限制轨迹生成。</para></summary>
    public int MaxTraceLength { get; set; } = 200;

    /// <summary>
    /// Shortest constant text eligible for collapsing into a character class.
    /// <para>可折叠为字符类的最短常量文本长度。</para>
    /// </summary>
    /// <value>
    /// A non-negative threshold compared against the longest constant text shared by the traces at one
    /// position; text shorter than this is emitted verbatim. The default is 1.
    /// <para>非负阈值，与轨迹在同一位置上共享的最长常量文本长度比较；短于该值的文本原样输出。默认为 1。</para>
    /// </value>
    public int MinConstantLength { get; set; } = 1;

    /// <summary>
    /// Whether <c>*</c> repetitions are enabled.
    /// <para>是否启用 <c>*</c> 重复。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> allows zero-or-more repetitions. The default is <see langword="true"/>.
    /// <para><see langword="true"/> 允许零次或多次重复。默认为 <see langword="true"/>。</para>
    /// </value>
    public bool AllowStar { get; set; } = true;

    /// <summary>
    /// Whether <c>+</c> repetitions are enabled.
    /// <para>是否启用 <c>+</c> 重复。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> allows one-or-more repetitions. The default is <see langword="true"/>.
    /// <para><see langword="true"/> 允许一次或多次重复。默认为 <see langword="true"/>。</para>
    /// </value>
    public bool AllowPlus { get; set; } = true;

    /// <summary>
    /// Whether start and end anchors are preferred when they hold for every trace.
    /// <para>当所有轨迹都满足时是否优先输出首尾锚点。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> wraps the result in <c>^</c> and <c>$</c> when every trace consumes the whole
    /// input, which is the usual case for whole-line extraction. The default is <see langword="true"/>.
    /// <para><see langword="true"/> 时，若所有轨迹都消费完整输入，则给结果加上 <c>^</c> 与 <c>$</c>，这也是整行提取的常见情形。默认为 <see langword="true"/>。</para>
    /// </value>
    public bool PreferAnchors { get; set; } = true;
}