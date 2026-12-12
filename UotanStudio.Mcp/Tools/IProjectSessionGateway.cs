using UotanStudio.Pipeline.Projects;

namespace UotanStudio.Mcp.Tools;

/// <summary>
/// Access to the project session the host currently has open, so project actions operate the live
/// session instead of re-parsing a <c>.uotan</c> snapshot behind the host's back.
/// <para>访问宿主当前打开的工程会话，使工程动作操作活动会话，而不是绕过宿主重新解析 <c>.uotan</c> 快照。</para>
/// The desktop host supplies an implementation bound to its single <see cref="ProjectSession"/>, which
/// carries the operation gate, the undo stack and the save pipeline. A host without a session simply
/// does not supply one, and the snapshot actions remain the only available path.
/// <para>桌面宿主提供绑定其唯一 <see cref="ProjectSession"/> 的实现，该会话持有操作门、撤销栈与保存流水线。
/// 没有会话的宿主不提供实现，此时仅快照动作可用。</para>
/// </summary>
public interface IProjectSessionGateway
{
    /// <summary>Gets whether the host currently has a project open.
    /// <para>获取宿主当前是否已打开工程。</para></summary>
    /// <value><see langword="true"/> when a solution is open. <para>已打开解决方案时为 <see langword="true"/>。</para></value>
    bool IsProjectOpen { get; }

    /// <summary>Gets the absolute path of the open solution, or <see langword="null"/> when none is open.
    /// <para>获取已打开解决方案的绝对路径；未打开时为 <see langword="null"/>。</para></summary>
    /// <value>The open solution path or <see langword="null"/>. <para>已打开的解决方案路径或 <see langword="null"/>。</para></value>
    string? SolutionPath { get; }

    /// <summary>Gets the names of workflow documents the host currently has open.
    /// <para>获取宿主当前打开的流程文档名称。</para></summary>
    /// <value>Open document names; empty when the session reports none.
    /// <para>打开的文档名；会话未报告时为空。</para></value>
    IReadOnlyList<string> OpenWorkflowNames { get; }

    /// <summary>
    /// Runs one operation against the live session, under the session's own operation gate.
    /// <para>在会话自身的操作门下，对活动会话执行一次操作。</para>
    /// The callback must not hold the session or start another lifecycle operation; the gateway
    /// serializes it exactly as the desktop does.
    /// <para>回调不得持有会话或启动另一次生命周期操作；网关按桌面同样的方式串行化。</para>
    /// </summary>
    /// <typeparam name="TResult">Value the callback produces. <para>回调产出的值类型。</para></typeparam>
    /// <param name="operation">Callback using the borrowed session. <para>使用借出会话的回调。</para></param>
    /// <param name="cancellationToken">Cancels the wait for the operation gate and the operation itself.
    /// <para>取消对操作门的等待以及操作本身。</para></param>
    /// <returns>The value returned by <paramref name="operation"/>. <para><paramref name="operation"/> 返回的值。</para></returns>
    Task<TResult> RunAsync<TResult>(Func<ProjectSession, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken);
}