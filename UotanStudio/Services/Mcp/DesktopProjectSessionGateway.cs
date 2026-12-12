using UotanStudio.Mcp.Tools;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Ui.Projects;

namespace UotanStudio.Services.Mcp;

/// <summary>
/// Exposes the desktop's single live <see cref="ProjectSession"/> to the embedded MCP server, so project
/// actions run under the same operation gate, undo stack and save pipeline the window uses rather than
/// re-parsing a solution file behind the host's back.
/// <para>把桌面唯一的活动 <see cref="ProjectSession"/> 暴露给内嵌 MCP 服务器，使工程动作在与窗口相同的操作门、
/// 撤销栈与保存流水线下运行，而不是绕过宿主重新解析解决方案文件。</para>
/// </summary>
public sealed class DesktopProjectSessionGateway : IProjectSessionGateway
{
    private readonly ProjectOperationsService _operations;

    /// <summary>
    /// Builds the gateway over the process project-operations facade.
    /// <para>基于进程工程操作门面构建网关。</para>
    /// </summary>
    public DesktopProjectSessionGateway()
        : this(ProjectOperationsService.Instance)
    {
    }

    /// <summary>
    /// Builds the gateway over an explicit facade, so tests and benchmarks can supply their own session.
    /// <para>基于显式门面构建网关，供测试与基准提供自己的会话。</para>
    /// </summary>
    /// <param name="operations">The facade whose session this gateway borrows.
    /// <para>本网关借用其会话的门面。</para></param>
    public DesktopProjectSessionGateway(ProjectOperationsService operations)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    /// <inheritdoc/>
    public bool IsProjectOpen => _operations.State.SolutionPath is not null;

    /// <inheritdoc/>
    public string? SolutionPath => _operations.State.SolutionPath;

    /// <inheritdoc/>
    public IReadOnlyList<string> OpenWorkflowNames => _operations.Session.Workspace.OpenWorkflowNames;

    /// <summary>
    /// Runs one operation against the live session. The callback receives the session itself, so it can call
    /// the lifecycle methods that serialise on the session's own operation gate.
    /// <para>对活动会话执行一次操作。回调收到会话本身，因此可以调用在会话自身操作门上串行化的生命周期方法。</para>
    /// </summary>
    /// <typeparam name="TResult">Value the callback produces. <para>回调产出的值类型。</para></typeparam>
    /// <param name="operation">Callback using the borrowed session. <para>使用借出会话的回调。</para></param>
    /// <param name="cancellationToken">Cancels the session operation. <para>取消会话操作。</para></param>
    /// <returns>The value returned by <paramref name="operation"/>. <para><paramref name="operation"/> 返回的值。</para></returns>
    public async Task<TResult> RunAsync<TResult>(
        Func<ProjectSession, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();
        return await operation(_operations.Session, cancellationToken).ConfigureAwait(false);
    }
}