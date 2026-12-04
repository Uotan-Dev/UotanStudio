using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// Submits a multi-step operation to Comm. Comm brings the device up if needed, keeps ownership, lends it for the
/// duration of the call and takes it back afterwards; nothing is held between calls.
/// <para>把多步操作提交给 Comm。Comm 按需拉起设备、保持所有权、在调用期间借出并在之后收回；调用之间不持有任何东西。</para>
/// </summary>
public interface IDeviceOperationPort
{
    /// <summary>Lends the device for one scoped unit of work. <para>借出设备供一次作用域内的工作使用。</para></summary>
    /// <param name="request">The device to lend. <para>要借出的设备。</para></param>
    /// <param name="cancellationToken">Cancels the bring-up and the wait. <para>取消拉起与等待。</para></param>
    /// <returns>The loan, which must be disposed. <para>必须释放的借用句柄。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.
    /// <para><paramref name="request"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="IOException">The device could not be brought up or is held by another operation past the wait.
    /// <para>设备无法拉起，或等待超时后仍被另一操作持有。</para></exception>
    Task<IDeviceLoan> LoanAsync(DeviceOperationRequest request, CancellationToken cancellationToken = default);

    /// <summary>Runs one operation against a lent device and returns its result.
    /// <para>在借出的设备上执行一次操作并返回结果。</para></summary>
    /// <typeparam name="TResult">Result the operation produces. <para>操作产生的结果。</para></typeparam>
    /// <param name="request">The device to run against. <para>要针对的设备。</para></param>
    /// <param name="operation">Work that uses the lent lease. <para>使用借出租约的工作。</para></param>
    /// <param name="cancellationToken">Cancels the loan and the work. <para>取消借用与工作。</para></param>
    /// <returns>The value produced by <paramref name="operation"/>. <para><paramref name="operation"/> 产生的值。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="operation"/> is
    /// <see langword="null"/>. <para><paramref name="request"/> 或 <paramref name="operation"/> 为
    /// <see langword="null"/>。</para></exception>
    Task<TResult> RunAsync<TResult>(DeviceOperationRequest request,
        Func<DeviceLease, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default);
}