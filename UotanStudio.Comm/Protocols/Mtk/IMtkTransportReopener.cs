using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Mtk;

internal interface IMtkTransportReopener
{
    /// <summary>
    /// Opens a new transport bound to the same physical target and command endpoints.
    /// <para>打开一个绑定到同一物理目标与命令端点的新传输。</para>
    /// </summary>
    /// <param name="cancellationToken">The operation cancellation token.
    /// <para>操作取消令牌。</para></param>
    /// <returns>A freshly opened transport the session takes ownership of.
    /// <para>会话将接管的新打开传输。</para></returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the reopen.
    /// <para>调用方取消了重开。</para></exception>
    Task<ICommTransport> ReopenAsync(CancellationToken cancellationToken);
}