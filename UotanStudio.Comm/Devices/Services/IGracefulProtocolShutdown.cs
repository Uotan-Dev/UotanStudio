namespace UotanStudio.Comm.Devices.Services;

internal interface IGracefulProtocolShutdown
{
    /// <summary>
    /// Sends the protocol's own close frames. Best effort: the caller keeps disposing whatever this method throws past.
    /// <para>发送协议自身的关闭帧。尽力而为：调用方即使本方法抛出异常也会继续释放。</para>
    /// </summary>
    /// <param name="timeout">Upper bound on the whole farewell. <para>整段告别的上限。</para></param>
    /// <param name="cancellationToken">Cancels the farewell. <para>取消告别。</para></param>
    /// <returns>A task completing when the close frames were written or the budget expired.
    /// <para>关闭帧写出或预算耗尽时完成的任务。</para></returns>
    ValueTask SendShutdownAsync(TimeSpan timeout, CancellationToken cancellationToken);
}