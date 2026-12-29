namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    /// <summary>Gets or sets the cooperative deadline for each XFlash storage read or write after acquiring the operation gate.
    /// The budget includes caller stream access, status frames and completion; it is captured once per range exchange.
    /// <para>获取或设置取得操作门后每次 XFlash 存储读写的协作式截止时间。
    /// 时间预算包括调用方流访问、状态帧与完成确认，在每次范围交换时捕获一次。</para></summary>
    /// <value>A budget from 1 ms to 24 hours, defaulting to 24 hours. Changes affect subsequent exchanges only.
    /// Erase operations use their explicit timeout argument instead.
    /// <para>1 毫秒至 24 小时的预算，默认 24 小时；修改仅影响后续交换。
    /// 擦除操作改用其显式超时参数。</para></value>
    /// <exception cref="ArgumentOutOfRangeException">The assigned budget is outside the supported range.
    /// <para>赋值的预算超出支持范围。</para></exception>
    public int XFlashStorageTransferTimeoutMs
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 86400000);
            field = value;
        }
    } = 86400000;

    /// <summary>Gets or sets how long each XFlash storage read waits for the optional final completion status before accepting the already transferred bytes.
    /// The wait is skipped when the value is 0, which is only safe when the agent is known to omit that status. After one read proves that the agent omits the status, later reads in the same session skip the wait; the next session or reconnect probes again. Changing this value after the omission was learned does not restore the probe.
    /// <para>获取或设置每次 XFlash 存储读取在接受已传输字节前等待可选最终完成状态的时长。值为 0 时跳过等待，仅在该代理已知省略该状态时才可安全使用。某次读取确认代理省略该状态后，同一会话中的后续读取会跳过等待；新会话或重新连接后会再次探测。</para></summary>
    /// <value>A wait from 0 ms through 5000 ms, defaulting to 500 ms. Changes affect subsequent range reads only.
    /// <para>0 毫秒至 5000 毫秒的等待时长，默认 500 毫秒；修改仅影响后续范围读取。</para></value>
    /// <exception cref="ArgumentOutOfRangeException">The assigned wait is outside the supported range.
    /// <para>赋值的等待时长超出支持范围。</para></exception>
    public int XFlashCompletionStatusProbeTimeoutMs
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 5000);
            field = value;
        }
    } = 500;

    private async Task RunXFlashStorageTransferAsync(Func<CancellationToken, Task> exchange, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(XFlashStorageTransferTimeoutMs);
        try
        {
            await exchange(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            FaultXFlashStorage();
            throw new TimeoutException("XFlash storage transfer completion was not confirmed before the deadline; reconnect before continuing.", error);
        }
    }
}