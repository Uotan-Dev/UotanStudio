using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Core;

internal sealed class UsbSessionCollection(IReadOnlyList<IUsbDeviceSession> sessions) : IDisposable
{

    /// <summary>
    /// Gets the wrapped sessions.
    /// <para>获取已封装的会话列表。</para>
    /// </summary>
    public IReadOnlyList<IUsbDeviceSession> Sessions { get; } = sessions;

    /// <summary>
    /// Returns an enumerator over the wrapped sessions.
    /// <para>返回封装会话的枚举器。</para>
    /// </summary>
    /// <returns>An enumerator over the sessions. <para>会话枚举器。</para></returns>
    public IEnumerator<IUsbDeviceSession> GetEnumerator() => Sessions.GetEnumerator();

    /// <summary>
    /// Disposes every wrapped session.
    /// <para>释放所有封装会话。</para>
    /// </summary>
    public void Dispose()
    {
        foreach (var session in Sessions)
        {
            session.Dispose();
        }
    }
}