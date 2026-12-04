using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Protocols.Mtk.Discovery;

/// <summary>
/// Declares that the MediaTek boot handshake runs unchanged over the VCOM/CDC pipe a preloader may be bound to, so
/// a serial transport is a legal shape for this protocol, and completes that handshake on a serial session the
/// factory cannot finish on its own.
/// <para>声明联发科启动握手可在 preloader 可能绑定的 VCOM/CDC 管道上原样运行，因此串口传输是该协议的合法形态，
/// 并在工厂无法自行完成时于串口会话上补完该握手。</para>
/// </summary>
internal sealed class MtkBringUpPolicy : IDeviceBringUpPolicy, ISerialArrivalPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => "mtk";

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Mtk;

    /// <summary>
    /// The boot protocol expects no channel clear and no probe byte before its own synchronisation, so the factory
    /// keeps its default options. <para>该启动协议在自身同步之前不需要清空通道或预置探测字节，因此工厂保持
    /// 默认选项。</para>
    /// </summary>
    /// <param name="transport">The opened serial transport. <para>已打开的串口传输。</para></param>
    /// <param name="intent">What bring-up should achieve. <para>拉起应达成的目标。</para></param>
    /// <param name="requestedOptions">Caller-supplied options. <para>调用方提供的选项。</para></param>
    /// <param name="cancellationToken">Cancels the preparation. <para>取消准备工作。</para></param>
    /// <returns>The caller's options unchanged. <para>原样返回调用方的选项。</para></returns>
    public object? PrepareSerialArrival(SerialTransport transport, DeviceBringUpIntent intent,
        object? requestedOptions, CancellationToken cancellationToken) => requestedOptions;

    /// <summary>
    /// Runs the boot handshake on the serial session, which is where a preloader's identity becomes observable.
    /// <para>在串口会话上执行 boot 握手，preloader 的身份正是在此变得可观测。</para>
    /// </summary>
    /// <param name="session">The boxed MTK session. <para>装箱的 MTK 会话。</para></param>
    /// <param name="cancellationToken">Cancels the handshake. <para>取消握手。</para></param>
    /// <returns>A task completing when the boot handshake answered.
    /// <para>boot 握手得到应答时完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The session is not an MTK session.
    /// <para>会话不是 MTK 会话。</para></exception>
    public async Task CompleteSerialHandshakeAsync(object session, CancellationToken cancellationToken)
    {
        if (session is not MtkSession mtk)
        {
            throw new InvalidOperationException(
                $"The MTK bring-up policy received a '{session?.GetType().Name ?? "null"}' session.");
        }

        await mtk.InitializeAsync(cancellationToken).ConfigureAwait(false);
    }
}