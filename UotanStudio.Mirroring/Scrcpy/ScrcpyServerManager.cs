using System.Text;
using UotanStudio.Comm.Contracts;

namespace UotanStudio.Mirroring;

internal static class ScrcpyServerManager
{
    private const int ReplyWaitMilliseconds = 3000;

    /// <summary>Pushes the mirroring server jar to the device.
    /// <para>将 投屏 服务端 jar 推送到设备。</para></summary>
    /// <param name="session">An established ADB session.<para>已建立的 ADB 会话。</para></param>
    /// <param name="localJarPath">Path of the local mirroring server jar.
    /// <para>投屏服务端 jar 的本地路径。</para></param>
    /// <param name="cancellationToken">Cancels the push between sync packets.
    /// <para>在 sync 数据包之间取消推送。</para></param>
    /// <returns>A task that completes once the device has accepted the transfer.
    /// <para>设备接受该传输后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="localJarPath"/> is empty.
    /// <para><paramref name="localJarPath"/> 为空。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="localJarPath"/> does not exist.
    /// <para><paramref name="localJarPath"/> 不存在。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal static async Task PushServerAsync(IAdbDeviceSession session, string localJarPath,
        CancellationToken cancellationToken = default)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        if (string.IsNullOrEmpty(localJarPath))
        {
            throw new ArgumentException("Server jar path is required.", nameof(localJarPath));
        }

        await using var sync = session.CreateSyncClient();
        await sync.PushAsync(localJarPath, ScrcpyConstants.ServerDevicePath, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the server process and returns its long-lived shell stream.
    /// <para>启动服务端进程并返回其长驻 shell 流。</para>
    /// </summary>
    /// <param name="session">An established ADB session. <para>已建立的 ADB 会话。</para></param>
    /// <param name="options">Server launch options. <para>服务端启动选项。</para></param>
    /// <returns>
    /// The shell stream carrying the server log; keep it open while mirroring.
    /// <para>承载服务端日志的 shell 流；投屏期间保持打开。</para>
    /// </returns>
    internal static IAdbStream StartServer(IAdbDeviceSession session, ScrcpyServerOptions options)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        ArgumentNullException.ThrowIfNull(options);

        return session.OpenStream("shell:" + options.BuildShellCommand());
    }

    /// <summary>
    /// Forces any running mirroring server process to exit.
    /// <para>强制退出设备上正在运行的 投屏 服务端进程。</para>
    /// </summary>
    /// <param name="session">An established ADB session. <para>已建立的 ADB 会话。</para></param>
    /// <param name="cancellationToken">Cancels the reply wait. <para>取消应答等待。</para></param>
    /// <returns>A task that completes once the kill command has finished or its reply wait expired.
    /// <para>结束命令执行完毕，或其应答等待到期后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    internal static async Task StopServerAsync(IAdbDeviceSession session, CancellationToken cancellationToken = default)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReplyWaitMilliseconds);
        await using var stream = session.OpenStream("shell:pkill -f " + ScrcpyConstants.ServerMainClass);
        while (true)
        {
            try
            {
                if (await stream.ReadAsync(timeout.Token).ConfigureAwait(false) is null)
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Reads the trailing server log from the shell stream (non-blocking drain).
    /// <para>从 shell 流读取服务端日志尾部（非阻塞排空）。</para>
    /// </summary>
    /// <param name="shellStream">The stream returned by <see cref="StartServer"/>. <para><see cref="StartServer"/> 返回的流。</para></param>
    /// <returns>Log text read so far. <para>当前读到的日志文本。</para></returns>
    internal static string DrainLog(IAdbStream shellStream)
    {
        var sb = new StringBuilder();
        while (shellStream.TryRead(out var chunk))
        {
            sb.Append(Encoding.UTF8.GetString(chunk));
        }

        return sb.ToString();
    }
}