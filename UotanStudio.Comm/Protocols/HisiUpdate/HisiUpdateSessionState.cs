namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Lifecycle state of one <see cref="HisiUpdateSession"/>; a failed operation invalidates the session instead of allowing reuse.
/// <para>单个 <see cref="HisiUpdateSession"/> 的生命周期状态；失败的操作会使会话失效，而不是允许继续复用。</para>
/// </summary>
public enum HisiUpdateSessionState
{
    /// <summary>No command has been sent; only a confirmed handshake may start the session. <para>尚未发送命令；只有已确认的握手可以启动会话。</para></summary>
    Created = 0,

    /// <summary>The handshake succeeded and confirmed commands may be sent. <para>握手成功，可以发送已确认的命令。</para></summary>
    Ready = 1,

    /// <summary>A transport, timeout, protocol or cancellation failure invalidated the session; open a new lease and session. <para>传输、超时、协议或取消失败使会话失效；请用新租约和新会话重开。</para></summary>
    Invalidated = 2,

    /// <summary>The caller disposed the session without closing its transport. <para>调用方释放了会话，但未关闭其传输。</para></summary>
    Disposed = 3
}