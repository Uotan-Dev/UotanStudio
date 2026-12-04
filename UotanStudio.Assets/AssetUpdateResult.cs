namespace UotanStudio.Assets;

/// <summary>
/// How one <see cref="AssetUpdateService.CheckAndUpdateAsync"/> call ended.
/// <para>一次 <see cref="AssetUpdateService.CheckAndUpdateAsync"/> 调用的结局。</para>
/// </summary>
public enum AssetUpdateOutcome
{
    /// <summary>The local payload already matches the remote catalog, or a downgrade was refused; nothing was downloaded.
    /// <para>本地负载已与远程目录一致，或拒绝了降级；没有下载任何内容。</para>
    /// </summary>
    UpToDate,

    /// <summary>The remote catalog changed and every selected frame is now present and verified locally.
    /// <para>远程目录发生变化，且选中的每个帧现已在本地存在并通过校验。</para>
    /// </summary>
    Updated,
}

/// <summary>
/// The result of one update check: the outcome, the state before and after, the synchronization report when a sync ran,
/// and whether any frame bytes were actually downloaded.
/// <para>一次更新检查的结果：结局、前后状态、执行同步时的同步报告，以及是否真的下载了帧字节。</para>
/// </summary>
public sealed class AssetUpdateResult
{
    internal AssetUpdateResult(AssetUpdateOutcome outcome, AssetUpdateState? previousState,
        AssetUpdateState? currentState, AssetSyncReport? synchronization)
    {
        Outcome = outcome;
        PreviousState = previousState;
        CurrentState = currentState;
        Synchronization = synchronization;
        Downloaded = synchronization is { Added: > 0 } or { Updated: > 0 };
    }

    /// <summary>What the check decided. <para>检查得出的结论。</para></summary>
    public AssetUpdateOutcome Outcome { get; }

    /// <summary>State recorded before this check, or <see langword="null"/> on a first run.
    /// <para>本次检查之前记录的状态；首次运行时为 <see langword="null"/>。</para>
    /// </summary>
    public AssetUpdateState? PreviousState { get; }

    /// <summary>State recorded after this check; equal to <see cref="PreviousState"/> when nothing changed.
    /// <para>本次检查之后记录的状态；没有变化时与 <see cref="PreviousState"/> 相同。</para>
    /// </summary>
    public AssetUpdateState? CurrentState { get; }

    /// <summary>The synchronization report when <see cref="Outcome"/> is <see cref="AssetUpdateOutcome.Updated"/>, otherwise
    /// <see langword="null"/>. <para><see cref="Outcome"/> 为 <see cref="AssetUpdateOutcome.Updated"/> 时的同步报告，
    /// 否则为 <see langword="null"/>。</para>
    /// </summary>
    public AssetSyncReport? Synchronization { get; }

    /// <summary>Whether the synchronization transferred at least one frame; a sync that only confirmed existing files
    /// reports <see langword="false"/>. <para>同步是否至少传输了一个帧；仅确认既有文件的同步报告
    /// <see langword="false"/>。</para>
    /// </summary>
    public bool Downloaded { get; }
}