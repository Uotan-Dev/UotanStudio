namespace UotanStudio.Services.Ui.Workspace;

/// <summary>
/// Outcome of the dirty-document confirmation that runs before the workspace closes.
/// <para>工作区关闭前对脏文档进行确认的结果。</para>
/// </summary>
internal enum CloseConfirmOutcome
{
    /// <summary>Every dirty document was saved or its changes were explicitly discarded.
    /// <para>每个脏文档都已保存或其修改已被明确放弃。</para></summary>
    Confirmed,

    /// <summary>The user cancelled, so closing must stop without an error.
    /// <para>用户取消了操作，关闭应当停止且不视为错误。</para></summary>
    Declined,

    /// <summary>No window was available to ask, so the confirmation never happened.
    /// <para>没有可用窗口来询问，确认实际上没有发生。</para></summary>
    Unavailable
}

/// <summary>
/// How the save that runs before shutdown ended.
/// <para>退出前保存的结束状态。</para>
/// </summary>
internal enum CloseSaveStatus
{
    /// <summary>Project and session data reached the disk.
    /// <para>工程与会话数据已写入磁盘。</para></summary>
    Saved,

    /// <summary>The user declined the dirty-document prompt.
    /// <para>用户放弃了脏文档提示。</para></summary>
    Cancelled,

    /// <summary>A step threw or reported failure; <see cref="CloseSaveResult.Detail"/> carries the reason.
    /// <para>某一步抛出异常或报告失败；原因在 <see cref="CloseSaveResult.Detail"/> 中。</para></summary>
    Failed,

    /// <summary>The save exceeded the close budget and may still be running.
    /// <para>保存超过关闭预算，且可能仍在运行。</para></summary>
    TimedOut
}

/// <summary>
/// Result of <c>SaveOnCloseAsync</c>, so the window can tell a user cancellation from a failure instead of
/// treating every <see langword="false"/> as "stay open silently".
/// <para><c>SaveOnCloseAsync</c> 的结果，使窗口能区分用户取消与保存失败，而不是把所有 <see langword="false"/> 都当成静默留在原地。</para>
/// </summary>
/// <param name="Status">How the save ended. <para>保存的结束状态。</para></param>
/// <param name="Detail">Human-readable failure reason, or <see langword="null"/>.
/// <para>可读的失败原因；没有时为 <see langword="null"/>。</para></param>
internal readonly record struct CloseSaveResult(CloseSaveStatus Status, string? Detail)
{
    internal static CloseSaveResult Saved { get; } = new(CloseSaveStatus.Saved, null);

    internal static CloseSaveResult Cancelled { get; } = new(CloseSaveStatus.Cancelled, null);

    internal static CloseSaveResult TimedOut { get; } = new(CloseSaveStatus.TimedOut, null);

    internal static CloseSaveResult Failed(string? detail) => new(CloseSaveStatus.Failed, detail);
}