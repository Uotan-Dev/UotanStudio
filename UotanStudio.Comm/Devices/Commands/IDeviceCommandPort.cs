namespace UotanStudio.Comm.Devices.Commands;

/// <summary>
/// The host's only way to make a settled device do something: submit a command, receive its result. No session and
/// no lease crosses this boundary.
/// <para>宿主让已稳定设备做事的唯一方式：提交指令、接收结果。没有会话、没有租约跨过这条边界。</para>
/// </summary>
public interface IDeviceCommandPort
{
    /// <summary>Runs one command against a settled device. <para>对某个已稳定设备执行一条指令。</para></summary>
    /// <param name="request">The command to run. <para>要执行的指令。</para></param>
    /// <param name="cancellationToken">Cancels the command; only this submission is affected.
    /// <para>取消该指令；只影响本次提交。</para></param>
    /// <returns>The captured outcome. A device that is not settled yields a failed result rather than an exception,
    /// because a vanished device is an ordinary race for a caller that never owned it.
    /// <para>捕获的结果。设备未处于稳定状态时返回失败结果而不是抛异常，因为对从未拥有该设备的调用方而言，
    /// 设备消失是普通的竞态。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.
    /// <para><paramref name="request"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The request carries a blank argument or a non-positive timeout.
    /// <para>请求携带空白参数或非正数超时。</para></exception>
    Task<DeviceCommandResult> ExecuteAsync(DeviceCommandRequest request,
        CancellationToken cancellationToken = default);
}