namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// One progress report of an Amlogic flash or verify run.
/// <para>一次 Amlogic 烧录或校验运行的单条进度报告。</para>
/// </summary>
/// <param name="Stage">Run stage: <c>identify</c>, <c>romboot</c>, <c>load</c>, <c>erase</c>, <c>download</c>,
/// <c>verify</c>, <c>complete</c>, <c>skip</c> or <c>done</c>.
/// <para>运行阶段：<c>identify</c>、<c>romboot</c>、<c>load</c>、<c>erase</c>、<c>download</c>、<c>verify</c>、
/// <c>complete</c>、<c>skip</c> 或 <c>done</c>。</para></param>
/// <param name="Detail">Human-readable status line. <para>人类可读的状态行。</para></param>
/// <param name="CompletedBytes">Cumulative payload bytes completed for the current transfer, or <c>0</c> when the
/// stage carries no byte progress. <para>当前传输已完成的累计负载字节；阶段没有字节进度时为 <c>0</c>。</para></param>
/// <param name="TotalBytes">Total payload bytes of the current transfer, or <c>0</c> when unknown.
/// <para>当前传输的负载总字节；未知时为 <c>0</c>。</para></param>
public sealed record AmlogicFlashProgress(string Stage, string Detail, long CompletedBytes, long TotalBytes);