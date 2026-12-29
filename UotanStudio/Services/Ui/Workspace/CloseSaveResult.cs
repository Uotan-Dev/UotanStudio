namespace UotanStudio.Services.Ui.Workspace;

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

internal readonly record struct CloseSaveResult(CloseSaveStatus Status, string? Detail)
{
    internal static CloseSaveResult Saved { get; } = new(CloseSaveStatus.Saved, null);

    internal static CloseSaveResult Cancelled { get; } = new(CloseSaveStatus.Cancelled, null);

    internal static CloseSaveResult TimedOut { get; } = new(CloseSaveStatus.TimedOut, null);

    internal static CloseSaveResult Failed(string? detail) => new(CloseSaveStatus.Failed, detail);
}