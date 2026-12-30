using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Adb;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// File transfer and shell orchestration that runs on an ADB session Comm already lent out: sync push and pull,
/// directory listing, stat, deletion, and the command lines a direct or elevated write needs. The caller keeps the
/// lease, so this class never opens, settles or releases a device.
/// <para>在 Comm 已借出的 ADB 会话上运行的文件传输与 shell 编排：sync 推送与拉取、目录列举、stat、删除，以及直写或
/// 提权写入所需的命令行。租约仍由调用方持有，因此本类从不打开、稳定持有或释放设备。</para>
/// </summary>
public static class AdbFileOperations
{
    private const int DeleteReadTimeoutMs = 30_000;

    /// <summary>Pushes a local file to the device over the sync service, one acknowledged packet at a time.
    /// <para>经 sync 服务把本地文件逐包推送到设备，每个数据包都等待对端确认。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that owns the transfer.
    /// <para>持有该传输的已连接 ADB 会话。</para></param>
    /// <param name="localPath">Existing local file to read. <para>要读取的已存在本地文件。</para></param>
    /// <param name="remotePath">Destination path on the device. <para>设备上的目标路径。</para></param>
    /// <param name="cancellationToken">Checked before the sync stream opens and between packets.
    /// <para>在打开 sync 流之前以及数据包之间检查。</para></param>
    /// <param name="progress">Optional cumulative read progress; when provided the file streams through a
    /// progress-reporting wrapper and is pushed through the <see cref="IAdbSyncClient"/> stream entry, otherwise
    /// the existing path push is kept.
    /// <para>可选的累计读取进度；提供时文件经进度上报包装流推送，否则保持原有的按路径推送。</para></param>
    /// <returns>A task completing when the device acknowledged the final packet.
    /// <para>设备确认最后一个数据包后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.
    /// <para>某个参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="localPath"/> does not exist.
    /// <para><paramref name="localPath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the transfer or answered with an unexpected id.
    /// <para>设备拒绝传输或返回非预期标识。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task PushFileAsync(IAdbDeviceSession session, string localPath, string remotePath,
        CancellationToken cancellationToken = default, IProgress<long>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localPath);
        ArgumentNullException.ThrowIfNull(remotePath);
        cancellationToken.ThrowIfCancellationRequested();
        if (progress is null)
        {
            await using var sync = session.CreateSyncClient();
            await sync.PushAsync(localPath, remotePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        using var source = File.OpenRead(localPath);
        await using var reporting = new ProgressReportingStream(source, progress.Report);
        await using var pushSync = session.CreateSyncClient();
        await pushSync.PushStreamAsync(reporting, remotePath, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Pulls a remote file into a local path over the sync service, one acknowledged packet at a time.
    /// <para>经 sync 服务把远程文件逐包拉取到本地路径，每个数据包都等待对端确认。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that owns the transfer.
    /// <para>持有该传输的已连接 ADB 会话。</para></param>
    /// <param name="remotePath">Source file on the device. <para>设备上的源文件。</para></param>
    /// <param name="localPath">Local destination; published only after a complete transfer.
    /// <para>本地目标；传输完整后才替换。</para></param>
    /// <param name="cancellationToken">Checked before the sync stream opens and between packets.
    /// <para>在打开 sync 流之前以及数据包之间检查。</para></param>
    /// <returns>A task completing when every byte landed in the local file.
    /// <para>每个字节都落到本地文件后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.
    /// <para>某个参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the transfer or answered with an unexpected id.
    /// <para>设备拒绝传输或返回非预期标识。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task PullFileAsync(IAdbDeviceSession session, string remotePath, string localPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(remotePath);
        ArgumentNullException.ThrowIfNull(localPath);
        cancellationToken.ThrowIfCancellationRequested();
        await using var sync = session.CreateSyncClient();
        await sync.PullAsync(remotePath, localPath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists a remote directory through the sync service, preferring the 64-bit records the device
    /// advertises and falling back to the 32-bit records when it advertises none.
    /// <para>经 sync 服务列出远程目录：优先使用设备通告的 64 位记录，设备未通告时回退 32 位记录。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that owns the listing.
    /// <para>持有该列举的已连接 ADB 会话。</para></param>
    /// <param name="remotePath">Device-side directory path. <para>设备侧目录路径。</para></param>
    /// <param name="cancellationToken">Checked between records and during each read.
    /// <para>在记录之间与每次读取期间检查。</para></param>
    /// <returns>Every entry received before the done marker; empty for an empty directory.
    /// <para>收到结束标记前的全部条目；空目录返回空列表。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="remotePath"/> is
    /// <see langword="null"/>. <para><paramref name="session"/> 或 <paramref name="remotePath"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the request or answered with an unexpected id.
    /// <para>设备拒绝请求或返回非预期标识。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<IReadOnlyList<SyncEntry64>> ListDirectoryAsync(IAdbDeviceSession session,
        string remotePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(remotePath);
        await using var sync = session.CreateSyncClient();
        return await sync.List64Async(remotePath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stats one remote path through the sync service.
    /// <para>经 sync 服务查询一个远程路径。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that owns the query.
    /// <para>持有该查询的已连接 ADB 会话。</para></param>
    /// <param name="remotePath">Device-side path to stat. <para>待查询的设备侧路径。</para></param>
    /// <param name="cancellationToken">Cancels the request or the reply wait.
    /// <para>取消请求或应答等待。</para></param>
    /// <returns>The 64-bit record, or <see langword="null"/> when the device reports the path as absent.
    /// <para>64 位记录；设备报告路径不存在时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="remotePath"/> is
    /// <see langword="null"/>. <para><paramref name="session"/> 或 <paramref name="remotePath"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the request or answered with an unexpected id.
    /// <para>设备拒绝请求或返回非预期标识。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<SyncEntry64?> StatAsync(IAdbDeviceSession session, string remotePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(remotePath);
        await using var sync = session.CreateSyncClient();
        return await sync.Stat64Async(remotePath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens one raw shell service channel and returns it for the caller to relay, which is what an interactive
    /// console needs; the caller owns the returned stream and must dispose it.
    /// <para>打开一条原始 shell 服务通道并交给调用方中转，这正是交互式控制台需要的；返回的流由调用方持有并释放。</para>
    /// </summary>
    /// <param name="session">The ADB session to open the channel on. <para>要在其上打开通道的 ADB 会话。</para></param>
    /// <param name="commandLine">The command the channel runs; empty opens an interactive shell.
    /// <para>该通道执行的命令；为空时打开交互式 shell。</para></param>
    /// <returns>The open channel, owned by the caller. <para>已打开的通道，由调用方持有。</para></returns>
    public static Stream OpenShellChannel(IAdbDeviceSession session, string commandLine)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.OpenServiceStream("shell:" + commandLine);
    }

    /// <summary>
    /// Runs one shell command and returns everything the channel produced as text, without imposing a read deadline,
    /// which is what a caller whose command may run for minutes needs. <para>执行一条 shell 命令并把通道产生的全部内容
    /// 作为文本返回，不设读取期限，这正是命令可能运行数分钟的调用方需要的。</para>
    /// </summary>
    /// <param name="session">The ADB session to run on. <para>要执行的 ADB 会话。</para></param>
    /// <param name="commandLine">The command to run. <para>要执行的命令。</para></param>
    /// <param name="cancellationToken">Cancels the copy. <para>取消读取。</para></param>
    /// <returns>The captured text. <para>捕获的文本。</para></returns>
    public static async Task<string> ReadShellChannelTextAsync(IAdbDeviceSession session, string commandLine,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        await using var channel = OpenShellChannel(session, commandLine);
        using var memory = new MemoryStream();
        await channel.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(memory.ToArray());
    }

    /// <summary>Runs one shell command line and returns the captured streams and exit code. The caller owns the
    /// command text, so an elevated write passes the line the device elevation helper built.
    /// <para>执行一条 shell 命令行并返回捕获的流与退出码。命令文本由调用方决定，因此提权写入传入设备提权助手构建的
    /// 命令行。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that runs the command.
    /// <para>运行该命令的已连接 ADB 会话。</para></param>
    /// <param name="commandLine">Complete command line for the device shell.
    /// <para>发送到设备 shell 的完整命令行。</para></param>
    /// <param name="timeoutMs">Per-read wait before the command is considered stuck.
    /// <para>判定命令卡住之前的单次读取等待。</para></param>
    /// <param name="cancellationToken">Cancels the command between and during reads.
    /// <para>在读取之间与读取期间取消命令。</para></param>
    /// <returns>The captured stdout, stderr and exit code.
    /// <para>捕获的 stdout、stderr 与退出码。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="commandLine"/> is blank.
    /// <para><paramref name="commandLine"/> 为空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 不是正数。</para></exception>
    /// <exception cref="TimeoutException">A read timed out while the stream was still open.
    /// <para>流仍打开时读取超时。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<ShellResult> RunShellAsync(IAdbDeviceSession session, string commandLine, int timeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandLine);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        return await session.CreateShellClient(commandLine).ExecuteAsync(timeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Deletes one remote path with <c>rm</c> and returns what the device printed; a rejected deletion is
    /// reported through the exit code and stderr rather than an exception, because the caller decides whether it is
    /// fatal. <para>用 <c>rm</c> 删除一个远程路径并返回设备打印的内容；被拒绝的删除经退出码与 stderr 上报而不是抛异常，
    /// 因为是否致命由调用方决定。</para>
    /// </summary>
    /// <param name="session">Connected ADB session that runs the deletion.
    /// <para>运行该删除的已连接 ADB 会话。</para></param>
    /// <param name="remotePath">Device-side path to remove. <para>要移除的设备侧路径。</para></param>
    /// <param name="recursive">Removes a directory tree instead of one file.
    /// <para>为 <see langword="true"/> 时移除整个目录树而不是单个文件。</para></param>
    /// <param name="force">Ignores a path that is already gone. <para>忽略已经不存在的路径。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消该命令。</para></param>
    /// <returns>The captured stdout, stderr and exit code.
    /// <para>捕获的 stdout、stderr 与退出码。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="remotePath"/> is blank.
    /// <para><paramref name="remotePath"/> 为空白。</para></exception>
    /// <exception cref="TimeoutException">A read timed out while the stream was still open.
    /// <para>流仍打开时读取超时。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static Task<ShellResult> DeleteAsync(IAdbDeviceSession session, string remotePath, bool recursive,
        bool force = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        var options = string.Empty;
        if (recursive)
        {
            options = force ? "-rf " : "-r ";
        }
        else if (force)
        {
            options = "-f ";
        }

        return RunShellAsync(session, "rm " + options + Quote(remotePath), DeleteReadTimeoutMs, cancellationToken);
    }

    /// <summary>Wraps one path in POSIX single quotes so the device shell passes it unchanged.
    /// <para>用 POSIX 单引号包裹一个路径，使设备 shell 原样传递。</para>
    /// </summary>
    /// <param name="value">Path text to quote. <para>要加引号的路径文本。</para></param>
    /// <returns>The quoted argument. <para>加引号后的参数。</para></returns>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}