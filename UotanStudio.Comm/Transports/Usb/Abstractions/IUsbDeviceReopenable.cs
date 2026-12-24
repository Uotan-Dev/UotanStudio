namespace UotanStudio.Comm.Transports.Usb.Abstractions;

/// <summary>
/// Backend that can close and reopen its interface handle in place. The Amlogic SPL accepts one
/// <c>WR_LARGE_MEM</c> control per opened handle, so the session reopens this way between 64 KiB pieces.
/// <para>能在原地关闭并重新打开接口句柄的后端。Amlogic SPL 每个已打开句柄只接受一次 <c>WR_LARGE_MEM</c> 控制，
/// 因此会话在每个 64 KiB 片段之间以这种方式重开。</para>
/// </summary>
internal interface IUsbDeviceReopenable
{
    /// <summary>Closes the interface handle and opens it again on the same device path.
    /// <para>关闭接口句柄并在同一设备路径上重新打开它。</para></summary>
    void Reopen();
}

/// <summary>
/// USB session that can reopen its underlying interface handle without replacing the session object.
/// <para>无需替换会话对象即可重新打开底层接口句柄的 USB 会话。</para>
/// </summary>
internal interface IUsbDeviceSessionReopenable
{
    /// <summary>Reopens the interface handle, waiting for in-flight transfers first.
    /// <para>先等待进行中的传输，再重新打开接口句柄。</para></summary>
    /// <param name="cancellationToken">Cancels waiting for the transfer gates. <para>取消对传输门闩的等待。</para></param>
    /// <returns>A task that completes after the interface is open again. <para>接口重新打开后完成的任务。</para></returns>
    Task ReopenAsync(CancellationToken cancellationToken = default);
}
