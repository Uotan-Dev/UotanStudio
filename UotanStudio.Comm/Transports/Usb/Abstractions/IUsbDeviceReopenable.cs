namespace UotanStudio.Comm.Transports.Usb.Abstractions;

internal interface IUsbDeviceReopenable
{
    /// <summary>Closes the interface handle and opens it again on the same device path.
    /// <para>关闭接口句柄并在同一设备路径上重新打开它。</para></summary>
    void Reopen();
}

internal interface IUsbDeviceSessionReopenable
{
    /// <summary>Reopens the interface handle, waiting for in-flight transfers first.
    /// <para>先等待进行中的传输，再重新打开接口句柄。</para></summary>
    /// <param name="cancellationToken">Cancels waiting for the transfer gates. <para>取消对传输门闩的等待。</para></param>
    /// <returns>A task that completes after the interface is open again. <para>接口重新打开后完成的任务。</para></returns>
    Task ReopenAsync(CancellationToken cancellationToken = default);
}