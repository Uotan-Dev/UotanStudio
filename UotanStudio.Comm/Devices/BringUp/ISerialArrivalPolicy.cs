using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Devices.BringUp;

internal interface ISerialArrivalPolicy
{
    /// <summary>
    /// Prepares a freshly opened serial transport and returns the session options the factory must use, or
    /// <see langword="null"/> when the protocol needs no arrival-specific options.
    /// <para>准备刚打开的串口传输，并返回工厂必须使用的会话选项；协议不需要到达专用选项时返回
    /// <see langword="null"/>。</para>
    /// </summary>
    /// <param name="transport">The opened, exclusively held serial transport.
    /// <para>已打开且独占持有的串口传输。</para></param>
    /// <param name="intent">What bring-up should achieve. <para>拉起应达成的目标。</para></param>
    /// <param name="requestedOptions">Options the caller supplied, or <see langword="null"/> to use the protocol's
    /// own arrival profile. A protocol that owns wire-preparation bytes must fold them into the returned options
    /// rather than letting a caller's object override the fact that they were already sent.
    /// <para>调用方提供的选项；为 <see langword="null"/> 时使用协议自身的到达参数集。拥有线路准备字节的协议必须
    /// 把这些事实并入返回的选项，而不是让调用方的对象覆盖"已经发送过"这一事实。</para></param>
    /// <param name="cancellationToken">Cancels the preparation. <para>取消准备工作。</para></param>
    /// <returns>The options to hand to the session factory, or <see langword="null"/> for the factory default.
    /// <para>交给会话工厂的选项；使用工厂默认值时为 <see langword="null"/>。</para></returns>
    object? PrepareSerialArrival(SerialTransport transport, DeviceBringUpIntent intent,
        object? requestedOptions, CancellationToken cancellationToken);

    /// <summary>
    /// Completes the protocol handshake on a session the factory just created over a serial transport, for
    /// protocols whose factory cannot run it. <para>在工厂刚于串口传输上创建的会话上完成协议握手，供工厂无法
    /// 自行运行的协议使用。</para>
    /// </summary>
    /// <param name="session">The boxed session the factory returned. <para>工厂返回的装箱会话。</para></param>
    /// <param name="cancellationToken">Cancels the handshake. <para>取消握手。</para></param>
    /// <returns>A task completing when the protocol considers the link usable.
    /// <para>协议认为链路可用时完成的任务。</para></returns>
    Task CompleteSerialHandshakeAsync(object session, CancellationToken cancellationToken);
}