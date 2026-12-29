using System.Net.Sockets;

namespace UotanStudio.Comm.Transports.Tcp;

internal static class TcpKeepAlive
{
    private const int IdleSeconds = 30;

    private const int IntervalSeconds = 10;

    private const int RetryCount = 3;

    /// <summary>
    /// Turns keepalive on and applies the probe cadence where the platform accepts it; platforms that expose only the
    /// on/off switch keep their default cadence. The call is best-effort: keepalive is a liveness aid, never a
    /// precondition for using the connection.
    /// <para>启用 keepalive 并在平台接受时设置探测节奏；只暴露开关的平台保留默认节奏。该调用是尽力而为的：keepalive
    /// 只是存活辅助，绝不是使用连接的前提。</para>
    /// </summary>
    /// <param name="socket">The connected socket. <para>已连接的套接字。</para></param>
    public static void Enable(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
        catch (Exception ex) when (IsExpectedPlatformFailure(ex))
        {
            return;
        }

        TrySet(socket, SocketOptionName.TcpKeepAliveTime, IdleSeconds);
        TrySet(socket, SocketOptionName.TcpKeepAliveInterval, IntervalSeconds);
        TrySet(socket, SocketOptionName.TcpKeepAliveRetryCount, RetryCount);
    }

    private static void TrySet(Socket socket, SocketOptionName option, int value)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, option, value);
        }
        catch (Exception ex) when (IsExpectedPlatformFailure(ex))
        {
        }
    }

    private static bool IsExpectedPlatformFailure(Exception exception)
        => exception is SocketException or PlatformNotSupportedException or NotSupportedException
            or ObjectDisposedException;

    /// <summary>
    /// Enables keepalive on a client that just connected, ignoring every platform that does not support the options.
    /// <para>为刚完成连接的客户端启用 keepalive，并忽略不支持这些选项的平台。</para>
    /// </summary>
    /// <param name="client">The connected client. <para>已连接的客户端。</para></param>
    public static void Enable(TcpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        Enable(client.Client);
    }
}