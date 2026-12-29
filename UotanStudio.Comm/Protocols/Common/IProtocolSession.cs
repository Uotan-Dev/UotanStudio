using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Common;

internal interface IProtocolSession : IDisposable
{
    /// <summary>
    /// Gets the protocol name.
    /// <para>获取协议名称。</para>
    /// </summary>
    string ProtocolName { get; }

    /// <summary>
    /// Gets the underlying transport.
    /// <para>获取底层传输。</para>
    /// </summary>
    ICommTransport Transport { get; }

    /// <summary>
    /// Gets a value indicating whether the session is currently connected and ready for commands.
    /// <para>获取一个值，指示会话当前是否已连接并准备好接收命令。</para>
    /// </summary>
    bool IsConnected { get; }
}